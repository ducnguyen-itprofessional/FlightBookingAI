SELECT COUNT(*) AS TongSoKhachHang
FROM Users;

SELECT COUNT(*) AS TongSoChuyenBay
FROM Flights;

SELECT TOP 10 UserID, FullName, Email
FROM Users;

SELECT TOP 10 FlightID, FlightNumber, Price, AvailableSeats
FROM Flights;