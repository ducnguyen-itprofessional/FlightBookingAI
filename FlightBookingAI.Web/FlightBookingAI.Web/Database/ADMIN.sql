
-- TẠO BẢNG QUẢN TRỊ ADMIN
-- Database phải là database của FlightBookingAI

IF OBJECT_ID(N'dbo.Admins', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.Admins
    (
        AdminId INT IDENTITY(1,1) PRIMARY KEY,

        FullName NVARCHAR(100) NOT NULL,

        Email NVARCHAR(150) NOT NULL,

        Phone VARCHAR(15) NOT NULL,

        PasswordHash NVARCHAR(255) NOT NULL,

        Role NVARCHAR(30) NOT NULL
            CONSTRAINT DF_Admins_Role DEFAULT N'Admin',

        IsActive BIT NOT NULL
            CONSTRAINT DF_Admins_IsActive DEFAULT 0,

        CreatedAt DATETIME2 NOT NULL
            CONSTRAINT DF_Admins_CreatedAt DEFAULT SYSDATETIME(),

        CONSTRAINT UQ_Admins_Email UNIQUE (Email)
    );

    PRINT N'Tạo bảng Admins thành công!';
END
ELSE
BEGIN
    PRINT N'Bảng Admins đã tồn tại!';
END;
