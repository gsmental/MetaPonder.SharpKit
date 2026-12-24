using Microsoft.Data.SqlClient;
using MetaPonder.SharpKit.Ftp;
using MetaPonder.SharpKit.Logging;
using MetaPonder.SharpKit.Security;

namespace MetaPonder.SharpKit.Data;

/// <summary>
/// SQL Server database backup helper — backup, restore, cleanup, FTP upload.
///
/// SETUP (Program.cs):
///   BackupHelper.Init(connectionString, @"D:\Backups\");
///
/// USAGE:
///   BackupHelper.Backup("PtuDocs");                                        // full backup
///   BackupHelper.BackupWithCompression("PtuDocs");                         // 50-70% smaller
///   BackupHelper.BackupToFtp("PtuDocs", SecureFtp.Default, "/Backups/");   // backup + FTP
///   BackupHelper.CleanupOldBackups(keepDays: 30);                          // delete old .bak files
///   BackupHelper.QuickBackup("PtuDocs");                                   // before risky operations
/// </summary>
public static class BackupHelper
{
    private static string? _connectionString;
    private static string _defaultBackupPath = @"C:\DBBackups\";

    /// <summary>
    /// Initialize with connection string and default backup path.
    /// </summary>
    /// <param name="connectionString">SQL Server connection string</param>
    /// <param name="defaultBackupPath">Default folder to save backups (default: C:\DBBackups\)</param>
    public static void Init(string connectionString, string defaultBackupPath = @"C:\DBBackups\")
    {
        _connectionString = connectionString;
        _defaultBackupPath = defaultBackupPath.TrimEnd('\\', '/') + "\\";

        // Ensure directory exists
        if (!Directory.Exists(_defaultBackupPath))
            Directory.CreateDirectory(_defaultBackupPath);
    }

    private static string GetConnectionString()
    {
        if (!string.IsNullOrEmpty(_connectionString))
            return _connectionString;
        if (DbExec.Default != null)
            return DbExec.Default.ConnectionString;
        throw new InvalidOperationException("BackupHelper not initialized. Call BackupHelper.Init() or set DbExec.Default first.");
    }

    // ═══════════════════════════════════════════════════════════
    //  BACKUP
    // ═══════════════════════════════════════════════════════════

    /// <summary>
    /// Full database backup.
    /// </summary>
    /// <param name="databaseName">Database name (e.g., "PtuDocs")</param>
    /// <param name="savePath">Folder to save .bak file (null = default path)</param>
    /// <returns>BackupResult with file path and details</returns>
    public static BackupResult Backup(string databaseName, string? savePath = null)
    {
        return BackupInternal(databaseName, savePath, compression: false);
    }

    /// <summary>
    /// Full database backup with SQL Server native compression (50-70% smaller).
    /// </summary>
    public static BackupResult BackupWithCompression(string databaseName, string? savePath = null)
    {
        return BackupInternal(databaseName, savePath, compression: true);
    }

    /// <summary>
    /// Quick backup to default path (before risky operations).
    /// </summary>
    public static BackupResult QuickBackup(string databaseName)
    {
        var quickPath = Path.Combine(_defaultBackupPath, "Quick\\");
        if (!Directory.Exists(quickPath))
            Directory.CreateDirectory(quickPath);
        return BackupInternal(databaseName, quickPath, compression: true);
    }

    /// <summary>
    /// Backup database and upload to FTP server.
    /// </summary>
    /// <param name="databaseName">Database name</param>
    /// <param name="ftp">FTP instance (e.g., SecureFtp.Default or Ftps.Backup)</param>
    /// <param name="remotePath">Remote FTP path (e.g., "/DBBackups/")</param>
    /// <param name="localSavePath">Local folder for temp .bak (null = default path)</param>
    /// <param name="deleteLocalAfterUpload">Delete local .bak after FTP upload (default true)</param>
    public static BackupResult BackupToFtp(string databaseName, SecureFtp ftp,
        string remotePath, string? localSavePath = null, bool deleteLocalAfterUpload = true)
    {
        try
        {
            // Step 1: Backup locally
            var backupResult = BackupWithCompression(databaseName, localSavePath);
            if (!backupResult.Success)
                return backupResult;

            // Step 2: Upload to FTP
            var fileBytes = File.ReadAllBytes(backupResult.FilePath!);
            var config = new FtpConfig("DatabaseBackup", maxSizeKB: 0); // no size limit for backups
            config.ValidateMagicBytes = false; // .bak files don't have standard magic bytes

            var ftpResult = ftp.Upload(fileBytes, backupResult.FileName!, remotePath, config);

            if (!ftpResult.Success)
            {
                backupResult.Message += $" WARNING: FTP upload failed: {ftpResult.Message}";
                return backupResult;
            }

            // Step 3: Delete local file after successful FTP upload
            if (deleteLocalAfterUpload && File.Exists(backupResult.FilePath))
            {
                try { File.Delete(backupResult.FilePath); } catch { /* ignore */ }
            }

            backupResult.FtpPath = ftpResult.RemotePath;
            backupResult.Message = $"Backup completed and uploaded to FTP: {ftpResult.RemotePath}";

            AuditLogger.Log("DB_BACKUP_FTP", databaseName,
                $"Backup uploaded to FTP: {ftpResult.RemotePath} ({backupResult.FileSizeMB:F1}MB)");

            return backupResult;
        }
        catch (Exception ex)
        {
            ErrorLogger.Log(ex, controller: "BackupHelper", action: "BackupToFtp");
            return BackupResult.Fail($"Backup to FTP failed: {ex.Message}");
        }
    }

    // ═══════════════════════════════════════════════════════════
    //  RESTORE
    // ═══════════════════════════════════════════════════════════

    /// <summary>
    /// Restore database from .bak file.
    /// WARNING: This will overwrite the existing database!
    /// </summary>
    /// <param name="databaseName">Database name to restore</param>
    /// <param name="bakFilePath">Full path to .bak file</param>
    public static BackupResult Restore(string databaseName, string bakFilePath)
    {
        try
        {
            if (!File.Exists(bakFilePath))
                return BackupResult.Fail($"Backup file not found: {bakFilePath}");

            var connStr = GetConnectionString();

            // Use master database for restore
            var builder = new SqlConnectionStringBuilder(connStr)
            {
                InitialCatalog = "master"
            };

            using var conn = new SqlConnection(builder.ConnectionString);
            conn.Open();

            // Set database to single-user mode
            ExecuteSql(conn, $@"
                IF EXISTS (SELECT 1 FROM sys.databases WHERE name = @db)
                BEGIN
                    ALTER DATABASE {QuoteName(databaseName)} SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
                END", timeoutSeconds: 120, new SqlParameter("@db", databaseName));

            // Restore
            ExecuteSql(conn, @"
                RESTORE DATABASE @db
                FROM DISK = @path
                WITH REPLACE;", timeoutSeconds: 600,
                new SqlParameter("@db", databaseName), new SqlParameter("@path", bakFilePath));

            // Set back to multi-user
            ExecuteSql(conn, $"ALTER DATABASE {QuoteName(databaseName)} SET MULTI_USER;");

            AuditLogger.Log("DB_RESTORE", databaseName,
                $"Restored from: {bakFilePath}");

            return new BackupResult
            {
                Success = true,
                Message = $"Database '{databaseName}' restored successfully from {Path.GetFileName(bakFilePath)}.",
                FilePath = bakFilePath,
                FileName = Path.GetFileName(bakFilePath)
            };
        }
        catch (Exception ex)
        {
            ErrorLogger.Log(ex, controller: "BackupHelper", action: "Restore");
            return BackupResult.Fail($"Restore failed: {ex.Message}");
        }
    }

    // ═══════════════════════════════════════════════════════════
    //  CLEANUP
    // ═══════════════════════════════════════════════════════════

    /// <summary>
    /// Delete backup files older than specified days.
    /// </summary>
    /// <param name="keepDays">Keep backups from last N days (default 30)</param>
    /// <param name="backupPath">Folder to clean (null = default path)</param>
    /// <returns>Number of files deleted</returns>
    public static int CleanupOldBackups(int keepDays = 30, string? backupPath = null)
    {
        try
        {
            var path = backupPath ?? _defaultBackupPath;
            if (!Directory.Exists(path))
                return 0;

            var cutoff = DateTime.Now.AddDays(-keepDays);
            var files = Directory.GetFiles(path, "*.bak", SearchOption.AllDirectories)
                .Where(f => File.GetCreationTime(f) < cutoff)
                .ToList();

            int deleted = 0;
            foreach (var file in files)
            {
                try
                {
                    File.Delete(file);
                    deleted++;
                }
                catch { /* skip locked files */ }
            }

            if (deleted > 0)
            {
                AuditLogger.Log("DB_BACKUP_CLEANUP", "Backups",
                    $"Deleted {deleted} backup files older than {keepDays} days from {path}");
            }

            return deleted;
        }
        catch (Exception ex)
        {
            ErrorLogger.Log(ex, controller: "BackupHelper", action: "CleanupOldBackups");
            return 0;
        }
    }

    // ═══════════════════════════════════════════════════════════
    //  INFO
    // ═══════════════════════════════════════════════════════════

    /// <summary>
    /// Get backup history — list of .bak files in backup folder.
    /// </summary>
    public static List<BackupFileInfo> GetBackupHistory(string? backupPath = null)
    {
        var path = backupPath ?? _defaultBackupPath;
        if (!Directory.Exists(path))
            return new List<BackupFileInfo>();

        return Directory.GetFiles(path, "*.bak", SearchOption.AllDirectories)
            .Select(f => new FileInfo(f))
            .OrderByDescending(f => f.CreationTime)
            .Select(f => new BackupFileInfo
            {
                FileName = f.Name,
                FilePath = f.FullName,
                SizeMB = Math.Round(f.Length / 1024.0 / 1024.0, 1),
                CreatedAt = f.CreationTime
            })
            .ToList();
    }

    /// <summary>
    /// Get database size info.
    /// </summary>
    public static DatabaseSizeInfo GetDatabaseSize(string databaseName)
    {
        try
        {
            using var conn = new SqlConnection(GetConnectionString());
            conn.Open();

            using var cmd = new SqlCommand($@"
                USE {QuoteName(databaseName)};
                SELECT
                    DB_NAME() AS DatabaseName,
                    SUM(CASE WHEN type = 0 THEN size END) * 8.0 / 1024 AS DataSizeMB,
                    SUM(CASE WHEN type = 1 THEN size END) * 8.0 / 1024 AS LogSizeMB,
                    SUM(size) * 8.0 / 1024 AS TotalSizeMB
                FROM sys.database_files;", conn);

            using var reader = cmd.ExecuteReader();
            if (reader.Read())
            {
                return new DatabaseSizeInfo
                {
                    DatabaseName = reader["DatabaseName"]?.ToString() ?? databaseName,
                    DataSizeMB = Math.Round(Convert.ToDouble(reader["DataSizeMB"]), 1),
                    LogSizeMB = Math.Round(Convert.ToDouble(reader["LogSizeMB"]), 1),
                    TotalSizeMB = Math.Round(Convert.ToDouble(reader["TotalSizeMB"]), 1)
                };
            }
            return new DatabaseSizeInfo { DatabaseName = databaseName };
        }
        catch
        {
            return new DatabaseSizeInfo { DatabaseName = databaseName };
        }
    }

    // ═══════════════════════════════════════════════════════════
    //  INTERNAL
    // ═══════════════════════════════════════════════════════════

    private static BackupResult BackupInternal(string databaseName, string? savePath, bool compression)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(databaseName))
                return BackupResult.Fail("Database name is required.");

            var backupDir = string.IsNullOrWhiteSpace(savePath)
                ? _defaultBackupPath
                : savePath.TrimEnd('\\', '/') + "\\";
            if (!Directory.Exists(backupDir))
                Directory.CreateDirectory(backupDir);

            var timestamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
            var safeName = string.Join("_", databaseName.Split(Path.GetInvalidFileNameChars()));
            var fileName = $"{safeName}_{timestamp}_FULL.bak";
            var filePath = Path.Combine(backupDir, fileName);

            var connStr = GetConnectionString();
            using var conn = new SqlConnection(connStr);
            conn.Open();

            var compressionClause = compression ? " WITH COMPRESSION" : "";
            var sql = $"BACKUP DATABASE @db TO DISK = @path{compressionClause};";

            ExecuteSql(conn, sql, timeoutSeconds: 600,
                new SqlParameter("@db", databaseName), new SqlParameter("@path", filePath));

            var fileInfo = new FileInfo(filePath);
            var sizeMB = Math.Round(fileInfo.Length / 1024.0 / 1024.0, 1);

            AuditLogger.Log("DB_BACKUP", databaseName,
                $"Backup created: {fileName} ({sizeMB}MB){(compression ? " [compressed]" : "")}");

            return new BackupResult
            {
                Success = true,
                Message = $"Backup completed: {fileName} ({sizeMB}MB)",
                FilePath = filePath,
                FileName = fileName,
                FileSizeMB = sizeMB,
                DatabaseName = databaseName,
                BackupType = "FULL",
                IsCompressed = compression,
                CreatedAt = DateTime.Now
            };
        }
        catch (Exception ex)
        {
            ErrorLogger.Log(ex, controller: "BackupHelper", action: "Backup");
            return BackupResult.Fail($"Backup failed: {ex.Message}");
        }
    }

    /// <summary>Quote an identifier for the statements that can't take a parameter.</summary>
    private static string QuoteName(string name) => "[" + name.Replace("]", "]]") + "]";

    private static void ExecuteSql(SqlConnection conn, string sql, int timeoutSeconds = 120,
        params SqlParameter[] parameters)
    {
        using var cmd = new SqlCommand(sql, conn);
        cmd.CommandTimeout = timeoutSeconds;
        cmd.Parameters.AddRange(parameters);
        cmd.ExecuteNonQuery();
    }
}

// ═══════════════════════════════════════════════════════════
//  RESULT CLASSES
// ═══════════════════════════════════════════════════════════

public class BackupResult
{
    public bool Success { get; set; }
    public string Message { get; set; } = "";
    public string? FilePath { get; set; }
    public string? FileName { get; set; }
    public double FileSizeMB { get; set; }
    public string? DatabaseName { get; set; }
    public string? BackupType { get; set; }
    public bool IsCompressed { get; set; }
    public string? FtpPath { get; set; }
    public DateTime CreatedAt { get; set; }

    public static BackupResult Fail(string message)
        => new() { Success = false, Message = message };
}

public class BackupFileInfo
{
    public string FileName { get; set; } = "";
    public string FilePath { get; set; } = "";
    public double SizeMB { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class DatabaseSizeInfo
{
    public string DatabaseName { get; set; } = "";
    public double DataSizeMB { get; set; }
    public double LogSizeMB { get; set; }
    public double TotalSizeMB { get; set; }
}
