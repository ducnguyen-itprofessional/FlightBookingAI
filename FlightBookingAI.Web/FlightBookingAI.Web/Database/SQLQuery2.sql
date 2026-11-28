SELECT
    Status,
    COUNT(*) AS SoLuong
FROM Bookings
GROUP BY Status;