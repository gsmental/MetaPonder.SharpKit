using System.Data;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using Microsoft.Data.SqlClient;
using Dapper;

namespace MetaPonder.SharpKit.Logging;

/// <summary>
/// Centralized error logger. Writes to SQL Server table, falls back to file if DB is unreachable.
///
/// SETUP (once in Program.cs):
///   ErrorLogger.Init(connectionString);                    // same conn string as DbExec
///   ErrorLogger.Init(connectionString, "D:/Logs/errors");  // optional: custom file fallback path
///
/// USAGE (auto-called by Safe.Run / DbExec.SafeTable — you rarely call this manually):
///   ErrorLogger.Log(ex);                                                // basic
///   ErrorLogger.Log(ex, userId: 5, controller: "Student", action: "Save"); // with context
///
/// SQL TABLE: Run the script in Logging/SQL_ErrorLog_Table.sql
/// </summary>
public static class ErrorLogger
{
    private static string? _connectionString;
    private static string _logFolderPath = @"C:\AppLogs\MetaPonderErrors";
    private static bool _isInitialized;

    // ═══════════════════════════════════════════════════════════
    //  INITIALIZATION
    // ═══════════════════════════════════════════════════════════

    /// <summary>
    /// Initialize error logger. Call once in Program.cs.
    /// </summary>
    /// <param name="connectionString">SQL Server connection string for error logging</param>
    /// <param name="fileFallbackPath">Folder path for file fallback when DB is unreachable (optional)</param>
    public static void Init(string connectionString, string? fileFallbackPath = null)
    {
        _connectionString = connectionString;
        if (!string.IsNullOrEmpty(fileFallbackPath))
            _logFolderPath = fileFallbackPath;
        _isInitialized = true;
    }

    // ═══════════════════════════════════════════════════════════
    //  LOG METHODS
    // ═══════════════════════════════════════════════════════════

    /// <summary>
    /// Log an exception with optional context.
    /// </summary>
    public static void Log(
        Exception ex,
        int? userId = null,
        string? controller = null,
        string? action = null,
        string? spName = null,
        string? inputParams = null,
        string? ipAddress = null,
        string? requestUrl = null,
        [CallerMemberName] string? callerMethod = null,
        [CallerFilePath] string? callerFile = null,
        [CallerLineNumber] int callerLine = 0)
    {
        var entry = new ErrorLogEntry
        {
            ErrorMessage = ex.Message,
            StackTrace = ex.StackTrace,
            InnerException = ex.InnerException?.Message,
            ExceptionType = ex.GetType().FullName ?? ex.GetType().Name,
            Controller = controller,
            Action = action,
            StoredProcedure = spName,
            InputParameters = inputParams,
            UserId = userId,
            IpAddress = ipAddress,
            RequestUrl = requestUrl,
            CallerMethod = callerMethod,
            CallerFile = Path.GetFileName(callerFile),
            CallerLine = callerLine,
            MachineName = Environment.MachineName,
            LoggedAt = DateTime.UtcNow.AddHours(5).AddMinutes(30) // IST
        };

        // Try DB first, fall back to file
        if (!TryLogToDatabase(entry))
        {
            LogToFile(entry);
        }
    }

    /// <summary>
    /// Log a custom error message (not from an exception).
    /// </summary>
    public static void LogMessage(
        string message,
        string severity = "Warning",
        int? userId = null,
        string? controller = null,
        string? action = null,
        [CallerMemberName] string? callerMethod = null,
        [CallerFilePath] string? callerFile = null,
        [CallerLineNumber] int callerLine = 0)
    {
        var entry = new ErrorLogEntry
        {
            ErrorMessage = message,
            ExceptionType = severity, // "Warning", "Info", "Critical"
            Controller = controller,
            Action = action,
            UserId = userId,
            CallerMethod = callerMethod,
            CallerFile = Path.GetFileName(callerFile),
            CallerLine = callerLine,
            MachineName = Environment.MachineName,
            LoggedAt = DateTime.UtcNow.AddHours(5).AddMinutes(30)
        };

        if (!TryLogToDatabase(entry))
        {
            LogToFile(entry);
        }
    }

    // ═══════════════════════════════════════════════════════════
    //  DATABASE LOGGING
    // ═══════════════════════════════════════════════════════════

    private static bool TryLogToDatabase(ErrorLogEntry entry)
    {
        if (!_isInitialized || string.IsNullOrEmpty(_connectionString))
            return false;

        try
        {
            using var conn = new SqlConnection(_connectionString);
            conn.Execute("usp_InsertErrorLog", new
            {
                entry.ErrorMessage,
                entry.StackTrace,
                entry.InnerException,
                entry.ExceptionType,
                entry.Controller,
                entry.Action,
                entry.StoredProcedure,
                entry.InputParameters,
                entry.UserId,
                entry.IpAddress,
                entry.RequestUrl,
                entry.CallerMethod,
                entry.CallerFile,
                entry.CallerLine,
                entry.MachineName
            }, commandType: CommandType.StoredProcedure);
            return true;
        }
        catch
        {
            // DB itself failed — fall back to file
            return false;
        }
    }

    // ═══════════════════════════════════════════════════════════
    //  FILE FALLBACK (when DB is down)
    // ═══════════════════════════════════════════════════════════

    private static readonly object _fileLock = new();

    private static void LogToFile(ErrorLogEntry entry)
    {
        try
        {
            if (!Directory.Exists(_logFolderPath))
                Directory.CreateDirectory(_logFolderPath);

            // One file per day: errors_2026-12-05.log
            var fileName = $"errors_{entry.LoggedAt:yyyy-MM-dd}.log";
            var filePath = Path.Combine(_logFolderPath, fileName);

            var sb = new StringBuilder();
            sb.AppendLine("═══════════════════════════════════════════════════");
            sb.AppendLine($"[{entry.LoggedAt:yyyy-MM-dd HH:mm:ss}] {entry.ExceptionType}");
            sb.AppendLine($"Message: {entry.ErrorMessage}");
            if (!string.IsNullOrEmpty(entry.InnerException))
                sb.AppendLine($"Inner: {entry.InnerException}");
            if (!string.IsNullOrEmpty(entry.Controller))
                sb.AppendLine($"Controller: {entry.Controller}/{entry.Action}");
            if (!string.IsNullOrEmpty(entry.StoredProcedure))
                sb.AppendLine($"SP: {entry.StoredProcedure}");
            if (!string.IsNullOrEmpty(entry.InputParameters))
                sb.AppendLine($"Params: {entry.InputParameters}");
            if (entry.UserId.HasValue)
                sb.AppendLine($"UserId: {entry.UserId}");
            sb.AppendLine($"Caller: {entry.CallerFile}:{entry.CallerLine} → {entry.CallerMethod}");
            if (!string.IsNullOrEmpty(entry.StackTrace))
                sb.AppendLine($"Stack: {entry.StackTrace}");
            sb.AppendLine();

            lock (_fileLock)
            {
                File.AppendAllText(filePath, sb.ToString());
            }
        }
        catch
        {
            // Last resort — write to Debug output
            Debug.WriteLine($"[ErrorLogger FAILED] {entry.ErrorMessage}");
        }
    }

    // ═══════════════════════════════════════════════════════════
    //  QUERY ERRORS (read back from DB)
    // ═══════════════════════════════════════════════════════════

    /// <summary>Get recent errors from DB. Useful for admin dashboard.</summary>
    public static DataTable GetRecentErrors(int top = 50)
    {
        if (!_isInitialized || string.IsNullOrEmpty(_connectionString))
            return new DataTable();

        try
        {
            using var conn = new SqlConnection(_connectionString);
            conn.Open();
            using var cmd = new SqlCommand(
                $"SELECT TOP {top} * FROM tbl_ErrorLog ORDER BY LogId DESC", conn);
            var dt = new DataTable();
            dt.Load(cmd.ExecuteReader());
            return dt;
        }
        catch
        {
            return new DataTable();
        }
    }

    /// <summary>Get error count for today.</summary>
    public static int TodayErrorCount()
    {
        if (!_isInitialized || string.IsNullOrEmpty(_connectionString))
            return -1;

        try
        {
            using var conn = new SqlConnection(_connectionString);
            return conn.ExecuteScalar<int>(
                "SELECT COUNT(*) FROM tbl_ErrorLog WHERE CAST(LoggedAt AS DATE) = CAST(GETDATE() AS DATE)");
        }
        catch
        {
            return -1;
        }
    }
}

// ═══════════════════════════════════════════════════════════
//  ERROR LOG MODEL
// ═══════════════════════════════════════════════════════════
internal class ErrorLogEntry
{
    public string ErrorMessage { get; set; } = "";
    public string? StackTrace { get; set; }
    public string? InnerException { get; set; }
    public string? ExceptionType { get; set; }
    public string? Controller { get; set; }
    public string? Action { get; set; }
    public string? StoredProcedure { get; set; }
    public string? InputParameters { get; set; }
    public int? UserId { get; set; }
    public string? IpAddress { get; set; }
    public string? RequestUrl { get; set; }
    public string? CallerMethod { get; set; }
    public string? CallerFile { get; set; }
    public int CallerLine { get; set; }
    public string? MachineName { get; set; }
    public DateTime LoggedAt { get; set; }
}
