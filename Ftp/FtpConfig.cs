namespace MetaPonder.SharpKit.Ftp;

/// <summary>
/// FTP configuration — define allowed extensions, max size, and paths per project.
///
/// USAGE:
///   // Central config (all uploads share same rules)
///   var config = new FtpConfig("Documents", "pdf", "doc", "docx", "xlsx");
///
///   // With size limit
///   var config = new FtpConfig("Photos", maxSizeKB: 2048, "jpg", "png", "jpeg");
///
///   // Multiple configs for different upload types in same project
///   var photoConfig = new FtpConfig("StudentPhotos", maxSizeKB: 500, "jpg", "png");
///   var docConfig   = new FtpConfig("Documents", maxSizeKB: 5120, "pdf", "doc", "docx");
///   var resultConfig = new FtpConfig("Results", maxSizeKB: 10240, "pdf", "xlsx");
/// </summary>
public class FtpConfig
{
    /// <summary>Name of this config (for logging/identification).</summary>
    public string Name { get; }

    /// <summary>Allowed file extensions (without dot, lowercase). Empty = allow all.</summary>
    public HashSet<string> AllowedExtensions { get; }

    /// <summary>Max file size in KB. 0 = no limit.</summary>
    public long MaxSizeKB { get; set; }

    /// <summary>Whether to validate file content (magic bytes) in addition to extension.</summary>
    public bool ValidateMagicBytes { get; set; } = true;

    /// <summary>Whether delete operations require a reason (audit trail).</summary>
    public bool RequireDeleteReason { get; set; } = true;

    /// <summary>Blocked extensions — NEVER allow these regardless of AllowedExtensions.</summary>
    public static readonly HashSet<string> DangerousExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        "exe", "bat", "cmd", "com", "msi", "scr", "pif", "vbs", "vbe",
        "js", "jse", "wsf", "wsh", "ps1", "psm1", "psd1",
        "dll", "sys", "drv", "cpl", "inf", "reg",
        "hta", "jar", "asp", "aspx", "php", "jsp",
        "sh", "bash", "bin", "app", "action", "command"
    };

    /// <summary>
    /// Create FTP config with allowed extensions.
    /// </summary>
    /// <param name="name">Config name (e.g., "StudentPhotos", "Documents")</param>
    /// <param name="maxSizeKB">Max file size in KB (0 = no limit, default 5120 = 5MB)</param>
    /// <param name="allowedExtensions">Allowed extensions without dot: "jpg", "png", "pdf"</param>
    public FtpConfig(string name, long maxSizeKB = 5120, params string[] allowedExtensions)
    {
        Name = name;
        MaxSizeKB = maxSizeKB;
        AllowedExtensions = new HashSet<string>(
            allowedExtensions.Select(e => e.TrimStart('.').ToLower()),
            StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Create config with extensions only (default 5MB limit).
    /// </summary>
    public FtpConfig(string name, params string[] allowedExtensions)
        : this(name, 5120, allowedExtensions) { }

    /// <summary>Check if a file extension is allowed by this config.</summary>
    public bool IsExtensionAllowed(string fileName)
    {
        var ext = Path.GetExtension(fileName).TrimStart('.').ToLower();

        // Always block dangerous extensions
        if (DangerousExtensions.Contains(ext))
            return false;

        // If no allowed list specified, allow all (except dangerous)
        if (AllowedExtensions.Count == 0)
            return true;

        return AllowedExtensions.Contains(ext);
    }

    /// <summary>Check if file size is within limit.</summary>
    public bool IsSizeAllowed(long fileSizeBytes)
    {
        if (MaxSizeKB <= 0) return true;
        return fileSizeBytes <= MaxSizeKB * 1024;
    }

    /// <summary>Get human-readable allowed extensions string.</summary>
    public string AllowedExtensionsText()
        => AllowedExtensions.Count > 0
            ? string.Join(", ", AllowedExtensions.OrderBy(e => e))
            : "all (except executable/script files)";

    // ─── Pre-built configs for common use cases ───

    public static FtpConfig Photos(long maxSizeKB = 2048)
        => new("Photos", maxSizeKB, "jpg", "jpeg", "png", "gif", "bmp", "webp");

    public static FtpConfig Documents(long maxSizeKB = 10240)
        => new("Documents", maxSizeKB, "pdf", "doc", "docx", "xls", "xlsx", "ppt", "pptx", "txt", "csv");

    public static FtpConfig Images(long maxSizeKB = 5120)
        => new("Images", maxSizeKB, "jpg", "jpeg", "png", "gif", "bmp", "svg", "webp", "tiff");

    public static FtpConfig All(long maxSizeKB = 10240)
        => new("AllFiles", maxSizeKB);
}
