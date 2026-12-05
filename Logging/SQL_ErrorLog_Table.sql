-- ═══════════════════════════════════════════════════════════════
--  MetaPonder.SharpKit — Error Log Table & Stored Procedure
--  Run this ONCE on your database (PtuDocs or whichever DB you choose)
-- ═══════════════════════════════════════════════════════════════

-- ─── TABLE ───
IF NOT EXISTS (SELECT * FROM sys.tables WHERE name = 'tbl_ErrorLog')
BEGIN
    CREATE TABLE tbl_ErrorLog
    (
        LogId            BIGINT IDENTITY(1,1) PRIMARY KEY,
        ErrorMessage     NVARCHAR(MAX)      NOT NULL,
        StackTrace       NVARCHAR(MAX)      NULL,
        InnerException   NVARCHAR(MAX)      NULL,
        ExceptionType    NVARCHAR(500)      NULL,       -- e.g. "System.NullReferenceException", "Warning", "Critical"
        Controller       NVARCHAR(200)      NULL,       -- which controller
        [Action]         NVARCHAR(200)      NULL,       -- which action/method
        StoredProcedure  NVARCHAR(200)      NULL,       -- which SP was called
        InputParameters  NVARCHAR(MAX)      NULL,       -- JSON of input params
        UserId           INT                NULL,       -- who triggered it
        IpAddress        NVARCHAR(50)       NULL,
        RequestUrl       NVARCHAR(1000)     NULL,
        CallerMethod     NVARCHAR(200)      NULL,       -- auto-captured method name
        CallerFile       NVARCHAR(200)      NULL,       -- auto-captured file name
        CallerLine       INT                NULL,       -- auto-captured line number
        MachineName      NVARCHAR(100)      NULL,       -- server name
        LoggedAt         DATETIME           NOT NULL DEFAULT GETDATE(),
        IsResolved       BIT                NOT NULL DEFAULT 0,
        ResolvedBy       NVARCHAR(100)      NULL,
        ResolvedAt       DATETIME           NULL,
        Notes            NVARCHAR(MAX)      NULL        -- developer notes on fix
    );

    -- Index for fast querying by date
    CREATE NONCLUSTERED INDEX IX_ErrorLog_LoggedAt
        ON tbl_ErrorLog (LoggedAt DESC);

    -- Index for filtering by controller
    CREATE NONCLUSTERED INDEX IX_ErrorLog_Controller
        ON tbl_ErrorLog (Controller, [Action]);

    -- Index for unresolved errors
    CREATE NONCLUSTERED INDEX IX_ErrorLog_Unresolved
        ON tbl_ErrorLog (IsResolved) WHERE IsResolved = 0;

    PRINT 'Table tbl_ErrorLog created successfully.';
END
GO

-- ─── INSERT STORED PROCEDURE ───
IF EXISTS (SELECT * FROM sys.procedures WHERE name = 'usp_InsertErrorLog')
    DROP PROCEDURE usp_InsertErrorLog;
GO

CREATE PROCEDURE usp_InsertErrorLog
    @ErrorMessage     NVARCHAR(MAX),
    @StackTrace       NVARCHAR(MAX)  = NULL,
    @InnerException   NVARCHAR(MAX)  = NULL,
    @ExceptionType    NVARCHAR(500)  = NULL,
    @Controller       NVARCHAR(200)  = NULL,
    @Action           NVARCHAR(200)  = NULL,
    @StoredProcedure  NVARCHAR(200)  = NULL,
    @InputParameters  NVARCHAR(MAX)  = NULL,
    @UserId           INT            = NULL,
    @IpAddress        NVARCHAR(50)   = NULL,
    @RequestUrl       NVARCHAR(1000) = NULL,
    @CallerMethod     NVARCHAR(200)  = NULL,
    @CallerFile       NVARCHAR(200)  = NULL,
    @CallerLine       INT            = NULL,
    @MachineName      NVARCHAR(100)  = NULL
AS
BEGIN
    SET NOCOUNT ON;

    INSERT INTO tbl_ErrorLog
    (
        ErrorMessage, StackTrace, InnerException, ExceptionType,
        Controller, [Action], StoredProcedure, InputParameters,
        UserId, IpAddress, RequestUrl,
        CallerMethod, CallerFile, CallerLine, MachineName
    )
    VALUES
    (
        @ErrorMessage, @StackTrace, @InnerException, @ExceptionType,
        @Controller, @Action, @StoredProcedure, @InputParameters,
        @UserId, @IpAddress, @RequestUrl,
        @CallerMethod, @CallerFile, @CallerLine, @MachineName
    );
END
GO

-- ─── HELPER: Get recent errors ───
IF EXISTS (SELECT * FROM sys.procedures WHERE name = 'usp_GetRecentErrors')
    DROP PROCEDURE usp_GetRecentErrors;
GO

CREATE PROCEDURE usp_GetRecentErrors
    @Top INT = 50,
    @Controller NVARCHAR(200) = NULL,
    @FromDate DATETIME = NULL,
    @UnresolvedOnly BIT = 0
AS
BEGIN
    SET NOCOUNT ON;

    SELECT TOP (@Top)
        LogId, ErrorMessage, ExceptionType,
        Controller, [Action], StoredProcedure,
        UserId, LoggedAt, IsResolved,
        CallerFile, CallerLine
    FROM tbl_ErrorLog
    WHERE (@Controller IS NULL OR Controller = @Controller)
      AND (@FromDate IS NULL OR LoggedAt >= @FromDate)
      AND (@UnresolvedOnly = 0 OR IsResolved = 0)
    ORDER BY LogId DESC;
END
GO

-- ─── HELPER: Mark error as resolved ───
IF EXISTS (SELECT * FROM sys.procedures WHERE name = 'usp_ResolveError')
    DROP PROCEDURE usp_ResolveError;
GO

CREATE PROCEDURE usp_ResolveError
    @LogId BIGINT,
    @ResolvedBy NVARCHAR(100),
    @Notes NVARCHAR(MAX) = NULL
AS
BEGIN
    SET NOCOUNT ON;

    UPDATE tbl_ErrorLog
    SET IsResolved = 1,
        ResolvedBy = @ResolvedBy,
        ResolvedAt = GETDATE(),
        Notes = @Notes
    WHERE LogId = @LogId;
END
GO

-- ─── HELPER: Auto-cleanup old resolved errors (run monthly) ───
IF EXISTS (SELECT * FROM sys.procedures WHERE name = 'usp_CleanupOldErrors')
    DROP PROCEDURE usp_CleanupOldErrors;
GO

CREATE PROCEDURE usp_CleanupOldErrors
    @DaysToKeep INT = 90
AS
BEGIN
    SET NOCOUNT ON;

    DELETE FROM tbl_ErrorLog
    WHERE IsResolved = 1
      AND LoggedAt < DATEADD(DAY, -@DaysToKeep, GETDATE());

    SELECT @@ROWCOUNT AS DeletedCount;
END
GO

PRINT 'All error logging objects created successfully.';
