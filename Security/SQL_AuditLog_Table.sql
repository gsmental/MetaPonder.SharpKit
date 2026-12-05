-- ═══════════════════════════════════════════════════════════════
--  MetaPonder.SharpKit — Audit Log Table & Stored Procedures
--  Tracks WHO did WHAT and WHEN for compliance & debugging
-- ═══════════════════════════════════════════════════════════════

IF NOT EXISTS (SELECT * FROM sys.tables WHERE name = 'tbl_AuditLog')
BEGIN
    CREATE TABLE tbl_AuditLog
    (
        AuditId       BIGINT IDENTITY(1,1) PRIMARY KEY,
        [Action]      NVARCHAR(50)       NOT NULL,   -- INSERT, UPDATE, DELETE, LOGIN, EXPORT
        Entity        NVARCHAR(200)      NOT NULL,   -- Table/Module name
        EntityId      NVARCHAR(100)      NULL,       -- Record ID affected
        Details       NVARCHAR(MAX)      NULL,       -- What happened
        OldValue      NVARCHAR(MAX)      NULL,       -- Previous value (for updates)
        NewValue      NVARCHAR(MAX)      NULL,       -- New value (for updates)
        UserId        INT                NULL,       -- Who did it
        IpAddress     NVARCHAR(50)       NULL,       -- From where
        CreatedAt     DATETIME           NOT NULL DEFAULT GETDATE()
    );

    CREATE NONCLUSTERED INDEX IX_AuditLog_Entity
        ON tbl_AuditLog (Entity, EntityId);

    CREATE NONCLUSTERED INDEX IX_AuditLog_UserId
        ON tbl_AuditLog (UserId);

    CREATE NONCLUSTERED INDEX IX_AuditLog_CreatedAt
        ON tbl_AuditLog (CreatedAt DESC);

    CREATE NONCLUSTERED INDEX IX_AuditLog_Action
        ON tbl_AuditLog ([Action]);

    PRINT 'Table tbl_AuditLog created.';
END
GO

-- ─── Insert audit log ───
IF EXISTS (SELECT * FROM sys.procedures WHERE name = 'usp_InsertAuditLog')
    DROP PROCEDURE usp_InsertAuditLog;
GO

CREATE PROCEDURE usp_InsertAuditLog
    @Action      NVARCHAR(50),
    @Entity      NVARCHAR(200),
    @EntityId    NVARCHAR(100)  = NULL,
    @Details     NVARCHAR(MAX)  = NULL,
    @OldValue    NVARCHAR(MAX)  = NULL,
    @NewValue    NVARCHAR(MAX)  = NULL,
    @UserId      INT            = NULL,
    @IpAddress   NVARCHAR(50)   = NULL
AS
BEGIN
    SET NOCOUNT ON;
    INSERT INTO tbl_AuditLog ([Action], Entity, EntityId, Details, OldValue, NewValue, UserId, IpAddress)
    VALUES (@Action, @Entity, @EntityId, @Details, @OldValue, @NewValue, @UserId, @IpAddress);
END
GO

-- ─── Get history for entity ───
IF EXISTS (SELECT * FROM sys.procedures WHERE name = 'usp_GetAuditHistory')
    DROP PROCEDURE usp_GetAuditHistory;
GO

CREATE PROCEDURE usp_GetAuditHistory
    @Entity    NVARCHAR(200),
    @EntityId  NVARCHAR(100) = NULL,
    @Top       INT = 50
AS
BEGIN
    SET NOCOUNT ON;
    SELECT TOP (@Top)
        AuditId, [Action], Entity, EntityId, Details,
        OldValue, NewValue, UserId, IpAddress, CreatedAt
    FROM tbl_AuditLog
    WHERE Entity = @Entity
      AND (@EntityId IS NULL OR EntityId = @EntityId)
    ORDER BY AuditId DESC;
END
GO

-- ─── Get user activity ───
IF EXISTS (SELECT * FROM sys.procedures WHERE name = 'usp_GetUserAudit')
    DROP PROCEDURE usp_GetUserAudit;
GO

CREATE PROCEDURE usp_GetUserAudit
    @UserId INT,
    @Top    INT = 50
AS
BEGIN
    SET NOCOUNT ON;
    SELECT TOP (@Top)
        AuditId, [Action], Entity, EntityId, Details, CreatedAt
    FROM tbl_AuditLog
    WHERE UserId = @UserId
    ORDER BY AuditId DESC;
END
GO

-- ─── Cleanup old audit logs (keep 1 year) ───
IF EXISTS (SELECT * FROM sys.procedures WHERE name = 'usp_CleanupOldAuditLogs')
    DROP PROCEDURE usp_CleanupOldAuditLogs;
GO

CREATE PROCEDURE usp_CleanupOldAuditLogs
    @DaysToKeep INT = 365
AS
BEGIN
    SET NOCOUNT ON;
    DELETE FROM tbl_AuditLog
    WHERE CreatedAt < DATEADD(DAY, -@DaysToKeep, GETDATE());
    SELECT @@ROWCOUNT AS DeletedCount;
END
GO

PRINT 'All audit log objects created.';
