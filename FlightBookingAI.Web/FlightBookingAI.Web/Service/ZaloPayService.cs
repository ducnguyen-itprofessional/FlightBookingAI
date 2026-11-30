using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Configuration;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;

namespace FlightBookingAI.Web.Services
{
    public class ZaloPayCreateResponse
    {
        [JsonProperty("return_code")]
        public int ReturnCode { get; set; }

        [JsonProperty("return_message")]
        public string ReturnMessage { get; set; }

        [JsonProperty("sub_return_code")]
        public int SubReturnCode { get; set; }

        [JsonProperty("sub_return_message")]
        public string SubReturnMessage { get; set; }

        [JsonProperty("order_url")]
        public string OrderUrl { get; set; }

        [JsonProperty("zp_trans_token")]
        public string ZpTransToken { get; set; }
        [JsonIgnore]
        public string AppTransId { get; set; }
    }
    public class ZaloPayQueryResponse
    {
        [JsonProperty("return_code")]
        public int ReturnCode { get; set; }

        [JsonProperty("return_message")]
        public string ReturnMessage { get; set; }

        [JsonProperty("sub_return_code")]
        public int SubReturnCode { get; set; }

        [JsonProperty("sub_return_message")]
        public string SubReturnMessage { get; set; }

        [JsonProperty("is_processing")]
        public bool IsProcessing { get; set; }

        [JsonProperty("amount")]
        public long Amount { get; set; }

        [JsonProperty("zp_trans_id")]
        public long ZpTransId { get; set; }
    }

    public class ZaloPayService
    {
        private readonly string _appId = ConfigurationManager.AppSettings["ZaloPayAppId"];
        private readonly string _key1 = ConfigurationManager.AppSettings["ZaloPayKey1"];
        private readonly string _key2 = ConfigurationManager.AppSettings["ZaloPayKey2"];
        private readonly string _createOrderUrl = ConfigurationManager.AppSettings["ZaloPayCreateOrderUrl"];
        private readonly string _redirectUrl = ConfigurationManager.AppSettings["ZaloPayRedirectUrl"];
        public string GenerateAppTransId(int bookingId)
        {
            string date = DateTimeOffset.UtcNow
                .ToOffset(TimeSpan.FromHours(7))
                .ToString("yyMMdd");

            string uniqueId = Guid.NewGuid()
                .ToString("N")
                .Substring(0, 16);

            return date + "_" + bookingId + "_" + uniqueId;
        }
        public async Task<ZaloPayCreateResponse> CreateOrderAsync(
    int bookingId,
    string bookingCode,
    decimal amount,
    string userEmail,
    string appTransId = null)
        {
            ServicePointManager.SecurityProtocol =
                SecurityProtocolType.Tls12;

            string appId = _appId.Trim();
            string key1 = _key1.Trim();
            string redirectUrl = _redirectUrl.Trim();

            string appUser = "user123";

            if (string.IsNullOrWhiteSpace(appTransId))
            {
                appTransId = GenerateAppTransId(bookingId);
            }

            long appTime =
                DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

            long totalAmount = (long)amount;

            string embedData = JsonConvert.SerializeObject(
                new { redirecturl = redirectUrl });

            string items = "[]";

            string rawMac =
                $"{appId}|{appTransId}|{appUser}|" +
                $"{totalAmount}|{appTime}|{embedData}|{items}";

            string mac = ComputeHmacSha256(rawMac, key1);

            var requestBody = new
            {
                app_id = int.Parse(appId),
                app_user = appUser,
                app_time = appTime,
                amount = totalAmount,
                app_trans_id = appTransId,
                embed_data = embedData,
                item = items,
                description = "Thanh toan ve may bay " + bookingCode,
                bank_code = "",
                mac = mac
            };

            string jsonPayload =
                JsonConvert.SerializeObject(requestBody);

            using (var client = new HttpClient())
            {
                client.Timeout = TimeSpan.FromSeconds(15);

                var content = new StringContent(
                    jsonPayload,
                    Encoding.UTF8,
                    "application/json"
                );

                var response = await client.PostAsync(
                    _createOrderUrl.Trim(), content);

                response.EnsureSuccessStatusCode();

                var responseString =
                    await response.Content.ReadAsStringAsync();

                var result = JsonConvert
                    .DeserializeObject<ZaloPayCreateResponse>(
                        responseString);

                if (result != null)
                {
                    result.AppTransId = appTransId;

                    if (result.ReturnCode != 1)
                    {
                        result.SubReturnMessage =
                            (result.SubReturnMessage
                            ?? result.ReturnMessage)
                            + " | AppId=" + appId;
                    }
                }

                return result;
            }
        }
        public async Task<ZaloPayQueryResponse> QueryOrderAsync(
    string appTransId)
        {
            ServicePointManager.SecurityProtocol =
                SecurityProtocolType.Tls12;

            string appId = _appId.Trim();
            string key1 = _key1.Trim();

            string queryUrl =
                "https://sb-openapi.zalopay.vn/v2/query";

            string rawMac =
                $"{appId}|{appTransId}|{key1}";

            string mac = ComputeHmacSha256(rawMac, key1);

            var requestBody = new
            {
                app_id = int.Parse(appId),
                app_trans_id = appTransId,
                mac = mac
            };

            string jsonPayload =
                JsonConvert.SerializeObject(requestBody);

            using (var client = new HttpClient())
            {
                client.Timeout = TimeSpan.FromSeconds(15);

                var content = new StringContent(
                    jsonPayload,
                    Encoding.UTF8,
                    "application/json"
                );

                var response = await client.PostAsync(
                    queryUrl, content);

                response.EnsureSuccessStatusCode();

                string responseString =
                    await response.Content.ReadAsStringAsync();

                return JsonConvert
                    .DeserializeObject<ZaloPayQueryResponse>(
                        responseString);
            }
        }
        public bool VerifyRedirectChecksum(string appId, string appTransId, string pmcId, string bankCode, string amount, string discountAmount, string status, string checksum)
        {
            string rawData = $"{appId}|{appTransId}|{pmcId}|{bankCode}|{amount}|{discountAmount}|{status}";
            string computedChecksum = ComputeHmacSha256(rawData, _key2.Trim());
            return string.Equals(computedChecksum, checksum, StringComparison.OrdinalIgnoreCase);
        }

        private string ComputeHmacSha256(string data, string key)
        {
            byte[] keyBytes = Encoding.UTF8.GetBytes(key);
            byte[] dataBytes = Encoding.UTF8.GetBytes(data);
            using (var hmac = new HMACSHA256(keyBytes))
            {
                byte[] hashBytes = hmac.ComputeHash(dataBytes);
                return BitConverter.ToString(hashBytes).Replace("-", "").ToLower();
            }
        }
    }
}