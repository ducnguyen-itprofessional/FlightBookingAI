USE FlightBookingAI;
GO

ALTER PROCEDURE dbo.sp_ExpirePendingBookings
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Now DATETIME2 = SYSDATETIME();

    BEGIN TRY
        BEGIN TRANSACTION;

        -- 1. Xac dinh Booking da het han
        SELECT
            b.BookingID,
            b.FlightID
        INTO #ExpiredBookings
        FROM dbo.Bookings AS b WITH (UPDLOCK, HOLDLOCK)
        WHERE b.Status = 'Pending'
          AND DATEADD(MINUTE, 10, b.BookingDate) <= @Now

          -- Tam thoi bao ve cac don cu chua doi soat
          AND b.BookingDate >= '2026-11-29T21:00:00'

          -- Khong huy Booking co giao dich chua doi soat
          AND NOT EXISTS
          (
              SELECT 1
              FROM dbo.Payments AS p
              WHERE p.BookingID = b.BookingID
                AND p.PaymentStatus IN
                    ('Pending', 'Success', 'Completed')
          );

        -- 2. Luu danh sach ghe duoc giai phong
        CREATE TABLE #ReleasedSeats
        (
            FlightID INT NOT NULL,
            FlightSeatID INT NOT NULL
        );

        -- 3. Giai phong ghe Held
        UPDATE fs
        SET fs.Status = 'Available'
        OUTPUT
            inserted.FlightID,
            inserted.FlightSeatID
        INTO #ReleasedSeats (FlightID, FlightSeatID)
        FROM dbo.FlightSeats AS fs
        INNER JOIN dbo.BookingPassengers AS bp
            ON fs.FlightSeatID = bp.FlightSeatID
        INNER JOIN #ExpiredBookings AS eb
            ON bp.BookingID = eb.BookingID
            AND fs.FlightID = eb.FlightID
        WHERE fs.Status = 'Held'

          -- Bao ve ghe thuoc Booking khac
          AND NOT EXISTS
          (
              SELECT 1
              FROM dbo.BookingPassengers AS bp2
              INNER JOIN dbo.Bookings AS b2
                  ON bp2.BookingID = b2.BookingID
              WHERE bp2.FlightSeatID = fs.FlightSeatID
                AND b2.BookingID <> eb.BookingID
                AND b2.Status IN ('Pending', 'Confirmed')
          );

        -- 4. Hoan lai so ghe thuc su duoc giai phong
        UPDATE f
        SET f.AvailableSeats =
            f.AvailableSeats + r.ReleasedCount
        FROM dbo.Flights AS f
        INNER JOIN
        (
            SELECT
                FlightID,
                COUNT(*) AS ReleasedCount
            FROM #ReleasedSeats
            GROUP BY FlightID
        ) AS r
            ON f.FlightID = r.FlightID;

        -- 5. Huy Booking het han du dieu kien
        UPDATE b
        SET b.Status = 'Cancelled'
        FROM dbo.Bookings AS b
        INNER JOIN #ExpiredBookings AS eb
            ON b.BookingID = eb.BookingID
        WHERE b.Status = 'Pending';

        COMMIT TRANSACTION;
    END TRY

    BEGIN CATCH
        IF @@TRANCOUNT > 0
            ROLLBACK TRANSACTION;

        THROW;
    END CATCH
END;
GO

PRINT N'Cap nhat sp_ExpirePendingBookings thanh cong!';