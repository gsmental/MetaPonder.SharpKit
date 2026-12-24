using System.Net;
using MetaPonder.SharpKit.Logging;
using MetaPonder.SharpKit.Security;
using MetaPonder.SharpKit.Validation;

namespace MetaPonder.SharpKit.Ftp;

/// <summary>
/// Secure FTP client with file validation, audit logging, and multi-server support.
///
/// SETUP (Program.cs):
///   // Single FTP server (default port 21)
///   SecureFtp.Default = new SecureFtp("ftp://192.168.1.100", "user", "pass");
///
///   // With custom port
///   SecureFtp.Default = new SecureFtp("ftp://192.168.1.100", "user", "pass", port: 2121);
///
///   // With SSL (explicit FTPS, normally port 21; implicit FTPS on port 990 is not supported)
///   SecureFtp.Default = new SecureFtp("ftp://192.168.1.100", "user", "pass", useSsl: true);
///
///   // Multiple FTP servers with different ports
///   public static class Ftps
///   {
///       public static SecureFtp Docs { get; set; } = null!;
///       public static SecureFtp Photos { get; set; } = null!;
///       public static SecureFtp Backup { get; set; } = null!;
///   }
///   Ftps.Docs   = new SecureFtp("ftp://192.168.1.100", "docsUser", "pass1");
///   Ftps.Photos = new SecureFtp("ftp://192.168.1.101", "photoUser", "pass2", port: 2121);
///   Ftps.Backup = new SecureFtp("ftp://10.0.0.50", "backupUser", "pass3", useSsl: true);
///
/// UPLOAD:
///   var config = new FtpConfig("StudentPhotos", maxSizeKB: 500, "jpg", "png");
///   var result = SecureFtp.Default.Upload(fileBytes, "photo.jpg", "/StudentPhotos/2026/", config);
///   // or use pre-built:
///   var result = SecureFtp.Default.Upload(fileBytes, "photo.jpg", "/Photos/", FtpConfig.Photos());
///
/// DOWNLOAD:
///   var (bytes, result) = SecureFtp.Default.Download("/Documents/report.pdf");
///
/// DELETE (requires reason for audit):
///   var result = SecureFtp.Default.Delete("/OldFiles/report.pdf", deletedBy: "Admin", reason: "Expired document");
/// </summary>
public class SecureFtp
{
    private readonly string _host;
    private readonly int _port;
    private readonly string _username;
    private readonly string _password;
    private readonly bool _useSsl;
    private readonly bool _usePassive;

    // ─── Static default instance (like DbExec.Default) ───
    public static SecureFtp Default { get; set; } = null!;

    /// <summary>
    /// Create a secure FTP client.
    /// </summary>
    /// <param name="host">FTP server address (e.g., "ftp://192.168.1.100" or "192.168.1.100")</param>
    /// <param name="username">FTP username</param>
    /// <param name="password">FTP password</param>
    /// <param name="port">FTP port (default 21). Implicit FTPS (990) and SFTP (22) are not supported</param>
    /// <param name="useSsl">Use explicit FTPS (SSL/TLS) — recommended for production</param>
    /// <param name="usePassive">Use passive mode — recommended for firewalls</param>
    public SecureFtp(string host, string username, string password, int port = 21, bool useSsl = false, bool usePassive = true)
    {
        // Strip any existing port from host
        var cleanHost = host.TrimEnd('/');
        if (!cleanHost.StartsWith("ftp://", StringComparison.OrdinalIgnoreCase))
            cleanHost = "ftp://" + cleanHost;

        // Remove port if already in host string (e.g., "ftp://192.168.1.100:2121")
        var uri = new Uri(cleanHost);
        _host = $"ftp://{uri.Host}";
        _port = uri.Port != 21 && port == 21 ? uri.Port : port;  // prefer explicit port, fallback to host port
        _username = username;
        _password = password;
        _useSsl = useSsl;
        _usePassive = usePassive;
    }

    // ═══════════════════════════════════════════════════════════
    //  UPLOAD
    // ═══════════════════════════════════════════════════════════

    /// <summary>
    /// Upload file with full security validation.
    /// </summary>
    /// <param name="fileBytes">File content as byte array</param>
    /// <param name="fileName">Original file name (e.g., "photo.jpg")</param>
    /// <param name="remotePath">Remote directory path (e.g., "/StudentPhotos/2026/")</param>
    /// <param name="config">FTP config with allowed extensions and size limits</param>
    /// <param name="customFileName">Optional: rename file on server (null = keep original name)</param>
    /// <param name="userId">User performing the upload (for audit)</param>
    /// <returns>FtpResult with success/failure info</returns>
    public FtpResult Upload(byte[] fileBytes, string fileName, string remotePath,
        FtpConfig config, string? customFileName = null, int? userId = null)
    {
        try
        {
            // ── Security Check 1: Sanitize file name ──
            fileName = InputSanitizer.StripPath(fileName);
            if (string.IsNullOrEmpty(fileName))
                return FtpResult.Fail("Invalid file name.");

            // ── Security Check 2: Extension validation ──
            if (!config.IsExtensionAllowed(fileName))
            {
                var ext = Path.GetExtension(fileName).TrimStart('.');
                return FtpResult.Fail($"File type '.{ext}' is not allowed. Allowed: {config.AllowedExtensionsText()}");
            }

            // ── Security Check 3: File size ──
            if (!config.IsSizeAllowed(fileBytes.Length))
                return FtpResult.Fail($"File size ({fileBytes.Length / 1024}KB) exceeds limit ({config.MaxSizeKB}KB).");

            // ── Security Check 4: Magic bytes validation ──
            if (config.ValidateMagicBytes)
            {
                var ext = Path.GetExtension(fileName).TrimStart('.').ToLower();
                var allowedExts = config.AllowedExtensions.Count > 0
                    ? config.AllowedExtensions.ToArray()
                    : new[] { ext };
                // Size was already checked above, where MaxSizeKB = 0 means no limit
                var fileCheck = Check.IsValidFile(fileName, fileBytes, int.MaxValue, allowedExts);
                if (!fileCheck.IsValid)
                    return FtpResult.Fail($"File content validation failed: {fileCheck.Error}");
            }

            // ── Security Check 5: Empty file ──
            if (fileBytes.Length == 0)
                return FtpResult.Fail("Cannot upload empty file.");

            // ── Prepare remote path ──
            remotePath = SanitizeRemotePath(remotePath);
            var uploadFileName = customFileName ?? fileName;
            uploadFileName = InputSanitizer.StripPath(uploadFileName);

            // Keep original extension if custom name doesn't have one
            if (!string.IsNullOrEmpty(customFileName) && !Path.HasExtension(customFileName))
                uploadFileName += Path.GetExtension(fileName);

            var fullRemotePath = BuildUri(remotePath + uploadFileName);

            // ── Ensure remote directory exists ──
            EnsureRemoteDirectory(remotePath);

            // ── Upload ──
            var request = CreateRequest(fullRemotePath, WebRequestMethods.Ftp.UploadFile);
            request.ContentLength = fileBytes.Length;

            using (var stream = request.GetRequestStream())
            {
                stream.Write(fileBytes, 0, fileBytes.Length);
            }

            using var response = (FtpWebResponse)request.GetResponse();

            // ── Audit log ──
            AuditLogger.Log("FTP_UPLOAD", config.Name,
                $"Uploaded {uploadFileName} ({fileBytes.Length / 1024}KB) to {remotePath}",
                userId: userId);

            return FtpResult.Ok(
                $"File uploaded successfully.",
                remotePath: remotePath + uploadFileName,
                fileName: uploadFileName,
                fileSize: fileBytes.Length);
        }
        catch (Exception ex)
        {
            ErrorLogger.Log(ex, userId: userId, controller: "SecureFtp", action: "Upload");
            return FtpResult.Fail($"Upload failed: {ex.Message}");
        }
    }

    /// <summary>
    /// Upload file from Stream (for IFormFile).
    /// </summary>
    public FtpResult Upload(Stream fileStream, string fileName, string remotePath,
        FtpConfig config, string? customFileName = null, int? userId = null)
    {
        using var ms = new MemoryStream();
        fileStream.CopyTo(ms);
        return Upload(ms.ToArray(), fileName, remotePath, config, customFileName, userId);
    }

    /// <summary>
    /// Upload file from local disk path.
    /// </summary>
    public FtpResult UploadFromPath(string localFilePath, string remotePath,
        FtpConfig config, string? customFileName = null, int? userId = null)
    {
        if (!File.Exists(localFilePath))
            return FtpResult.Fail($"Local file not found: {localFilePath}");

        var fileBytes = File.ReadAllBytes(localFilePath);
        var fileName = Path.GetFileName(localFilePath);
        return Upload(fileBytes, fileName, remotePath, config, customFileName, userId);
    }

    // ═══════════════════════════════════════════════════════════
    //  DOWNLOAD
    // ═══════════════════════════════════════════════════════════

    /// <summary>
    /// Download file from FTP server.
    /// </summary>
    /// <param name="remotePath">Full remote file path (e.g., "/Documents/report.pdf")</param>
    /// <param name="userId">User performing download (for audit)</param>
    /// <returns>Tuple of (file bytes, result). Check result.Success first.</returns>
    public (byte[]? Data, FtpResult Result) Download(string remotePath, int? userId = null)
    {
        try
        {
            remotePath = SanitizeRemotePath(remotePath);
            var fullPath = BuildUri(remotePath);

            var request = CreateRequest(fullPath, WebRequestMethods.Ftp.DownloadFile);

            using var response = (FtpWebResponse)request.GetResponse();
            using var stream = response.GetResponseStream();
            using var ms = new MemoryStream();
            stream.CopyTo(ms);
            var data = ms.ToArray();

            var fileName = Path.GetFileName(remotePath);

            AuditLogger.Log("FTP_DOWNLOAD", "File",
                $"Downloaded {fileName} ({data.Length / 1024}KB) from {remotePath}",
                userId: userId);

            return (data, FtpResult.Ok("File downloaded successfully.",
                remotePath: remotePath, fileName: fileName, fileSize: data.Length));
        }
        catch (Exception ex)
        {
            ErrorLogger.Log(ex, userId: userId, controller: "SecureFtp", action: "Download");
            return (null, FtpResult.Fail($"Download failed: {ex.Message}"));
        }
    }

    /// <summary>
    /// Download file and save to local disk.
    /// </summary>
    public FtpResult DownloadToPath(string remotePath, string localSavePath, int? userId = null)
    {
        var (data, result) = Download(remotePath, userId);
        if (!result.Success || data == null)
            return result;

        try
        {
            var dir = Path.GetDirectoryName(localSavePath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                Directory.CreateDirectory(dir);

            File.WriteAllBytes(localSavePath, data);
            result.LocalPath = localSavePath;
            return result;
        }
        catch (Exception ex)
        {
            ErrorLogger.Log(ex, userId: userId, controller: "SecureFtp", action: "DownloadToPath");
            return FtpResult.Fail($"File downloaded but save failed: {ex.Message}");
        }
    }

    // ═══════════════════════════════════════════════════════════
    //  DELETE (Secure — requires reason)
    // ═══════════════════════════════════════════════════════════

    /// <summary>
    /// Delete file from FTP server. Requires deletedBy and reason for audit trail.
    /// </summary>
    /// <param name="remotePath">Full remote file path to delete</param>
    /// <param name="deletedBy">Who is deleting (username or ID)</param>
    /// <param name="reason">Why it's being deleted (audit trail)</param>
    /// <param name="userId">User ID for audit</param>
    public FtpResult Delete(string remotePath, string deletedBy, string reason, int? userId = null)
    {
        // ── Security: Require reason ──
        if (string.IsNullOrWhiteSpace(deletedBy))
            return FtpResult.Fail("deletedBy is required for secure delete.");

        if (string.IsNullOrWhiteSpace(reason))
            return FtpResult.Fail("Reason is required for secure delete. This is logged for audit.");

        try
        {
            remotePath = SanitizeRemotePath(remotePath);

            // ── Security: Prevent bulk/root deletion ──
            if (remotePath == "/" || remotePath.Count(c => c == '/') <= 1)
                return FtpResult.Fail("Cannot delete from root directory.");

            var fullPath = BuildUri(remotePath);
            var fileName = Path.GetFileName(remotePath);

            var request = CreateRequest(fullPath, WebRequestMethods.Ftp.DeleteFile);

            using var response = (FtpWebResponse)request.GetResponse();

            // ── Audit log with full details ──
            AuditLogger.Log("FTP_DELETE", "File",
                $"Deleted {fileName} from {remotePath}. Reason: {reason}",
                userId: userId,
                entityId: remotePath);

            return FtpResult.Ok($"File '{fileName}' deleted successfully.", remotePath: remotePath, fileName: fileName);
        }
        catch (Exception ex)
        {
            ErrorLogger.Log(ex, userId: userId, controller: "SecureFtp", action: "Delete");
            return FtpResult.Fail($"Delete failed: {ex.Message}");
        }
    }

    /// <summary>
    /// Delete without requiring reason (use only when FtpConfig.RequireDeleteReason = false).
    /// </summary>
    public FtpResult DeleteSimple(string remotePath, int? userId = null)
    {
        try
        {
            remotePath = SanitizeRemotePath(remotePath);
            if (remotePath == "/" || remotePath.Count(c => c == '/') <= 1)
                return FtpResult.Fail("Cannot delete from root directory.");

            var fullPath = BuildUri(remotePath);
            var fileName = Path.GetFileName(remotePath);

            var request = CreateRequest(fullPath, WebRequestMethods.Ftp.DeleteFile);
            using var response = (FtpWebResponse)request.GetResponse();

            AuditLogger.Log("FTP_DELETE", "File",
                $"Deleted {fileName} from {remotePath}",
                userId: userId, entityId: remotePath);

            return FtpResult.Ok($"File '{fileName}' deleted.", remotePath: remotePath, fileName: fileName);
        }
        catch (Exception ex)
        {
            ErrorLogger.Log(ex, userId: userId, controller: "SecureFtp", action: "DeleteSimple");
            return FtpResult.Fail($"Delete failed: {ex.Message}");
        }
    }

    // ═══════════════════════════════════════════════════════════
    //  FILE INFO & LIST
    // ═══════════════════════════════════════════════════════════

    /// <summary>Check if a file exists on the FTP server.</summary>
    public bool FileExists(string remotePath)
    {
        try
        {
            remotePath = SanitizeRemotePath(remotePath);
            var request = CreateRequest(BuildUri(remotePath), WebRequestMethods.Ftp.GetFileSize);
            using var response = (FtpWebResponse)request.GetResponse();
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Get file size in bytes. Returns -1 if not found.</summary>
    public long GetFileSize(string remotePath)
    {
        try
        {
            remotePath = SanitizeRemotePath(remotePath);
            var request = CreateRequest(BuildUri(remotePath), WebRequestMethods.Ftp.GetFileSize);
            using var response = (FtpWebResponse)request.GetResponse();
            return response.ContentLength;
        }
        catch
        {
            return -1;
        }
    }

    /// <summary>List files in a remote directory.</summary>
    public List<string> ListFiles(string remotePath)
    {
        try
        {
            remotePath = SanitizeRemotePath(remotePath);
            var request = CreateRequest(BuildUri(remotePath), WebRequestMethods.Ftp.ListDirectory);

            using var response = (FtpWebResponse)request.GetResponse();
            using var reader = new StreamReader(response.GetResponseStream());
            var list = new List<string>();
            string? line;
            while ((line = reader.ReadLine()) != null)
            {
                if (!string.IsNullOrWhiteSpace(line))
                    list.Add(line.Trim());
            }
            return list;
        }
        catch
        {
            return new List<string>();
        }
    }

    // ═══════════════════════════════════════════════════════════
    //  RENAME / MOVE
    // ═══════════════════════════════════════════════════════════

    /// <summary>Rename or move a file on the server.</summary>
    public FtpResult Rename(string currentRemotePath, string newRemotePath, int? userId = null)
    {
        try
        {
            currentRemotePath = SanitizeRemotePath(currentRemotePath);
            newRemotePath = SanitizeRemotePath(newRemotePath);

            var request = CreateRequest(BuildUri(currentRemotePath), WebRequestMethods.Ftp.Rename);
            request.RenameTo = newRemotePath;

            using var response = (FtpWebResponse)request.GetResponse();

            AuditLogger.Log("FTP_RENAME", "File",
                $"Renamed {currentRemotePath} → {newRemotePath}",
                userId: userId);

            return FtpResult.Ok("File renamed successfully.", remotePath: newRemotePath);
        }
        catch (Exception ex)
        {
            ErrorLogger.Log(ex, userId: userId, controller: "SecureFtp", action: "Rename");
            return FtpResult.Fail($"Rename failed: {ex.Message}");
        }
    }

    // ═══════════════════════════════════════════════════════════
    //  PRIVATE HELPERS
    // ═══════════════════════════════════════════════════════════

    /// <summary>Build full FTP URI with port: ftp://host:port/path</summary>
    private string BuildUri(string remotePath)
    {
        // ftp://host:port/path (port 21 is default, still include for clarity)
        return $"{_host}:{_port}{remotePath}";
    }

    private FtpWebRequest CreateRequest(string uri, string method)
    {
        var request = (FtpWebRequest)WebRequest.Create(uri);
        request.Method = method;
        request.Credentials = new NetworkCredential(_username, _password);
        request.EnableSsl = _useSsl;
        request.UsePassive = _usePassive;
        request.UseBinary = true;
        request.KeepAlive = false;
        request.Timeout = 30000;       // 30 seconds
        request.ReadWriteTimeout = 60000; // 60 seconds for large files
        return request;
    }

    private string SanitizeRemotePath(string path)
    {
        // Normalize slashes
        path = path.Replace("\\", "/");

        // Prevent path traversal
        path = path.Replace("../", "/").Replace("..", "");

        // Ensure starts with /
        if (!path.StartsWith("/"))
            path = "/" + path;

        // Remove double slashes
        while (path.Contains("//"))
            path = path.Replace("//", "/");

        return path;
    }

    private void EnsureRemoteDirectory(string remotePath)
    {
        var parts = remotePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var currentPath = "";

        foreach (var part in parts)
        {
            currentPath += "/" + part;
            try
            {
                var request = CreateRequest(BuildUri(currentPath), WebRequestMethods.Ftp.MakeDirectory);
                using var response = (FtpWebResponse)request.GetResponse();
            }
            catch
            {
                // Directory already exists — that's fine
            }
        }
    }
}
