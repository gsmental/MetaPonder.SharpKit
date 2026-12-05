# MetaPonder.SharpKit — Quick Reference Guide

> Add this DLL reference to your ASP.NET Core Web API project and follow these steps.

---

## 1. Add Reference

Right-click your project → **Add** → **Project Reference** → Select `MetaPonder.SharpKit`

Or add in `.csproj`:
```xml
<ProjectReference Include="..\MetaPonder.SharpKit\MetaPonder.SharpKit.csproj" />
```

---

## 2. Program.cs Setup (Copy-Paste This)

```csharp
using MetaPonder.SharpKit.Data;
using MetaPonder.SharpKit.Logging;
using MetaPonder.SharpKit.Security;

var builder = WebApplication.CreateBuilder(args);

// ... your services, JWT, CORS etc ...

var app = builder.Build();

// ── Step 1: Database ──
var connStr = builder.Configuration.GetConnectionString("YourDbName")!;
DbExec.Default = new DbExec(connStr);

// ── Step 2: Error Logging (auto-logs all errors to tbl_ErrorLog) ──
ErrorLogger.Init(connStr);

// ── Step 3: Audit Trail (tracks who did what) ──
AuditLogger.Init(connStr);

// ── Step 4: Security Middleware (add BEFORE UseRouting) ──
app.UseSecurityHeaders();
app.UseRateLimiter(maxRequests: 100, windowSeconds: 60);
app.UseRequestLogger(slowThresholdMs: 3000);

// ... UseRouting, UseAuthentication, MapControllers ...

app.Run();
```

### Multiple Databases?
```csharp
public static class Dbs
{
    public static DbExec Main { get; set; } = null!;
    public static DbExec Exam { get; set; } = null!;
}

// In Program.cs:
Dbs.Main = new DbExec(builder.Configuration.GetConnectionString("MainDb")!);
Dbs.Exam = new DbExec(builder.Configuration.GetConnectionString("ExamDb")!);

// Usage:
var dt = Dbs.Main.Table("usp_GetStudents", new { InstId = 5 });
var ds = Dbs.Exam.DataSet("usp_GetResults", new { RollNo = "12345" });
```

---

## 3. SQL Scripts — Run ONCE on Your Database

Run these two scripts on your database before using error logging and audit.

### 3a. Error Log Table (`Logging/SQL_ErrorLog_Table.sql`)

```sql
-- ═══════════════════════════════════════════════════════════════
--  MetaPonder.SharpKit — Error Log Table & Stored Procedures
--  Run this ONCE on your database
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
        ExceptionType    NVARCHAR(500)      NULL,
        Controller       NVARCHAR(200)      NULL,
        [Action]         NVARCHAR(200)      NULL,
        StoredProcedure  NVARCHAR(200)      NULL,
        InputParameters  NVARCHAR(MAX)      NULL,
        UserId           INT                NULL,
        IpAddress        NVARCHAR(50)       NULL,
        RequestUrl       NVARCHAR(1000)     NULL,
        CallerMethod     NVARCHAR(200)      NULL,
        CallerFile       NVARCHAR(200)      NULL,
        CallerLine       INT                NULL,
        MachineName      NVARCHAR(100)      NULL,
        LoggedAt         DATETIME           NOT NULL DEFAULT GETDATE(),
        IsResolved       BIT                NOT NULL DEFAULT 0,
        ResolvedBy       NVARCHAR(100)      NULL,
        ResolvedAt       DATETIME           NULL,
        Notes            NVARCHAR(MAX)      NULL
    );

    CREATE NONCLUSTERED INDEX IX_ErrorLog_LoggedAt
        ON tbl_ErrorLog (LoggedAt DESC);

    CREATE NONCLUSTERED INDEX IX_ErrorLog_Controller
        ON tbl_ErrorLog (Controller, [Action]);

    CREATE NONCLUSTERED INDEX IX_ErrorLog_Unresolved
        ON tbl_ErrorLog (IsResolved) WHERE IsResolved = 0;
END
GO

-- ─── INSERT ERROR ───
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
        (ErrorMessage, StackTrace, InnerException, ExceptionType,
         Controller, [Action], StoredProcedure, InputParameters,
         UserId, IpAddress, RequestUrl,
         CallerMethod, CallerFile, CallerLine, MachineName)
    VALUES
        (@ErrorMessage, @StackTrace, @InnerException, @ExceptionType,
         @Controller, @Action, @StoredProcedure, @InputParameters,
         @UserId, @IpAddress, @RequestUrl,
         @CallerMethod, @CallerFile, @CallerLine, @MachineName);
END
GO

-- ─── GET RECENT ERRORS ───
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

-- ─── MARK ERROR AS RESOLVED ───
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

-- ─── CLEANUP OLD RESOLVED ERRORS (run monthly) ───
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
```

### 3b. Audit Log Table (`Security/SQL_AuditLog_Table.sql`)

```sql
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
END
GO

-- ─── INSERT AUDIT LOG ───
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

-- ─── GET HISTORY FOR ENTITY ───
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

-- ─── GET USER ACTIVITY ───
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

-- ─── CLEANUP OLD AUDIT LOGS (keep 1 year) ───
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
```

---

## 4. Database Queries — DbExec

```csharp
using MetaPonder.SharpKit.Data;

// DataTable (most common)
var dt = DbExec.Default.Table("usp_GetStudents", new { InstId = 5, BrId = 10 });

// DataSet (multiple result sets)
var ds = DbExec.Default.DataSet("usp_GetAll", new { Id = 1 });

// Typed List (auto-mapped to your model class)
var list = DbExec.Default.List<StudentModel>("usp_GetStudents", new { InstId = 5 });

// Single Row
var student = DbExec.Default.Single<StudentModel>("usp_GetById", new { Id = 1 });

// Scalar (int, string, bool, DateTime — any type)
var count = DbExec.Default.Scalar<int>("usp_GetCount", new { InstId = 5 });
var name  = DbExec.Default.Scalar<string>("usp_GetName", new { Id = 1 });
var valid = DbExec.Default.Scalar<bool>("usp_IsActive", new { Id = 1 });

// Dynamic
var data = DbExec.Default.Dynamic("usp_GetAll", new { BrId = 10 });

// Execute (INSERT/UPDATE/DELETE — no return)
DbExec.Default.Exec("usp_DeleteStudent", new { RollNo = "12345" });

// Raw SQL (use only when needed)
var dt = DbExec.Default.RawSql("SELECT TOP 10 * FROM Students WHERE InstId = @InstId", new { InstId = 5 });

// Async versions
var dt = await DbExec.Default.TableAsync("usp_GetStudents", new { InstId = 5 });
var list = await DbExec.Default.ListAsync<StudentModel>("usp_GetStudents", new { InstId = 5 });
```

---

## 5. Controller Pattern — SafeTable / SafeExec / SafeList

These replace your entire **BLL + DLL layer**. One line = DB call + try-catch + error logging + ApiResponse.

```csharp
using MetaPonder.SharpKit.Data;

[ApiController]
[Route("api/[controller]/[action]")]
[Authorize]
public class StudentController : ControllerBase
{
    // GET — returns DataTable wrapped in ApiResponse
    public IActionResult GetStudents(int InstId, int BrId)
        => new ObjectResult(DbExec.Default.SafeTable("usp_GetStudents", new { InstId, BrId }));

    // GET — returns List<T> wrapped in ApiResponse
    public IActionResult GetStudentList(int InstId)
        => new ObjectResult(DbExec.Default.SafeList<StudentModel>("usp_GetStudents", new { InstId }));

    // POST — execute insert/update/delete
    public IActionResult SaveStudent(string RollNo, string Name, int InstId)
        => new ObjectResult(DbExec.Default.SafeExec("usp_SaveStudent", 
            new { RollNo, Name, InstId }, msg: "Student saved successfully"));

    // DELETE
    public IActionResult DeleteStudent(string RollNo)
        => new ObjectResult(DbExec.Default.SafeExec("usp_DeleteStudent", new { RollNo }));
}
```

### What SafeTable does internally:
```
1. Calls your stored procedure with parameters
2. If SUCCESS → returns ApiResponse { success: true, statusCode: 200, data: [...] }
3. If ERROR  → logs error to tbl_ErrorLog (SP name, params, caller, stack trace)
              → returns ApiResponse { success: false, statusCode: 500, message: "error" }
```

**No BLL file. No DLL file. No try-catch. Errors auto-logged.**

---

## 6. API Response Format

All responses use the same JSON shape — **frontend needs NO changes**:

```json
{ "success": true,  "statusCode": 200, "data": [...],  "message": "ok" }
{ "success": false, "statusCode": 500, "data": null,   "message": "error details" }
{ "success": false, "statusCode": 400, "data": null,   "message": "Invalid input" }
{ "success": false, "statusCode": 404, "data": null,   "message": "No records found" }
```

Manual usage (when you need custom logic):
```csharp
return ApiResponse.Ok(dt);              // 200 with data
return ApiResponse.Ok("Done!");         // 200 with message
return ApiResponse.NoData();            // 404
return ApiResponse.BadRequest("msg");   // 400
return ApiResponse.Fail("msg");         // 500
```

---

## 7. Validation — Check Class

```csharp
using MetaPonder.SharpKit.Validation;

Check.IsEmail("user@example.com");           // true/false
Check.IsMobile("9876543210");                // 10-digit Indian mobile
Check.IsAadhaar("123456789012");             // 12-digit
Check.IsAlphaNumeric("abc123");              // letters + digits only
Check.IsPositiveNumber("42");                // positive integer
Check.IsIPv4("192.168.1.1");                 // valid IP
Check.IsSafeFileName("report.pdf");          // no path traversal
Check.RequireAll("val1", "val2", "val3");    // all non-empty
Check.RequireAllNumeric("1", "2", "3");      // all numeric

// File upload validation (magic bytes check)
var result = Check.IsValidFile("photo.jpg", fileBytes, maxSizeKB: 500, "jpg", "png", "pdf");
if (!result.IsValid)
    return ApiResponse.BadRequest(result.Error);
```

---

## 8. Validation Attributes — On Model Properties

```csharp
using MetaPonder.SharpKit.Validation;

public class StudentFormModel
{
    [RollNo]              // validates roll number format
    public string RollNo { get; set; }

    [Mobile]              // 10-digit Indian mobile
    public string Phone { get; set; }

    [Aadhaar]             // 12-digit aadhaar number
    public string AadhaarNo { get; set; }

    [PositiveInt]         // must be > 0
    public int InstId { get; set; }

    [NotEmpty]            // required, non-whitespace
    public string Name { get; set; }

    [SafeFileName]        // blocks ../path/traversal
    public string? FileName { get; set; }

    [EmailAddressStrict]  // strict email format
    public string Email { get; set; }

    [IPAddress]           // valid IPv4
    public string? Ip { get; set; }
}

// In Controller — ASP.NET validates AUTOMATICALLY:
[HttpPost]
public IActionResult Save([FromBody] StudentFormModel model)
{
    // If model is invalid, ASP.NET returns 400 BEFORE this code runs
    return new ObjectResult(DbExec.Default.SafeExec("usp_SaveStudent",
        new { model.RollNo, model.Name, model.Phone, model.InstId }));
}
```

---

## 9. Security

### Input Sanitization
```csharp
using MetaPonder.SharpKit.Security;

// XSS Prevention — clean user input before displaying
var clean = InputSanitizer.SanitizeHtml(userInput);     // removes <script>, onclick, etc.
var encoded = InputSanitizer.EncodeHtml(userInput);     // full HTML encode
var text = InputSanitizer.StripHtmlTags(userInput);     // removes ALL tags

// SQL Injection Detection (extra safety for RawSql)
if (!InputSanitizer.IsSafeSqlParam(userInput))
    return ApiResponse.BadRequest("Invalid characters");

// Path Traversal Prevention
var safeFile = InputSanitizer.StripPath(uploadedFileName);  // removes ../ 
bool ok = InputSanitizer.IsPathSafe(filePath, @"D:\Uploads");
```

### Data Masking (for logs — never log raw sensitive data)
```csharp
InputSanitizer.MaskMobile("9876543210");        // "98****3210"
InputSanitizer.MaskEmail("user@example.com");   // "u***@example.com"
InputSanitizer.MaskAadhaar("123456789012");     // "1234****9012"
InputSanitizer.Mask("any secret", showChars: 2); // "an*****et"
```

### JWT Helper
```csharp
using MetaPonder.SharpKit.Security;

var userId = JwtHelper.GetUserId(HttpContext);
var name   = JwtHelper.GetUserName(HttpContext);
var roleId = JwtHelper.GetRoleId(HttpContext);
var ip     = JwtHelper.GetClientIp(HttpContext);
var claim  = JwtHelper.GetClaim(HttpContext, "CustomClaimName");

if (JwtHelper.IsTokenExpiringSoon(HttpContext, withinMinutes: 5))
{
    // refresh token logic
}
```

### Audit Trail
```csharp
using MetaPonder.SharpKit.Security;

// Log important actions
AuditLogger.Log("INSERT", "Student", "Added RollNo=12345", userId: 5, ipAddress: ip);
AuditLogger.Log("UPDATE", "FeeRecord", "Amount 5000→6000", userId: 5, 
    entityId: "FEE-001", oldValue: "5000", newValue: "6000");
AuditLogger.Log("DELETE", "Announcement", "Deleted ID=42", userId: 5);
AuditLogger.Log("LOGIN", "Auth", "Login successful", userId: 5, ipAddress: ip);
AuditLogger.Log("EXPORT", "Report", "Downloaded DMC for RollNo=12345", userId: 5);

// Query audit history
var history = AuditLogger.GetHistory("Student", entityId: "12345");
var userActions = AuditLogger.GetUserActivity(userId: 5);
```

---

## 10. Error Logging

Errors are **auto-logged** when you use `SafeTable`, `SafeExec`, `SafeList`, or `Safe.Run()`.

For manual logging:
```csharp
using MetaPonder.SharpKit.Logging;

// Log an exception manually
try { /* something */ }
catch (Exception ex)
{
    ErrorLogger.Log(ex, userId: 5, controller: "Student", action: "Save", spName: "usp_Save");
}

// Log a warning (not from exception)
ErrorLogger.LogMessage("User tried 3 wrong passwords", severity: "Warning", userId: 5);

// Query errors (for admin dashboard)
var recentErrors = ErrorLogger.GetRecentErrors(top: 50);
int todayCount = ErrorLogger.TodayErrorCount();
```

---

## 11. DataTable Extensions

```csharp
using MetaPonder.SharpKit.Extensions;

dt.ToDynamic();                    // DataTable → List<dynamic>
dt.ToList<StudentModel>();         // DataTable → List<T>
students.ToDataTable();            // List<T> → DataTable
dt.ToXmlString();                  // DataTable → XML string
jsonString.JsonToDataTable();      // JSON string → DataTable
reader.ToDataSet();                // IDataReader → DataSet
```

---

## 12. Utility Helpers

```csharp
using MetaPonder.SharpKit.Utility;

// DateTime (IST)
DateTimeHelper.IstNow();                  // current IST time
DateTimeHelper.IsSameWeek(d1, d2);
DateTimeHelper.IsSameMonth(d1, d2);
DateTimeHelper.WeekStart(DateTime.Now);
DateTimeHelper.MonthStart(DateTime.Now);
DateTimeHelper.ToYMD();                   // "20261205"
DateTimeHelper.ToYMDHMS();                // "20261205123500"

// Random & Text
TextHelper.Random(10);                    // "aB3xK9mN2p"
TextHelper.RandomDigits(6);              // "482917"
TextHelper.RandomAlphaUpper(8);          // "A3B9K2M5"
TextHelper.Guid();                        // "a1b2c3d4..."
TextHelper.GuidDouble();                  // 64 hex chars
TextHelper.Truncate("long text", 5);     // "long ..."
TextHelper.RemoveIllegalChars("a@b#c");  // "abc"
TextHelper.DigitsToWords("123");         // "One Two Three"

// IP Address
IpHelper.ToLong("192.168.1.1");          // 3232235777
IpHelper.ToDotted(3232235777);           // "192.168.1.1"

// File
FileHelper.EnsureDirectory(@"D:\Uploads\Photos");
FileHelper.GetExtension("report.pdf");   // "pdf"
```

---

## STEP 10: File Access Guard — Block Sensitive File Downloads

Prevents anyone from downloading `.cs`, `.config`, `.json`, `.xml`, `.csproj`, `.env`, `.dll`, `.sql`, `.key`, `.pem` and 40+ other sensitive file types directly from the browser.

### Setup (one line in Program.cs — BEFORE `app.UseStaticFiles()`)

```csharp
app.UseFileAccessGuard();   // ← Add this BEFORE UseStaticFiles()
app.UseStaticFiles();       // Only serves safe files now
```

### What Gets Blocked

| Category | Extensions / Paths |
|---|---|
| Source code | `.cs`, `.vb`, `.cshtml`, `.razor`, `.csx` |
| Config files | `.config`, `.json`, `.xml`, `.yml`, `.yaml`, `.env`, `.ini` |
| Project files | `.csproj`, `.sln`, `.props`, `.targets`, `.nuspec` |
| Binaries | `.dll`, `.pdb`, `.exe` |
| Database | `.mdf`, `.ldf`, `.db`, `.sqlite`, `.bak`, `.sql` |
| Secrets/Keys | `.key`, `.pem`, `.pfx`, `.cer`, `.crt` |
| Logs | `.log` |
| Scripts | `.bat`, `.cmd`, `.ps1`, `.sh` |
| Paths | `/.git/`, `/bin/`, `/obj/`, `/properties/`, `/node_modules/` |
| Specific files | `appsettings.json`, `web.config`, `program.cs`, `startup.cs`, `dockerfile`, etc. |

> **Security:** Returns **404** (not 403) — doesn't reveal the file exists. Path traversal (`..`, `%2e`, null bytes) also blocked.

### Custom Options

```csharp
// Block additional extensions
app.UseFileAccessGuard(extraExtensions: new[] { ".tmp", ".old", ".backup" });

// Allow specific paths (e.g., public XML feed)
app.UseFileAccessGuard(allowPaths: new[] { "/api/feed.xml", "/public/data.json" });

// Both together
app.UseFileAccessGuard(
    extraExtensions: new[] { ".tmp" },
    allowPaths: new[] { "/rss.xml" });
```

### Complete Program.cs Security Pipeline

```csharp
app.UseFileAccessGuard();                              // Block sensitive files
app.UseSecurityHeaders();                              // XSS, clickjacking headers
app.UseRateLimiter(maxRequests: 100, windowSeconds: 60); // Brute-force protection
app.UseRequestLogger(slowThresholdMs: 3000);           // Log slow/suspicious requests
app.UseStaticFiles();                                  // Only AFTER FileAccessGuard
```

---

## STEP 11: Secure FTP

### Setup in Program.cs

```csharp
using MetaPonder.SharpKit.Ftp;

// Single FTP server (default port 21)
SecureFtp.Default = new SecureFtp("ftp://192.168.1.100", "user", "pass");

// With custom port
SecureFtp.Default = new SecureFtp("ftp://192.168.1.100", "user", "pass", port: 2121);

// With SSL on port 990 (recommended for production)
SecureFtp.Default = new SecureFtp("ftp://192.168.1.100", "user", "pass", port: 990, useSsl: true);
```

### Constructor Parameters

```
SecureFtp(string host, string username, string password, int port = 21, bool useSsl = false, bool usePassive = true)
```

| Parameter   | Default | Description                              |
|-------------|---------|------------------------------------------|
| host        | —       | FTP server address (ftp://192.168.1.100) |
| username    | —       | FTP username                             |
| password    | —       | FTP password                             |
| port        | 21      | FTP port number (21, 990, 2121, etc.)    |
| useSsl      | false   | Enable FTPS (SSL/TLS encryption)         |
| usePassive  | true    | Use passive mode (recommended)           |

### Multiple FTP Servers (like DbExec pattern)

```csharp
public static class Ftps
{
    public static SecureFtp Docs { get; set; } = null!;
    public static SecureFtp Photos { get; set; } = null!;
    public static SecureFtp Backup { get; set; } = null!;
}

// In Program.cs — each server can have its own port:
Ftps.Docs   = new SecureFtp("ftp://192.168.1.100", "docsUser", "pass1");                          // port 21
Ftps.Photos = new SecureFtp("ftp://192.168.1.101", "photoUser", "pass2", port: 2121);              // port 2121
Ftps.Backup = new SecureFtp("ftp://10.0.0.50", "backupUser", "pass3", port: 990, useSsl: true);    // FTPS on 990
```

### FtpConfig — Per-Project File Rules

```csharp
// Custom config — only allow specific extensions
var photoConfig = new FtpConfig("StudentPhotos", maxSizeKB: 500, "jpg", "png", "jpeg");
var docConfig   = new FtpConfig("Documents", maxSizeKB: 5120, "pdf", "doc", "docx");
var resultConfig = new FtpConfig("Results", maxSizeKB: 10240, "pdf", "xlsx");

// Pre-built configs for common use cases
var config = FtpConfig.Photos();      // jpg, jpeg, png, gif, bmp, webp (2MB)
var config = FtpConfig.Documents();   // pdf, doc, docx, xls, xlsx, etc. (10MB)
var config = FtpConfig.Images();      // jpg, jpeg, png, gif, bmp, svg, webp, tiff (5MB)
var config = FtpConfig.All();         // all files except executables (10MB)
```

> **Security:** Dangerous extensions (exe, bat, cmd, php, js, ps1, dll, etc.) are **ALWAYS blocked** regardless of config.

### Upload

```csharp
// From byte array (e.g., IFormFile)
var config = FtpConfig.Photos(maxSizeKB: 500);
var result = SecureFtp.Default.Upload(fileBytes, "photo.jpg", "/StudentPhotos/2026/", config);
if (!result.Success) return ApiResponse.BadRequest(result.Message);

// From Stream (IFormFile directly)
var result = SecureFtp.Default.Upload(file.OpenReadStream(), file.FileName,
    "/Uploads/", config, userId: 5);

// From local file path
var result = SecureFtp.Default.UploadFromPath(@"D:\temp\report.pdf",
    "/Documents/", FtpConfig.Documents());

// With custom file name on server
var result = SecureFtp.Default.Upload(fileBytes, "photo.jpg",
    "/Photos/", config, customFileName: "student_12345");
// Saves as "student_12345.jpg" (keeps original extension)
```

**8 Security Layers on Upload:**
1. Filename sanitization (strips path traversal)
2. Extension whitelist (per FtpConfig)
3. Dangerous extension blacklist (always blocked)
4. File size check (per FtpConfig)
5. Magic bytes validation (file content matches extension)
6. Empty file rejection
7. Audit trail logging
8. Error logging on failure

### Download

```csharp
// Download to memory
var (bytes, result) = SecureFtp.Default.Download("/Documents/report.pdf");
if (result.Success)
    return File(bytes!, "application/pdf", result.FileName);

// Download to local disk
var result = SecureFtp.Default.DownloadToPath(
    "/Documents/report.pdf",
    @"D:\Downloads\report.pdf");
```

### Secure Delete (requires reason for audit)

```csharp
// Secure delete — requires who and why
var result = SecureFtp.Default.Delete(
    "/OldFiles/report.pdf",
    deletedBy: "Admin",
    reason: "Document expired per retention policy");

// Simple delete (when FtpConfig.RequireDeleteReason = false)
var result = SecureFtp.Default.DeleteSimple("/TempFiles/draft.pdf", userId: 5);
```

> **Security:** Root directory deletion is blocked. Every delete is audit-logged.

### File Operations

```csharp
// Check if file exists
bool exists = SecureFtp.Default.FileExists("/Photos/student_123.jpg");

// Get file size
long size = SecureFtp.Default.GetFileSize("/Documents/report.pdf"); // bytes, -1 if not found

// List files in directory
List<string> files = SecureFtp.Default.ListFiles("/StudentPhotos/2026/");

// Rename / Move
var result = SecureFtp.Default.Rename(
    "/OldFolder/file.pdf",
    "/NewFolder/renamed_file.pdf");
```

### Complete Controller Example with FTP

```csharp
using MetaPonder.SharpKit;
using MetaPonder.SharpKit.Data;
using MetaPonder.SharpKit.Ftp;
using MetaPonder.SharpKit.Security;

[ApiController]
[Route("api/[controller]/[action]")]
[Authorize]
public class DocumentController : ControllerBase
{
    private static readonly FtpConfig DocConfig =
        new("ProjectDocs", maxSizeKB: 5120, "pdf", "doc", "docx", "xlsx");

    [HttpPost]
    public IActionResult Upload(IFormFile file, int projectId)
    {
        var userId = JwtHelper.GetUserId(HttpContext);
        var result = SecureFtp.Default.Upload(
            file.OpenReadStream(),
            file.FileName,
            $"/Projects/{projectId}/Documents/",
            DocConfig,
            userId: userId);

        return result.Success
            ? new ObjectResult(ApiResponse.Ok(new { result.RemotePath, result.FileName }))
            : new ObjectResult(ApiResponse.BadRequest(result.Message));
    }

    [HttpGet]
    public IActionResult Download(string path)
    {
        var userId = JwtHelper.GetUserId(HttpContext);
        var (bytes, result) = SecureFtp.Default.Download(path, userId);
        if (!result.Success) return NotFound(ApiResponse.Fail(result.Message));
        return File(bytes!, "application/octet-stream", result.FileName);
    }

    [HttpDelete]
    public IActionResult Delete(string path, string reason)
    {
        var userId = JwtHelper.GetUserId(HttpContext);
        var userName = JwtHelper.GetUserName(HttpContext) ?? "Unknown";
        var result = SecureFtp.Default.Delete(path, deletedBy: userName, reason: reason, userId: userId);
        return new ObjectResult(result.Success ? ApiResponse.Ok(result.Message) : ApiResponse.Fail(result.Message));
    }
}
```

---

## STEP 12: Bulk Insert — Insert 1000+ Rows in One Shot

### Basic — Insert all columns

```csharp
using MetaPonder.SharpKit.Data;

// From DataTable (all columns)
var result = BulkInsertHelper.Insert(dataTable, "tbl_Student");

// From List<T>
var result = BulkInsertHelper.Insert(studentList, "tbl_Student");
```

### Select Specific Columns (10 columns in DataTable, insert only 2)

```csharp
// DataTable has: RollNo, Name, FatherName, Mobile, Email, Address, DOB, BrId, SemId, Photo
// Insert only 3 columns:
var result = BulkInsertHelper.Insert(dt, "tbl_StudentImport",
    columns: "RollNo", "Name", "BrId");
```

### Map Columns (DataTable names ≠ DB column names)

```csharp
// Excel column "Student Name" → DB column "Name"
var result = BulkInsertHelper.Insert(dt, "tbl_StudentImport",
    map: new Dictionary<string, string>
    {
        { "Roll No.",     "RollNo" },
        { "Student Name", "Name" },
        { "Branch ID",    "BrId" }
    });
```

### Exclude Columns (insert all EXCEPT these)

```csharp
// Insert everything except Id, CreatedAt, IsDeleted
var result = BulkInsertHelper.InsertExclude(dt, "tbl_Student",
    exclude: "Id", "CreatedAt", "IsDeleted");
```

### Fluent Builder (complex scenarios)

```csharp
var result = BulkInsertHelper.For("tbl_Student")
    .Column("RollNo")                              // same name
    .Column("StudentName", toDbColumn: "Name")     // rename
    .Column("BrId")
    .BatchSize(500)
    .Timeout(300)
    .WithTransaction()
    .Insert(dataTable);
```

### With Stored Procedure (TVP — Table-Valued Parameter)

```csharp
// Step 1: Create SQL Type (run once)
// CREATE TYPE StudentTableType AS TABLE (RollNo VARCHAR(20), Name NVARCHAR(100), BrId INT);

// Step 2: Create SP
// CREATE PROCEDURE usp_BulkInsertStudents @Data StudentTableType READONLY AS
// BEGIN INSERT INTO tbl_Student SELECT * FROM @Data; END

// Step 3: Call from C#
var result = BulkInsertHelper.InsertWithSP(dt, "usp_BulkInsertStudents", "StudentTableType");

// From List<T>
var result = BulkInsertHelper.InsertWithSP(studentList, "usp_BulkInsertStudents", "StudentTableType");
```

### TVP with Other Parameters

When your SP needs both table data AND extra parameters (InstId, SessionId, etc.):

```sql
-- SQL Server: SP with TVP + other params
CREATE PROCEDURE usp_BulkInsertStudents
    @Data StudentTableType READONLY,
    @InstId INT,
    @SessionId INT,
    @CreatedBy NVARCHAR(50)
AS
BEGIN
    INSERT INTO tbl_Student (RollNo, Name, BrId, InstId, SessionId, CreatedBy)
    SELECT RollNo, Name, BrId, @InstId, @SessionId, @CreatedBy
    FROM @Data;
END
```

```csharp
// C# — pass other params as anonymous object
var result = BulkInsertHelper.InsertWithSP(dt, "usp_BulkInsertStudents", "StudentTableType",
    otherParams: new { InstId = 5, SessionId = 2026, CreatedBy = "Admin" });

// With custom TVP param name
var result = BulkInsertHelper.InsertWithSP(dt, "usp_ImportMarks", "MarksTableType",
    tvpParamName: "@MarksData",
    otherParams: new { ExamId = 101, ClassId = 3 });

// From List<T> with other params
var result = BulkInsertHelper.InsertWithSP(studentList, "usp_BulkInsertStudents", "StudentTableType",
    otherParams: new { InstId = 5, SessionId = 2026, CreatedBy = "Admin" });
```

### Check Result

```csharp
if (result.Success)
    return ApiResponse.Ok($"{result.RowsSent} rows inserted.");
else
    return ApiResponse.Fail(result.Message);
```

---

## STEP 13: CacheHelper — Stop Hitting DB for Same Data

### Basic Usage

```csharp
using MetaPonder.SharpKit.Utility;

// First call → hits DB, caches for 10 minutes
// Next calls within 10 min → returns from memory (zero DB load)
var branches = CacheHelper.Get("branches_5",
    () => DbExec.Default.Table("usp_BindBranch", new { InstId = 5 }),
    minutes: 10);

// Cache dropdown for 30 minutes (rarely changes)
var states = CacheHelper.Get("states",
    () => DbExec.Default.Table("usp_BindState"),
    minutes: 30);

// User-specific cache — 5 minutes
var menu = CacheHelper.Get($"menu_{userId}",
    () => DbExec.Default.Table("usp_GetMenu", new { userId }),
    minutes: 5);
```

### Clear Cache When Data Changes

```csharp
// When admin updates branch table
CacheHelper.Remove("branches_5");           // remove specific key

// Clear ALL branch caches (all institutes)
CacheHelper.RemoveByPrefix("branches_");    // removes branches_1, branches_2, etc.

// Clear everything
CacheHelper.Clear();
```

### Async Version

```csharp
var data = await CacheHelper.GetAsync("key",
    async () => await DbExec.Default.TableAsync("sp", new { Id = 1 }),
    minutes: 15);
```

### Force Refresh (re-fetch even if cached)

```csharp
var fresh = CacheHelper.Refresh("branches_5",
    () => DbExec.Default.Table("usp_BindBranch", new { InstId = 5 }),
    minutes: 10);
```

### Check & Stats

```csharp
bool cached = CacheHelper.Exists("states");     // is it in cache?

var stats = CacheHelper.Stats();                 // how many items cached
// stats.TotalItems, stats.ActiveItems, stats.ExpiredItems, stats.Keys
```

---

## STEP 14: BackupHelper — Database Backup & Restore

### Setup

```csharp
using MetaPonder.SharpKit.Data;

// In Program.cs
BackupHelper.Init(connectionString, @"D:\Backups\");
```

### Full Backup

```csharp
// Basic backup
var result = BackupHelper.Backup("PtuDocs");
// Creates: D:\Backups\PtuDocs_20261205_130500_FULL.bak

// With compression (50-70% smaller)
var result = BackupHelper.BackupWithCompression("PtuDocs");

// To specific folder
var result = BackupHelper.Backup("PtuDocs", @"D:\Backups\Daily\");

// Quick backup before risky operation
BackupHelper.QuickBackup("PtuDocs");
DbExec.Default.Exec("usp_DeleteOldRecords", new { Year = 2020 });
```

### Backup + Upload to FTP (Offsite Safety)

```csharp
// Backup locally → upload to FTP → delete local copy
var result = BackupHelper.BackupToFtp("PtuDocs",
    SecureFtp.Default,                    // or Ftps.Backup
    "/DBBackups/",
    deleteLocalAfterUpload: true);

// Keep local copy too
var result = BackupHelper.BackupToFtp("PtuDocs",
    Ftps.Backup, "/WeeklyBackups/",
    deleteLocalAfterUpload: false);
```

### Restore

```csharp
// WARNING: Overwrites existing database!
var result = BackupHelper.Restore("PtuDocs", @"D:\Backups\PtuDocs_20261205_FULL.bak");
```

### Cleanup Old Backups

```csharp
// Delete backups older than 30 days
int deleted = BackupHelper.CleanupOldBackups(keepDays: 30);

// From specific folder
int deleted = BackupHelper.CleanupOldBackups(keepDays: 7, @"D:\Backups\Daily\");
```

### Info & History

```csharp
// List all backup files
var backups = BackupHelper.GetBackupHistory();
// Each: FileName, FilePath, SizeMB, CreatedAt

// Database size
var size = BackupHelper.GetDatabaseSize("PtuDocs");
// size.DataSizeMB, size.LogSizeMB, size.TotalSizeMB
```

---

## STEP 15: JwtHelper — Extract JWT Claims Easily

No setup needed. Use directly in any controller.

```csharp
using MetaPonder.SharpKit.Security;

// Get specific claim
string? instId = JwtHelper.GetClaim(HttpContext, "InstId");

// Get role ID (checks both "RoleId" and ClaimTypes.Role)
int roleId = JwtHelper.GetRoleId(HttpContext);

// Get client IP (handles X-Forwarded-For from reverse proxy)
string ip = JwtHelper.GetClientIp(HttpContext);

// Get all claims as dictionary (great for debugging/logging)
var claims = JwtHelper.GetAllClaims(HttpContext);

// Check if user has a specific role
if (JwtHelper.HasRole(HttpContext, "Admin"))
{
    // admin-only logic
}

// Check if token is about to expire (within 5 minutes)
if (JwtHelper.IsTokenExpiringSoon(HttpContext, withinMinutes: 5))
{
    // prompt user to refresh token
}
```

### Real-World Controller Example

```csharp
[HttpGet("dashboard")]
public IActionResult GetDashboard()
{
    int roleId = JwtHelper.GetRoleId(HttpContext);
    string? instId = JwtHelper.GetClaim(HttpContext, "InstId");
    string ip = JwtHelper.GetClientIp(HttpContext);

    return Ok(DbExec.Default.SafeTable("usp_GetDashboard",
        new { RoleId = roleId, InstId = instId }));
}
```

---

## STEP 16: DataTable Extensions — Convert Anything

Extension methods on DataTable, List, IDataReader. No setup needed.

```csharp
using MetaPonder.SharpKit.Extensions;
```

### DataTable → List\<dynamic\>

```csharp
var dt = DbExec.Default.Table("usp_GetStudents", new { InstId = 5 });
var list = dt.ToDynamic();   // List<dynamic> — works with JSON serialization
```

### DataTable → List\<T\>

```csharp
var students = dt.ToList<StudentModel>();   // auto-maps column names to properties
```

### List\<T\> → DataTable

```csharp
var dt = studentList.ToDataTable();   // for use with BulkInsertHelper, etc.
```

### IDataReader → DataSet

```csharp
var ds = reader.ToDataSet();   // multiple result sets
```

### DataTable → XML String

```csharp
string xml = dt.ToXmlString();              // default root: "ActionData"
string xml = dt.ToXmlString("Students");    // custom root
```

### JSON/Dynamic → DataTable

```csharp
var dt = DataTableExtensions.JsonToDataTable(dynamicData);
```

### GUID Helpers

```csharp
string id32  = DataTableExtensions.GuidSingle();   // 32 hex chars (no dashes)
string id64  = DataTableExtensions.GuidDouble();    // 64 hex chars (double GUID)
```

---

## STEP 17: StatusCodes — HTTP Status Constants

Clean status code constants for use in custom responses.

```csharp
using MetaPonder.SharpKit.Extensions;

// Instead of magic numbers:
return StatusCode(StatusCodes.Status404NotFound, "User not found");
return StatusCode(StatusCodes.Status429TooManyRequests, "Rate limit exceeded");
return StatusCode(StatusCodes.Status413PayloadTooLarge, "File too large");
```

| Constant | Value | Use Case |
|---|---|---|
| `Status400BadRequest` | 400 | Invalid/malformed request data |
| `Status404NotFound` | 404 | Resource not found |
| `Status411LengthRequired` | 411 | Missing Content-Length header |
| `Status413PayloadTooLarge` | 413 | File/payload exceeds size limit |
| `Status429TooManyRequests` | 429 | Rate limit exceeded |
| `Status500InternalServerError` | 500 | Unexpected server error |

---

## STEP 18: SecurityHeaders Middleware — Harden Your API

Adds HTTP security headers to every response. Protects against clickjacking, MIME sniffing, XSS, and information disclosure.

### Setup (one line in Program.cs)

```csharp
using MetaPonder.SharpKit.Security;

// Add after forwarded headers, before routing
app.UseSecurityHeaders();
```

### Headers Added Automatically

| Header | Value | Protection |
|---|---|---|
| `X-Content-Type-Options` | `nosniff` | Prevents MIME type sniffing |
| `X-Frame-Options` | `DENY` | Prevents clickjacking |
| `Referrer-Policy` | `strict-origin-when-cross-origin` | Controls referrer info |
| `Permissions-Policy` | `camera=(), microphone=(), geolocation=(), payment=()` | Disables browser APIs |
| `X-Permitted-Cross-Domain-Policies` | `none` | Blocks cross-domain policies |
| `X-DNS-Prefetch-Control` | `off` | Disables DNS prefetching |
| `Cache-Control` | `no-store, no-cache, must-revalidate` | No caching of API responses |
| `Strict-Transport-Security` | `max-age=31536000` | Enforces HTTPS (1 year) |

Also **removes**: `Server`, `X-Powered-By`, `X-AspNet-Version`, `X-AspNetMvc-Version` headers — so attackers can't see your tech stack.

---

## STEP 19: RequestLogger Middleware — Track Every API Call

Logs slow requests, 500 errors, and suspicious patterns automatically.

### Setup (one line in Program.cs)

```csharp
using MetaPonder.SharpKit.Security;

// Log warning if any request takes > 3 seconds
app.UseRequestLogger(slowThresholdMs: 3000);

// Optional: log ALL requests (high volume — use for debugging only)
app.UseRequestLogger(slowThresholdMs: 3000, logAllRequests: true);
```

### What It Logs Automatically

| Scenario | Severity | Example |
|---|---|---|
| Request > threshold | Warning | `SLOW REQUEST: GET /api/report took 5200ms` |
| 500+ status code | Critical | `SERVER ERROR: POST /api/save returned 500 from IP 192.168.1.5` |
| Suspicious path | Warning | `SUSPICIOUS REQUEST: GET /../etc/passwd from IP 10.0.0.1` |

### Suspicious Patterns Detected

Path traversal (`..`), double slashes, `<script` (XSS), SQL injection (`' or`), command injection (`cmd.exe`), Linux path scans (`/etc/passwd`), WordPress/PHP scanners, `.env` file scans, `web.config` probes.

---

## STEP 20: MiscFunc — Random, GUID, String Utilities

Static utility methods for common operations.

```csharp
using MetaPonder.SharpKit.Utility;
```

### Date Formats

```csharp
string ymd  = MiscFunc.ToYMD();     // "20261205"
string full = MiscFunc.ToYMDHMS();  // "20261205191500"
```

### Random Generators

```csharp
string random   = MiscFunc.Random(10);                                    // "aB3kZ9xQ1m" (digits+upper+lower)
string digits   = MiscFunc.RandomDigits(6);                               // "482917"
string alphaUp  = MiscFunc.RandomAlphaUpper(8);                           // "K3M7B2X9"
int    num      = MiscFunc.RandomNumber(100, 999);                        // 547
```

### GUID

```csharp
string id32 = MiscFunc.Guid();        // "a1b2c3d4e5f6a7b8c9d0e1f2a3b4c5d6"
string id64 = MiscFunc.GuidDouble();  // 64 hex chars (double GUID)
```

### String Manipulation

```csharp
string short   = MiscFunc.Truncate("Very long text here", 10);        // "Very long ..."
string clean   = MiscFunc.RemoveIllegalChars("file:name?#test");       // "filenametest"
string left    = MiscFunc.Left("Hello World", 5);                      // "Hello"
string right   = MiscFunc.Right("Hello World", 5);                     // "World"
string words   = MiscFunc.DigitsToWords("123");                        // "One Two Three"
```

---

## STEP 21: Validation (Check) — Complete Reference

Already covered in STEP 6 basics. Here's the full method reference.

### String Checks

```csharp
Check.IsEmpty(value);                  // null, empty, whitespace
Check.IsNotEmpty(value);               // has content
Check.IsLength(value, 3, 50);          // min 3, max 50 chars
Check.IsMinLength(value, 3);           // at least 3 chars
Check.IsMaxLength(value, 100);         // at most 100 chars
Check.IsAlpha(value);                  // letters only (a-zA-Z)
Check.IsNumeric(value);                // digits only (0-9)
Check.IsAlphaNumeric(value);           // letters + digits
Check.IsAlphaNumericUnderscore(value); // letters + digits + underscore
Check.IsUpper(value);                  // all uppercase
Check.IsLower(value);                  // all lowercase
Check.IsIdentical(a, b);              // trimmed equality
```

### Contact Validations

```csharp
Check.IsEmail("user@example.com");     // email format
Check.IsMobile("9876543210");          // Indian 10-digit (starts 6-9)
Check.IsAadhaar("123456789012");       // 12-digit Aadhaar
```

### Number Checks

```csharp
Check.IsPositiveNumber("42");          // positive decimal string
Check.IsNegativeAllowed("-5");         // allows negative integers
Check.IsPositiveInt(5);                // int > 0
Check.RequireAllNumeric("1", "2");     // all must be non-empty + numeric
Check.RequireAll("a", "b", "c");       // all must be non-empty
```

### IP Address

```csharp
Check.IsIPv4("192.168.1.1");          // IPv4 format
Check.IsIPv6("::1");                   // IPv6 format
Check.IsIP("192.168.1.1");            // either IPv4 or IPv6
```

### Date & File

```csharp
Check.IsDate("2026-12-05");           // parseable date
Check.IsSafeFileName("report.pdf");   // no path traversal

// Full file validation (extension + size + magic bytes)
var result = Check.IsValidFile("photo.jpg", fileBytes, maxSizeKB: 500, "jpg", "png");
if (!result.IsValid) return ApiResponse.BadRequest(result.Error);
```

### Supported Magic Bytes

jpg, jpeg, png, gif, pdf, zip, docx, xlsx, pptx, doc, bmp, rar, ico — unknown extensions skip the magic byte check.

---

## Recommended Middleware Order in Program.cs

```csharp
// 1. Security headers (first — applies to ALL responses)
app.UseSecurityHeaders();

// 2. Request logging (track all requests)
app.UseRequestLogger(slowThresholdMs: 3000);

// 3. Rate limiting (block abuse before processing)
app.UseRateLimiter(maxRequests: 100, windowSeconds: 60);

// 4. File access guard (before static files)
app.UseFileAccessGuard();

// 5. Static files
app.UseStaticFiles();

// 6. Auth
app.UseAuthentication();
app.UseAuthorization();

// 7. Controllers
app.MapControllers();
```

---

## Quick Reference Table

| Need | Code |
|---|---|
| Get DataTable | `DbExec.Default.Table("sp", new { param })` |
| Get DataSet | `DbExec.Default.DataSet("sp", new { param })` |
| Get List\<T\> | `DbExec.Default.List<T>("sp", new { param })` |
| Get single value | `DbExec.Default.Scalar<int>("sp", new { param })` |
| Get single row | `DbExec.Default.Single<T>("sp", new { param })` |
| Execute (no return) | `DbExec.Default.Exec("sp", new { param })` |
| Controller one-liner | `DbExec.Default.SafeTable("sp", new { param })` |
| Validate email | `Check.IsEmail(value)` |
| Validate mobile | `Check.IsMobile(value)` |
| Validate file upload | `Check.IsValidFile(name, bytes, maxKB, exts)` |
| Clean HTML input | `InputSanitizer.SanitizeHtml(input)` |
| Mask for logging | `InputSanitizer.MaskMobile(phone)` |
| Get user from JWT | `JwtHelper.GetUserId(HttpContext)` |
| Log audit action | `AuditLogger.Log("INSERT", "Table", "details")` |
| Log error | `ErrorLogger.Log(ex, controller: "Name")` |
| Block file downloads | `app.UseFileAccessGuard()` |
| FTP upload | `SecureFtp.Default.Upload(bytes, name, path, config)` |
| FTP download | `SecureFtp.Default.Download("/path/file.pdf")` |
| FTP delete | `SecureFtp.Default.Delete(path, who, reason)` |
| FTP file exists | `SecureFtp.Default.FileExists("/path/file.pdf")` |
| FTP list files | `SecureFtp.Default.ListFiles("/folder/")` |
| Bulk insert all | `BulkInsertHelper.Insert(dt, "table")` |
| Bulk insert columns | `BulkInsertHelper.Insert(dt, "table", "Col1", "Col2")` |
| Bulk insert mapped | `BulkInsertHelper.Insert(dt, "table", mapDict)` |
| Bulk insert TVP | `BulkInsertHelper.InsertWithSP(dt, "sp", "TVPType")` |
| TVP + other params | `BulkInsertHelper.InsertWithSP(dt, "sp", "TVPType", otherParams: new { InstId = 5 })` |
| Cache data | `CacheHelper.Get("key", () => db.Table("sp"), 10)` |
| Clear cache | `CacheHelper.RemoveByPrefix("prefix_")` |
| DB backup | `BackupHelper.Backup("DbName")` |
| DB backup + FTP | `BackupHelper.BackupToFtp("Db", ftp, "/path/")` |
| Cleanup backups | `BackupHelper.CleanupOldBackups(keepDays: 30)` |
| DB size info | `BackupHelper.GetDatabaseSize("DbName")` |
| Security headers | `app.UseSecurityHeaders()` |
| Request logging | `app.UseRequestLogger(slowThresholdMs: 3000)` |
| Get JWT claim | `JwtHelper.GetClaim(HttpContext, "InstId")` |
| Get role from JWT | `JwtHelper.GetRoleId(HttpContext)` |
| Get client IP | `JwtHelper.GetClientIp(HttpContext)` |
| Token expiring? | `JwtHelper.IsTokenExpiringSoon(HttpContext, 5)` |
| DT → List\<dynamic\> | `dt.ToDynamic()` |
| DT → List\<T\> | `dt.ToList<StudentModel>()` |
| List\<T\> → DT | `list.ToDataTable()` |
| DT → XML | `dt.ToXmlString()` |
| Random string | `MiscFunc.Random(10)` |
| Random digits | `MiscFunc.RandomDigits(6)` |
| New GUID | `MiscFunc.Guid()` |
| Truncate string | `MiscFunc.Truncate(text, 50)` |
| Date YYYYMMDD | `MiscFunc.ToYMD()` |
| Current IST time | `DateTimeHelper.IstNow()` |

---

## Namespace Reference

```csharp
using MetaPonder.SharpKit.Data;         // DbExec, Safe, BulkInsertHelper, BackupHelper
using MetaPonder.SharpKit.Validation;   // Check, FileCheckResult, [RollNo], [Mobile], etc.
using MetaPonder.SharpKit.Extensions;   // DataTableExtensions, StatusCodes, GuidSingle/Double
using MetaPonder.SharpKit.Utility;      // CacheHelper, MiscFunc (Random, Guid, Truncate, etc.)
using MetaPonder.SharpKit.Logging;      // ErrorLogger
using MetaPonder.SharpKit.Security;     // InputSanitizer, AuditLogger, JwtHelper, SecurityHeaders, RequestLogger, FileAccessGuard, RateLimiter
using MetaPonder.SharpKit.Ftp;          // SecureFtp, FtpConfig, FtpResult
```
