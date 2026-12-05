namespace MetaPonder.SharpKit.Ftp;

/// <summary>
/// Result of an FTP operation (upload, download, delete).
/// </summary>
public class FtpResult
{
    public bool Success { get; set; }
    public string Message { get; set; } = "";
    public string? RemotePath { get; set; }
    public string? LocalPath { get; set; }
    public string? FileName { get; set; }
    public long FileSize { get; set; }

    public static FtpResult Ok(string message, string? remotePath = null, string? fileName = null, long fileSize = 0)
        => new() { Success = true, Message = message, RemotePath = remotePath, FileName = fileName, FileSize = fileSize };

    public static FtpResult Fail(string message)
        => new() { Success = false, Message = message };
}
