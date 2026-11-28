USE FlightBookingAI;
GO

SET XACT_ABORT ON;

BEGIN TRY
    BEGIN TRANSACTION;

    -- 1. Tim rang buoc CHECK cu
    DECLARE @ConstraintName SYSNAME;
    DECLARE @Sql NVARCHAR(MAX);

    SELECT @ConstraintName = cc.name
    FROM sys.check_constraints cc
    INNER JOIN sys.columns c
        ON cc.parent_object_id = c.object_id
        AND cc.parent_column_id = c.column_id
    WHERE cc.parent_object_id = OBJECT_ID('dbo.Payments')
        AND c.name = 'PaymentMethod';

    -- 2. Xoa rang buoc cu neu ton tai
    IF @ConstraintName IS NOT NULL
    BEGIN
        SET @Sql =
            N'ALTER TABLE dbo.Payments DROP CONSTRAINT '
            + QUOTENAME(@ConstraintName);

        EXEC sp_executesql @Sql;
    END;

    -- Ho tro chay lai script neu rang buoc moi da ton tai
    IF EXISTS
    (
        SELECT 1
        FROM sys.check_constraints
        WHERE parent_object_id = OBJECT_ID('dbo.Payments')
          AND name = 'CK_Payments_PaymentMethod'
    )
    BEGIN
        ALTER TABLE dbo.Payments
        DROP CONSTRAINT CK_Payments_PaymentMethod;
    END;

    -- 3. Tao rang buoc moi
    ALTER TABLE dbo.Payments
    WITH CHECK
    ADD CONSTRAINT CK_Payments_PaymentMethod
    CHECK
    (
        PaymentMethod IN
        (
            'VNPay',
            'ZaloPay',
            'MoMo',
            'Simulation',
            'Card',
            'BankTransfer'
        )
    );

    -- 4. Hoan tat giao dich
    COMMIT TRANSACTION;

    PRINT N'Cap nhat PaymentMethod thanh cong!';

END TRY
BEGIN CATCH

    -- Hoan tac neu co loi
    IF @@TRANCOUNT > 0
        ROLLBACK TRANSACTION;

    THROW;

END CATCH;
GO