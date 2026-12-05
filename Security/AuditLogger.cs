using System.Data;
using Microsoft.Data.SqlClient;
using Dapper;

namespace MetaPonder.SharpKit.Security;

/// <summary>
/// Audit trail — tracks WHO did WHAT and WHEN.
/// For compliance, debugging, and "who deleted this record?" questions.
///
/// SETUP:
///   1. Run SQL_AuditLog_Table.sql on your database
///   2. AuditLogger.Init(connectionString);
///
/// USAGE:
///   AuditLogger.Log("INSERT", "Student", "RollNo=12345", userId: 5);
///   AuditLogger.Log("UPDATE", "FeeRecord", "Changed amount from 5000 to 6000", userId: 5);
///   AuditLogger.Log("DELETE", "Announcement", "Deleted ID=42", userId: 5);
///   AuditLogger.Log("LOGIN", "Auth", "Login from 192.168.1.1", userId: 5);
///   AuditLogger.Log("EXPORT", "Report", "Downloaded DMC for RollNo=12345", userId: 5);
/// </summary>
public static class AuditLogger
{
    private static string? _connectionString;
    private static bool _isInitialized;

    public static void Init(string connectionString)
    {
        _connectionString = connectionString;
        _isInitialized = true;
    }

    /// <summary>
    /// Log an audit event.
    /// </summary>
    /// <param name="action">INSERT, UPDATE, DELETE, LOGIN, LOGOUT, EXPORT, VIEW, etc.</param>
    /// <param name="entity">Table or module name: "Student", "FeeRecord", "Announcement"</param>
    /// <param name="details">What happened: "Changed status from Active to Inactive"</param>
    /// <param name="userId">Who did it</param>
    /// <param name="entityId">Record ID affected (optional)</param>
    /// <param name="ipAddress">From where (optional)</param>
    /// <param name="oldValue">Previous value (for updates)</param>
    /// <param name="newValue">New value (for updates)</param>
    public static void Log(
        string action,
        string entity,
        string? details = null,
        int? userId = null,
        string? entityId = null,
        string? ipAddress = null,
        string? oldValue = null,
        string? newValue = null)
    {
        if (!_isInitialized || string.IsNullOrEmpty(_connectionString))
            return;

        try
        {
            using var conn = new SqlConnection(_connectionString);
            conn.Execute("usp_InsertAuditLog", new
            {
                Action = action,
                Entity = entity,
                EntityId = entityId,
                Details = details,
                UserId = userId,
                IpAddress = ipAddress,
                OldValue = oldValue,
                NewValue = newValue
            }, commandType: CommandType.StoredProcedure);
        }
        catch
        {
            // Audit logging should never break the main flow
        }
    }

    /// <summary>Get audit history for a specific entity/record.</summary>
    public static DataTable GetHistory(string entity, string? entityId = null, int top = 50)
    {
        if (!_isInitialized || string.IsNullOrEmpty(_connectionString))
            return new DataTable();

        try
        {
            using var conn = new SqlConnection(_connectionString);
            return conn.ExecuteReader(
                "usp_GetAuditHistory",
                new { Entity = entity, EntityId = entityId, Top = top },
                commandType: CommandType.StoredProcedure)
                .ToDataTable();
        }
        catch
        {
            return new DataTable();
        }
    }

    /// <summary>Get all actions by a specific user.</summary>
    public static DataTable GetUserActivity(int userId, int top = 50)
    {
        if (!_isInitialized || string.IsNullOrEmpty(_connectionString))
            return new DataTable();

        try
        {
            using var conn = new SqlConnection(_connectionString);
            return conn.ExecuteReader(
                "usp_GetUserAudit",
                new { UserId = userId, Top = top },
                commandType: CommandType.StoredProcedure)
                .ToDataTable();
        }
        catch
        {
            return new DataTable();
        }
    }
}

// Extension to convert IDataReader to DataTable (internal helper)
internal static class DataReaderExtension
{
    internal static DataTable ToDataTable(this IDataReader reader)
    {
        var dt = new DataTable();
        dt.Load(reader);
        return dt;
    }
}
