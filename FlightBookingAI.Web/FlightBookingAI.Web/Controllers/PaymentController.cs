using BCrypt.Net;
using FlightBookingAI.Web.Helpers;
using FlightBookingAI.Web.Models;
using FlightBookingAI.Web.Services;
using System;
using System.Configuration;
using System.Data;
using System.Data.SqlClient;
using System.Data.Entity;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using System.Web.Mvc;

namespace FlightBookingAI.Web.Controllers
{
    [Authorize]
    public class PaymentController : Controller
    {
        private readonly FlightBookingAIEntities db =
            new FlightBookingAIEntities();

        // GET: Payment/Index?bookingId=4
        [HttpGet]
        public ActionResult Index(int bookingId)
        {
            string email = User.Identity.Name;

            var currentUser = db.Users
                .FirstOrDefault(u => u.Email == email);

            if (currentUser == null ||
                currentUser.Role != "Customer")
            {
                return new HttpStatusCodeResult(
                    HttpStatusCode.Forbidden);
            }

            var booking = db.Bookings
                .Include(b => b.Flight)
                .Include(b => b.BookingPassengers)
                .FirstOrDefault(b =>
                    b.BookingID == bookingId &&
                    b.UserID == currentUser.UserID);

            if (booking == null)
            {
                return HttpNotFound(
                    "Không tìm thấy đơn đặt vé.");
            }

            if (booking.Status == "Confirmed")
            {
                TempData["BookingSuccess"] =
                    "Đơn đặt vé đã được thanh toán.";

                return RedirectToAction(
                    "Index", "Flights");
            }

            if (booking.Status != "Pending")
            {
                TempData["BookingError"] =
                    "Đơn đặt vé không còn khả dụng để thanh toán.";

                return RedirectToAction(
                    "Index", "Flights");
            }

            DateTime expiresAt =
                booking.BookingDate.AddMinutes(10);

            if (DateTime.Now >= expiresAt)
            {
                TempData["BookingError"] =
                    "Đơn đặt vé đã hết thời hạn thanh toán.";

                return RedirectToAction(
                    "Index", "Flights");
            }

            return View(booking);
        }

        // POST: Payment/ConfirmPayment (Thanh toán mô phỏng)
        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult ConfirmPayment(int bookingId)
        {
            string email = User.Identity.Name;

            var currentUser = db.Users
                .AsNoTracking()
                .FirstOrDefault(u => u.Email == email);

            if (currentUser == null ||
                currentUser.Role != "Customer")
            {
                return new HttpStatusCodeResult(
                    HttpStatusCode.Forbidden);
            }

            string transactionCode = "SIM-" + Guid.NewGuid().ToString("N").ToUpper();
            return CompleteBookingPayment(bookingId, currentUser.UserID, "Simulation", transactionCode);
        }

        // POST: Payment/CreateVnPayPayment (Tạo URL chuyển hướng sang cổng VNPay)
        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult CreateVnPayPayment(int bookingId)
        {
            string email = User.Identity.Name;

            var currentUser = db.Users
                .AsNoTracking()
                .FirstOrDefault(u => u.Email == email);

            if (currentUser == null || currentUser.Role != "Customer")
            {
                return new HttpStatusCodeResult(HttpStatusCode.Forbidden);
            }

            var booking = db.Bookings
                .AsNoTracking()
                .FirstOrDefault(b => b.BookingID == bookingId && b.UserID == currentUser.UserID);

            if (booking == null)
            {
                return HttpNotFound("Không tìm thấy đơn đặt vé.");
            }

            if (booking.Status != "Pending")
            {
                TempData["BookingError"] = "Đơn đặt vé không ở trạng thái chờ thanh toán.";
                return RedirectToAction("Index", "Flights");
            }

            DateTime expiresAt = booking.BookingDate.AddMinutes(10);
            if (DateTime.Now >= expiresAt)
            {
                TempData["BookingError"] = "Đơn đặt vé đã hết thời hạn thanh toán.";
                return RedirectToAction("Index", "Flights");
            }
            if (HasPendingZaloPayPayment(bookingId))
            {
                TempData["BookingError"] =
                    "Đơn đặt vé đang có giao dịch ZaloPay chờ xác minh. " +
                    "Vui lòng kiểm tra trạng thái thanh toán trước.";

                return RedirectToAction(
                    "Index", new { bookingId = bookingId });
            }
            string vnpUrl = ConfigurationManager.AppSettings["vnp_Url"];
            string vnpTmnCode = ConfigurationManager.AppSettings["vnp_TmnCode"];
            string vnpHashSecret = ConfigurationManager.AppSettings["vnp_HashSecret"];
            string vnpReturnUrl = ConfigurationManager.AppSettings["vnp_Returnurl"];

            if (string.IsNullOrEmpty(vnpUrl) || string.IsNullOrEmpty(vnpTmnCode) || string.IsNullOrEmpty(vnpHashSecret))
            {
                TempData["BookingError"] = "Chưa cấu hình đầy đủ thông tin cổng thanh toán VNPay trong Web.config.";
                return RedirectToAction("Index", new { bookingId = bookingId });
            }

            // Gắn BookingID vào đầu TxnRef để nhận diện chính xác đơn hàng khi VNPay gọi về
            string txnRef = booking.BookingID + "_" + DateTime.Now.Ticks;

            var vnpay = new VnPayLibrary();
            vnpay.AddRequestData("vnp_Version", "2.1.0");
            vnpay.AddRequestData("vnp_Command", "pay");
            vnpay.AddRequestData("vnp_TmnCode", vnpTmnCode);
            // Số tiền VNPay yêu cầu nhân với 100
            vnpay.AddRequestData("vnp_Amount", ((long)(booking.TotalAmount * 100)).ToString());
            vnpay.AddRequestData("vnp_CreateDate", DateTime.Now.ToString("yyyyMMddHHmmss"));
            vnpay.AddRequestData("vnp_CurrCode", "VND");
            vnpay.AddRequestData("vnp_IpAddr", VnPayLibrary.GetIpAddress(HttpContext));
            vnpay.AddRequestData("vnp_Locale", "vn");
            vnpay.AddRequestData("vnp_OrderInfo", "Thanh toan ve may bay ma don " + booking.BookingCode);
            vnpay.AddRequestData("vnp_OrderType", "other");
            vnpay.AddRequestData("vnp_ReturnUrl", vnpReturnUrl);
            vnpay.AddRequestData("vnp_TxnRef", txnRef);

            // Đồng bộ thời gian hết hạn thanh toán trên VNPay theo thời hạn giữ ghế
            vnpay.AddRequestData("vnp_ExpireDate", expiresAt.ToString("yyyyMMddHHmmss"));

            string paymentUrl = vnpay.CreateRequestUrl(vnpUrl, vnpHashSecret);
            return Redirect(paymentUrl);
        }

        // GET: Payment/VnPayReturn (Nhận kết quả trả về từ VNPay)
        [HttpGet]
        public ActionResult VnPayReturn()
        {
            if (Request.QueryString.Count == 0)
            {
                TempData["BookingError"] =
                    "Không nhận được phản hồi từ VNPay.";

                return RedirectToAction("Index", "Flights");
            }

            string vnpHashSecret =
                ConfigurationManager.AppSettings["vnp_HashSecret"];

            string vnpTmnCode =
                ConfigurationManager.AppSettings["vnp_TmnCode"];

            if (string.IsNullOrWhiteSpace(vnpHashSecret) ||
                string.IsNullOrWhiteSpace(vnpTmnCode))
            {
                TempData["BookingError"] =
                    "Cấu hình VNPay không hợp lệ.";

                return RedirectToAction("Index", "Flights");
            }

            var vnpay = new VnPayLibrary();

            foreach (string key in Request.QueryString.AllKeys)
            {
                if (!string.IsNullOrEmpty(key) &&
                    key.StartsWith("vnp_"))
                {
                    vnpay.AddResponseData(
                        key, Request.QueryString[key]);
                }
            }

            string secureHash =
                Request.QueryString["vnp_SecureHash"];

            // 1. Kiem tra chu ky bao mat
            if (string.IsNullOrWhiteSpace(secureHash) ||
                !vnpay.ValidateSignature(
                    secureHash, vnpHashSecret))
            {
                TempData["BookingError"] =
                    "Chữ ký bảo mật VNPay không hợp lệ.";

                return RedirectToAction("Index", "Flights");
            }

            // 2. Kiem tra ma merchant
            string responseTmnCode =
                vnpay.GetResponseData("vnp_TmnCode");

            if (responseTmnCode != vnpTmnCode)
            {
                TempData["BookingError"] =
                    "Mã kết nối VNPay không hợp lệ.";

                return RedirectToAction("Index", "Flights");
            }

            // 3. Lay thong tin giao dich
            string txnRef =
                vnpay.GetResponseData("vnp_TxnRef");

            string transactionNo =
                vnpay.GetResponseData("vnp_TransactionNo");

            string responseCode =
                vnpay.GetResponseData("vnp_ResponseCode");

            string transactionStatus =
                vnpay.GetResponseData("vnp_TransactionStatus");

            string amountString =
                vnpay.GetResponseData("vnp_Amount");

            // 4. Xac dinh BookingID
            int bookingId;

            if (string.IsNullOrWhiteSpace(txnRef) ||
                !txnRef.Contains("_") ||
                !int.TryParse(
                    txnRef.Split('_')[0], out bookingId) ||
                bookingId <= 0)
            {
                TempData["BookingError"] =
                    "Mã đơn đặt vé không hợp lệ.";

                return RedirectToAction("Index", "Flights");
            }

            // 5. Kiem tra nguoi dung
            string email = User.Identity.Name;

            var currentUser = db.Users
                .AsNoTracking()
                .FirstOrDefault(u => u.Email == email);

            if (currentUser == null ||
                currentUser.Role != "Customer")
            {
                return new HttpStatusCodeResult(
                    HttpStatusCode.Forbidden);
            }

            // 6. Kiem tra quyen so huu Booking
            var booking = db.Bookings
                .AsNoTracking()
                .FirstOrDefault(b =>
                    b.BookingID == bookingId &&
                    b.UserID == currentUser.UserID);

            if (booking == null)
            {
                return HttpNotFound(
                    "Không tìm thấy đơn đặt vé.");
            }

            // 7. Doi chieu so tien VNPay
            long paidAmount;

            if (!long.TryParse(amountString, out paidAmount) ||
                paidAmount != booking.TotalAmount * 100)
            {
                TempData["BookingError"] =
                    "Số tiền giao dịch VNPay không hợp lệ.";

                return RedirectToAction("Index", "Flights");
            }

            // 8. Kiem tra ket qua thanh toan
            if (responseCode == "00" &&
                transactionStatus == "00")
            {
                if (string.IsNullOrWhiteSpace(transactionNo) ||
                    transactionNo == "0")
                {
                    TempData["BookingError"] =
                        "Mã giao dịch VNPay không hợp lệ.";

                    return RedirectToAction("Index", "Flights");
                }

                string transactionCode =
                    "VNPAY-" + transactionNo;

                return CompleteBookingPayment(
                    bookingId,
                    currentUser.UserID,
                    "VNPay",
                    transactionCode);
            }

            // 9. Thanh toan that bai hoac bi huy
            TempData["BookingError"] =
                "Thanh toán VNPay không thành công hoặc đã bị hủy."
                + " Mã phản hồi: " + responseCode;

            return RedirectToAction(
                "Index", new { bookingId = bookingId });
        }
        private bool HasPendingZaloPayPayment(int bookingId)
        {
            return db.Payments
                .AsNoTracking()
                .Any(p =>
                    p.BookingID == bookingId &&
                    p.PaymentMethod == "ZaloPay" &&
                    p.PaymentStatus == "Pending");
        }
        // Hàm dùng chung xác nhận đặt vé & chuyển ghế Held -> Booked an toàn tuyệt đối
        private ActionResult CompleteBookingPayment(
            int bookingId,
            int userId,
            string paymentMethod,
            string transactionCode,
            string appTransId = null)
        {
            using (var transaction = db.Database.BeginTransaction(
                IsolationLevel.ReadCommitted))
            {
                try
                {
                    // 1. Khóa Booking để tránh thanh toán trùng
                    var booking = db.Bookings.SqlQuery(
                        @"SELECT *
                          FROM dbo.Bookings WITH (UPDLOCK, HOLDLOCK)
                          WHERE BookingID = @p0",
                        bookingId
                    ).SingleOrDefault();

                    if (booking == null)
                    {
                        transaction.Rollback();
                        return HttpNotFound("Không tìm thấy đơn đặt vé.");
                    }

                    // 2. Chỉ chủ đơn mới được thanh toán
                    if (booking.UserID != userId)
                    {
                        transaction.Rollback();
                        return new HttpStatusCodeResult(HttpStatusCode.Forbidden);
                    }

                    // 3. Chống thanh toán trùng
                    if (booking.Status == "Confirmed")
                    {
                        transaction.Rollback();
                        TempData["BookingSuccess"] = "Đơn đặt vé này đã được thanh toán trước đó.";
                        return RedirectToAction("Success", "Payment", new { bookingId = booking.BookingID });
                    }

                    if (booking.Status != "Pending")
                    {
                        transaction.Rollback();
                        TempData["BookingError"] = "Đơn đặt vé không còn ở trạng thái chờ thanh toán.";
                        return RedirectToAction("Index", "Flights");
                    }

                    // 4. Kiểm tra thời hạn giữ ghế
                    DateTime expiresAt = booking.BookingDate.AddMinutes(10);
                    if (DateTime.Now >= expiresAt)
                    {
                        transaction.Rollback();
                        TempData["BookingError"] = "Đơn đặt vé đã hết thời hạn thanh toán.";
                        return RedirectToAction("Index", "Flights");
                    }
                    if (paymentMethod != "ZaloPay" && HasPendingZaloPayPayment(bookingId))
                    {
                        transaction.Rollback();

                        TempData["BookingError"] =
                            "Đơn đặt vé đang có giao dịch ZaloPay chờ xác minh. " +
                            "Vui lòng kiểm tra trạng thái thanh toán trước.";

                        return RedirectToAction(
                            "Index", new { bookingId = bookingId });
                    }
                    // 5. Lấy các ghế thuộc Booking
                    var seatIds = db.BookingPassengers
                        .AsNoTracking()
                        .Where(p => p.BookingID == booking.BookingID)
                        .Select(p => p.FlightSeatID)
                        .ToList();

                    if (seatIds.Count != booking.PassengerCount ||
                        seatIds.Any(id => !id.HasValue) ||
                        seatIds.Distinct().Count() != booking.PassengerCount)
                    {
                        throw new InvalidOperationException("Danh sách ghế của Booking không hợp lệ.");
                    }

                    // 6. Chuyển từng ghế Held -> Booked
                    foreach (var seatId in seatIds)
                    {
                        int affected = db.Database.ExecuteSqlCommand(
                            @"UPDATE dbo.FlightSeats
                              SET Status = 'Booked'
                              WHERE FlightSeatID = @p0
                                AND FlightID = @p1
                                AND Status = 'Held'",
                            seatId.Value,
                            booking.FlightID
                        );

                        if (affected != 1)
                        {
                            throw new InvalidOperationException("Có ghế không còn ở trạng thái Held.");
                        }
                    }

                    // 7. Xác nhận Booking
                    int updatedBookings = db.Database.ExecuteSqlCommand(
                        @"UPDATE dbo.Bookings
                          SET Status = 'Confirmed'
                          WHERE BookingID = @p0
                            AND Status = 'Pending'",
                        booking.BookingID
                    );

                    if (updatedBookings != 1)
                    {
                        throw new InvalidOperationException("Không thể xác nhận Booking.");
                    }

                    // 8. Ghi nhan giao dich thanh toan
                    if (paymentMethod == "ZaloPay")
                    {
                        // Tim dung yeu cau thanh toan da luu
                        if (string.IsNullOrWhiteSpace(appTransId))
                        {
                            throw new InvalidOperationException(
                                "Thiếu mã yêu cầu thanh toán ZaloPay.");
                        }

                        var pendingPayment = db.Payments
                            .SingleOrDefault(p =>
                                p.BookingID == booking.BookingID &&
                                p.PaymentMethod == "ZaloPay" &&
                                p.PaymentStatus == "Pending" &&
                                p.TransactionCode == appTransId);

                        if (pendingPayment == null)
                        {
                            throw new InvalidOperationException(
                                "Không tìm thấy yêu cầu thanh toán ZaloPay.");
                        }

                        // Kiem tra so tien da luu
                        if (pendingPayment.Amount != booking.TotalAmount)
                        {
                            throw new InvalidOperationException(
                                "Số tiền thanh toán không hợp lệ.");
                        }

                        // Cap nhat ban ghi Payment hien tai
                        pendingPayment.PaymentStatus = "Completed";
                        pendingPayment.PaymentDate = DateTime.Now;

                        // Giu lai ca ma yeu cau va ma giao dich ZaloPay
                        pendingPayment.TransactionCode =
                            appTransId + "|" + transactionCode;
                    }
                    else
                    {
                        // Giu nguyen logic VNPay va Simulation
                        var payment = new Payment
                        {
                            BookingID = booking.BookingID,
                            Amount = booking.TotalAmount,
                            PaymentMethod = paymentMethod,
                            PaymentStatus = "Completed",
                            TransactionCode = transactionCode,
                            PaymentDate = DateTime.Now,
                            CreatedAt = DateTime.Now
                        };

                        db.Payments.Add(payment);
                    }

                    db.SaveChanges();

                    // 9. Hoàn tất giao dịch
                    transaction.Commit();

                    TempData["BookingSuccess"] =
                        "Thanh toán qua " + paymentMethod + " thành công! Mã đặt vé: " + booking.BookingCode;

                    return RedirectToAction(
                        "Success",
                        "Payment",
                        new { bookingId = booking.BookingID }
                    );
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine("PAYMENT ERROR: " + ex.ToString());
                    try
                    {
                        transaction.Rollback();
                    }
                    catch (Exception)
                    {
                    }

                    TempData["BookingError"] =
                        "Không thể hoàn tất thanh toán. Vui lòng kiểm tra lại đơn đặt vé.";

                    return RedirectToAction("Index", "Flights");
                }
            }
        }

        // GET: Payment/Success?bookingId=?
        [HttpGet]
        public ActionResult Success(int bookingId)
        {
            string email = User.Identity.Name;

            var currentUser = db.Users
                .FirstOrDefault(u => u.Email == email);

            if (currentUser == null ||
                currentUser.Role != "Customer")
            {
                return new HttpStatusCodeResult(
                    HttpStatusCode.Forbidden);
            }

            var booking = db.Bookings
                .Include(b => b.Flight)
                .Include(b => b.BookingPassengers)
                .FirstOrDefault(b =>
                    b.BookingID == bookingId &&
                    b.UserID == currentUser.UserID);

            if (booking == null)
            {
                return HttpNotFound(
                    "Không tìm thấy vé điện tử.");
            }

            if (booking.Status != "Confirmed")
            {
                TempData["BookingError"] =
                    "Đơn đặt vé chưa được thanh toán thành công.";

                return RedirectToAction(
                    "Index", "Flights");
            }

            var payment = db.Payments
                .AsNoTracking()
                .FirstOrDefault(p =>
                    p.BookingID == booking.BookingID &&
                    (p.PaymentStatus == "Completed" ||
                     p.PaymentStatus == "Success"));

            if (payment == null)
            {
                TempData["BookingError"] =
                    "Chưa tìm thấy giao dịch thanh toán thành công.";

                return RedirectToAction(
                    "Index", "Flights");
            }

            var departureAirport = db.Airports
                .AsNoTracking()
                .FirstOrDefault(a =>
                    a.AirportID == booking.Flight.DepartureAirportID);

            var arrivalAirport = db.Airports
                .AsNoTracking()
                .FirstOrDefault(a =>
                    a.AirportID == booking.Flight.ArrivalAirportID);

            var seatIds = booking.BookingPassengers
                .Where(p => p.FlightSeatID.HasValue)
                .Select(p => p.FlightSeatID.Value)
                .ToList();

            var seatNumbers = db.FlightSeats
                .AsNoTracking()
                .Where(s => seatIds.Contains(s.FlightSeatID)
                         && s.FlightID == booking.FlightID)
                .ToDictionary(
                    s => s.FlightSeatID,
                    s => s.SeatNumber
                );

            ViewBag.Payment = payment;
            ViewBag.DepartureAirport = departureAirport;
            ViewBag.ArrivalAirport = arrivalAirport;
            ViewBag.SeatNumbers = seatNumbers;

            return View(booking);
        }

        // GET: Payment/MyTickets
        [HttpGet]
        public ActionResult MyTickets()
        {
            string email = User.Identity.Name;

            var currentUser = db.Users
                .FirstOrDefault(u => u.Email == email);

            if (currentUser == null ||
                currentUser.Role != "Customer")
            {
                return new HttpStatusCodeResult(
                    HttpStatusCode.Forbidden);
            }

            var bookings = db.Bookings
                .AsNoTracking()
                .Include(b => b.Flight)
                .Where(b => b.UserID == currentUser.UserID)
                .OrderByDescending(b => b.BookingDate)
                .ToList();

            var airports = db.Airports
                .AsNoTracking()
                .ToList()
                .ToDictionary(a => a.AirportID);

            ViewBag.Airports = airports;

            return View(bookings);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                db.Dispose();
            }

            base.Dispose(disposing);
        }

        private readonly ZaloPayService _zaloPayService = new ZaloPayService();

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<ActionResult> CreateZaloPayUrl(int bookingId)
        {
            string email = User.Identity.Name;

            var currentUser = db.Users
                .AsNoTracking()
                .FirstOrDefault(u => u.Email == email);

            // 1. Kiem tra tai khoan khach hang
            if (currentUser == null ||
                currentUser.Role != "Customer")
            {
                return new HttpStatusCodeResult(
                    HttpStatusCode.Forbidden);
            }

            try
            {
                string appTransId;
                string bookingCode;
                decimal totalAmount;

                using (var transaction =
                    db.Database.BeginTransaction(
                        IsolationLevel.ReadCommitted))
                {
                    // 2. Khoa Booking de tranh tao yeu cau trung
                    var booking = db.Bookings.SqlQuery(
                        @"SELECT *
                  FROM dbo.Bookings WITH (UPDLOCK, HOLDLOCK)
                  WHERE BookingID = @p0",
                        bookingId
                    ).SingleOrDefault();

                    if (booking == null)
                    {
                        return HttpNotFound(
                            "Không tìm thấy đơn đặt vé.");
                    }

                    if (booking.UserID != currentUser.UserID)
                    {
                        return new HttpStatusCodeResult(
                            HttpStatusCode.Forbidden);
                    }

                    // 3. Kiem tra trang thai va thoi han
                    if (booking.Status != "Pending" ||
                        DateTime.Now >= booking.BookingDate.AddMinutes(10))
                    {
                        TempData["BookingError"] =
                            "Đơn đặt vé không hợp lệ hoặc đã hết hạn.";

                        return RedirectToAction("Index", "Flights");
                    }

                    // 4. Kiem tra so tien
                    if (booking.TotalAmount <= 0 ||
                        booking.TotalAmount !=
                            decimal.Truncate(booking.TotalAmount))
                    {
                        TempData["BookingError"] =
                            "Số tiền thanh toán không hợp lệ.";

                        return RedirectToAction(
                            "Index", new { bookingId = bookingId });
                    }

                    // 5. Kiem tra giao dich da hoan tat
                    bool alreadyPaid = db.Payments.Any(p =>
                        p.BookingID == bookingId &&
                        (p.PaymentStatus == "Completed" ||
                         p.PaymentStatus == "Success"));

                    if (alreadyPaid)
                    {
                        TempData["BookingError"] =
                            "Đơn này đã có giao dịch thành công.";

                        return RedirectToAction("Index", "Flights");
                    }

                    // 6. Khong tao them giao dich khi dang cho xac minh
                    var pendingPayment = db.Payments
                        .AsNoTracking()
                        .FirstOrDefault(p =>
                            p.BookingID == bookingId &&
                            p.PaymentMethod == "ZaloPay" &&
                            p.PaymentStatus == "Pending");

                    if (pendingPayment != null)
                    {
                        TempData["BookingError"] =
                            "Đã có yêu cầu thanh toán ZaloPay. " +
                            "Vui lòng kiểm tra trạng thái giao dịch.";

                        return RedirectToAction(
                            "Index", new { bookingId = bookingId });
                    }

                    // 7. Tao ma yeu cau thanh toan
                    appTransId =
                        _zaloPayService.GenerateAppTransId(bookingId);

                    bookingCode = booking.BookingCode;
                    totalAmount = booking.TotalAmount;

                    // 8. Luu giao dich Pending
                    var payment = new Payment
                    {
                        BookingID = bookingId,
                        Amount = totalAmount,
                        PaymentMethod = "ZaloPay",
                        PaymentStatus = "Pending",
                        TransactionCode = appTransId,
                        PaymentDate = null,
                        CreatedAt = DateTime.Now
                    };

                    db.Payments.Add(payment);
                    db.SaveChanges();

                    transaction.Commit();
                }

                // 9. Goi API ZaloPay sau khi da luu ma giao dich
                var result = await _zaloPayService.CreateOrderAsync(
                    bookingId,
                    bookingCode,
                    totalAmount,
                    email,
                    appTransId
                );

                // 10. Chuyen huong den cong thanh toan
                if (result != null &&
                    result.ReturnCode == 1 &&
                    !string.IsNullOrWhiteSpace(result.OrderUrl))
                {
                    return Redirect(result.OrderUrl);
                }

                TempData["BookingError"] =
                    $"Lỗi ZaloPay ({result?.SubReturnCode}): " +
                    $"{result?.SubReturnMessage ?? result?.ReturnMessage}";
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine(
                    "ZALOPAY CREATE ERROR: " + ex.ToString());

                TempData["BookingError"] =
                    "Không thể khởi tạo thanh toán ZaloPay. " +
                    "Vui lòng kiểm tra trạng thái giao dịch.";
            }

            return RedirectToAction(
                "Index", new { bookingId = bookingId });
        }
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<ActionResult> CheckZaloPayPayment(int bookingId)
        {
            // 1. Kiem tra tai khoan khach hang
            string email = User.Identity.Name;

            var currentUser = db.Users
                .AsNoTracking()
                .FirstOrDefault(u => u.Email == email);

            if (currentUser == null ||
                currentUser.Role != "Customer")
            {
                return new HttpStatusCodeResult(
                    HttpStatusCode.Forbidden);
            }

            // 2. Kiem tra quyen so huu Booking
            var booking = db.Bookings
                .AsNoTracking()
                .FirstOrDefault(b =>
                    b.BookingID == bookingId &&
                    b.UserID == currentUser.UserID);

            if (booking == null)
            {
                return HttpNotFound(
                    "Không tìm thấy đơn đặt vé.");
            }

            // 3. Tim yeu cau thanh toan ZaloPay da luu
            var pendingPayment = db.Payments
                .AsNoTracking()
                .Where(p =>
                    p.BookingID == bookingId &&
                    p.PaymentMethod == "ZaloPay" &&
                    p.PaymentStatus == "Pending")
                .OrderByDescending(p => p.PaymentID)
                .FirstOrDefault();

            if (pendingPayment == null ||
                string.IsNullOrWhiteSpace(
                    pendingPayment.TransactionCode))
            {
                if (booking.Status == "Confirmed")
                {
                    return RedirectToAction(
                        "Success", new { bookingId = bookingId });
                }

                TempData["BookingError"] =
                    "Không tìm thấy yêu cầu thanh toán ZaloPay.";

                return RedirectToAction(
                    "Index", new { bookingId = bookingId });
            }

            string appTransId =
                pendingPayment.TransactionCode;

            try
            {
                // 4. Truy van truc tiep ZaloPay
                var result = await _zaloPayService
                    .QueryOrderAsync(appTransId);

                // 5. Kiem tra ket qua truy van
                if (result == null)
                {
                    TempData["BookingError"] =
                        "Không nhận được phản hồi từ ZaloPay.";

                    return RedirectToAction(
                        "Index", new { bookingId = bookingId });
                }

                if (result.IsProcessing ||
                    result.ReturnCode != 1)
                {
                    TempData["BookingError"] =
                        "ZaloPay chưa xác nhận thanh toán thành công. " +
                        "Vui lòng kiểm tra lại trạng thái giao dịch.";

                    return RedirectToAction(
                        "Index", new { bookingId = bookingId });
                }

                // 6. Doi chieu so tien
                if (result.Amount != booking.TotalAmount ||
                    result.Amount != pendingPayment.Amount ||
                    result.Amount <= 0 ||
                    result.ZpTransId <= 0)
                {
                    TempData["BookingError"] =
                        "Thông tin giao dịch ZaloPay không hợp lệ.";

                    return RedirectToAction(
                        "Index", "Flights");
                }

                // 7. Kiem tra thoi han va trang thai Booking
                if (booking.Status != "Pending" ||
                    DateTime.Now >= booking.BookingDate.AddMinutes(10))
                {
                    TempData["BookingError"] =
                        "ZaloPay đã xác nhận thanh toán nhưng đơn đặt vé " +
                        "không còn đủ điều kiện xác nhận. " +
                        "Vui lòng liên hệ quản trị viên để đối soát.";

                    return RedirectToAction(
                        "MyTickets");
                }

                // 8. Tao ma giao dich thanh cong
                string transactionCode =
                    "ZALOPAY-" + result.ZpTransId;

                // 9. Xac nhan thanh toan bang ham dung chung
                return CompleteBookingPayment(
                    bookingId,
                    currentUser.UserID,
                    "ZaloPay",
                    transactionCode,
                    appTransId
                );
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine(
                    "ZALOPAY CHECK ERROR: " + ex.ToString());

                TempData["BookingError"] =
                    "Không thể kiểm tra giao dịch ZaloPay. " +
                    "Vui lòng thử kiểm tra lại.";

                return RedirectToAction(
                    "Index", new { bookingId = bookingId });
            }
        }
        [HttpGet]
        public async Task<ActionResult> ZaloPayCallBack()
        {
            // 1. Lay du lieu ZaloPay tra ve
            string appId = Request.QueryString["appid"];
            string appTransId = Request.QueryString["apptransid"];
            string pmcId = Request.QueryString["pmcid"];
            string bankCode = Request.QueryString["bankcode"];
            string amount = Request.QueryString["amount"];
            string discountAmount = Request.QueryString["discountamount"];
            string status = Request.QueryString["status"];
            string checksum = Request.QueryString["checksum"];

            // 2. Kiem tra thong tin ung dung
            string configuredAppId =
                ConfigurationManager.AppSettings["ZaloPayAppId"];

            if (string.IsNullOrWhiteSpace(configuredAppId) ||
                appId != configuredAppId.Trim() ||
                string.IsNullOrWhiteSpace(appTransId) ||
                string.IsNullOrWhiteSpace(checksum))
            {
                TempData["BookingError"] =
                    "Thông tin giao dịch ZaloPay không hợp lệ.";

                return RedirectToAction("Index", "Flights");
            }

            // 3. Kiem tra chu ky bao mat
            bool isValid = _zaloPayService.VerifyRedirectChecksum(
                appId,
                appTransId,
                pmcId,
                bankCode,
                amount,
                discountAmount,
                status,
                checksum
            );

            if (!isValid)
            {
                TempData["BookingError"] =
                    "Chữ ký bảo mật ZaloPay không hợp lệ.";

                return RedirectToAction("Index", "Flights");
            }

            // 4. Lay BookingID tu appTransId
            string[] parts = appTransId.Split('_');

            int bookingId;

            if (parts.Length != 3 ||
                !int.TryParse(parts[1], out bookingId) ||
                bookingId <= 0)
            {
                TempData["BookingError"] =
                    "Không xác định được đơn đặt vé.";

                return RedirectToAction("Index", "Flights");
            }

            // 5. Kiem tra tai khoan khach hang
            string email = User.Identity.Name;

            var currentUser = db.Users
                .AsNoTracking()
                .FirstOrDefault(u => u.Email == email);

            if (currentUser == null ||
                currentUser.Role != "Customer")
            {
                return new HttpStatusCodeResult(
                    HttpStatusCode.Forbidden);
            }

            // 6. Kiem tra quyen so huu don dat ve
            var booking = db.Bookings
                .AsNoTracking()
                .FirstOrDefault(b =>
                    b.BookingID == bookingId &&
                    b.UserID == currentUser.UserID);

            if (booking == null)
            {
                return HttpNotFound(
                    "Không tìm thấy đơn đặt vé.");
            }

            try
            {
                // 7. Truy van giao dich tu may chu ZaloPay
                var result =
                    await _zaloPayService.QueryOrderAsync(appTransId);

                if (result == null ||
                    result.ReturnCode != 1 ||
                    result.IsProcessing)
                {
                    TempData["BookingError"] =
                        "ZaloPay chưa xác nhận thanh toán thành công.";

                    return RedirectToAction(
                        "Index", new { bookingId = bookingId });
                }

                // 8. Doi chieu so tien thanh toan
                if (result.Amount != booking.TotalAmount)
                {
                    TempData["BookingError"] =
                        "Số tiền giao dịch ZaloPay không hợp lệ.";

                    return RedirectToAction("Index", "Flights");
                }

                // 9. Kiem tra ma giao dich
                if (result.ZpTransId <= 0)
                {
                    TempData["BookingError"] =
                        "Mã giao dịch ZaloPay không hợp lệ.";

                    return RedirectToAction("Index", "Flights");
                }

                string transactionCode =
                    "ZALOPAY-" + result.ZpTransId;

                // 10. Su dung ham xac nhan thanh toan chung
                return CompleteBookingPayment(
                    bookingId,
                    currentUser.UserID,
                    "ZaloPay",
                    transactionCode,
                    appTransId
                );
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine(
                    "ZALOPAY VERIFY ERROR: " + ex.ToString());

                TempData["BookingError"] =
                    "Không thể xác minh giao dịch ZaloPay.";

                return RedirectToAction(
                    "Index", new { bookingId = bookingId });
            }
        }
    }
}