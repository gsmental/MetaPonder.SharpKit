using System.Text.RegularExpressions;
using System.Web;

namespace MetaPonder.SharpKit.Security;

/// <summary>
/// Input sanitization to prevent XSS, SQL Injection, and path traversal.
///
/// USAGE:
///   var clean = InputSanitizer.SanitizeHtml(userInput);     // strips dangerous HTML
///   bool safe = InputSanitizer.IsSafeSqlParam("hello");     // true
///   bool safe = InputSanitizer.IsSafeSqlParam("'; DROP--"); // false
///   var clean = InputSanitizer.StripPath(fileName);         // removes ../ and path chars
/// </summary>
public static class InputSanitizer
{
    // ═══════════════════════════════════════════════════════════
    //  XSS PREVENTION
    // ═══════════════════════════════════════════════════════════

    /// <summary>
    /// Remove dangerous HTML tags and attributes. Keeps plain text.
    /// Use this on ANY user input that will be displayed back in HTML.
    /// </summary>
    public static string SanitizeHtml(string? input)
    {
        if (string.IsNullOrEmpty(input)) return string.Empty;

        // Remove script tags and content
        input = Regex.Replace(input, @"<script[^>]*>[\s\S]*?</script>", "", RegexOptions.IgnoreCase);

        // Remove event handlers (onclick, onerror, onload, etc.)
        input = Regex.Replace(input, @"\s*on\w+\s*=\s*([""']).*?\1", "", RegexOptions.IgnoreCase);
        input = Regex.Replace(input, @"\s*on\w+\s*=\s*[^\s>]+", "", RegexOptions.IgnoreCase);

        // Remove javascript: and vbscript: protocols
        input = Regex.Replace(input, @"(javascript|vbscript|data)\s*:", "", RegexOptions.IgnoreCase);

        // Remove iframe, object, embed, form, input tags
        input = Regex.Replace(input, @"<\s*/?\s*(iframe|object|embed|form|input|textarea|button|select|link|meta|base|applet)[^>]*>",
            "", RegexOptions.IgnoreCase);

        // Remove style expressions
        input = Regex.Replace(input, @"expression\s*\(", "", RegexOptions.IgnoreCase);
        input = Regex.Replace(input, @"url\s*\(", "url (", RegexOptions.IgnoreCase);

        return input.Trim();
    }

    /// <summary>
    /// Full HTML encode — converts ALL HTML to safe text.
    /// Use when you want zero HTML in output.
    /// </summary>
    public static string EncodeHtml(string? input)
        => HttpUtility.HtmlEncode(input ?? string.Empty);

    /// <summary>
    /// Strip ALL HTML tags, keep only text content.
    /// </summary>
    public static string StripHtmlTags(string? input)
    {
        if (string.IsNullOrEmpty(input)) return string.Empty;
        return Regex.Replace(input, @"<[^>]+>", "").Trim();
    }

    // ═══════════════════════════════════════════════════════════
    //  SQL INJECTION DETECTION
    //  (Note: You already use parameterized SPs with Dapper,
    //   so SQL injection is mostly blocked. This is EXTRA defense
    //   for DbExec.RawSql() or any string concatenation.)
    // ═══════════════════════════════════════════════════════════

    private static readonly string[] SqlDangerousPatterns = new[]
    {
        "--",                    // SQL comment
        ";",                     // Statement terminator
        "/*",                    // Block comment start
        "*/",                    // Block comment end
        "xp_",                   // Extended stored procedures
        "sp_executesql",
        "exec(",
        "execute(",
        "' or ",                 // Classic injection
        "' and ",
        "1=1",
        "' union ",
        "' select ",
        "' insert ",
        "' update ",
        "' delete ",
        "' drop ",
        "' alter ",
        "' create ",
        "char(",
        "nchar(",
        "varchar(",
        "cast(",
        "convert(",
        "@@",                    // SQL Server system variables
        "waitfor",
        "benchmark(",
        "sleep(",
    };

    /// <summary>
    /// Check if a string value is safe to use (no SQL injection patterns).
    /// Returns true if safe, false if suspicious.
    /// USE THIS: When building dynamic queries or using RawSql().
    /// NOT NEEDED: For DbExec.Table/Exec/Scalar — Dapper parameterizes those.
    /// </summary>
    public static bool IsSafeSqlParam(string? input)
    {
        if (string.IsNullOrEmpty(input)) return true;

        var lower = input.ToLower().Trim();
        foreach (var pattern in SqlDangerousPatterns)
        {
            if (lower.Contains(pattern))
                return false;
        }
        return true;
    }

    /// <summary>
    /// Clean a string for safe SQL use — removes dangerous characters.
    /// </summary>
    public static string CleanSqlParam(string? input)
    {
        if (string.IsNullOrEmpty(input)) return string.Empty;
        return input.Replace("'", "''")  // Escape single quotes
                    .Replace("--", "")
                    .Replace(";", "")
                    .Replace("/*", "")
                    .Replace("*/", "")
                    .Trim();
    }

    // ═══════════════════════════════════════════════════════════
    //  PATH TRAVERSAL PREVENTION
    // ═══════════════════════════════════════════════════════════

    /// <summary>
    /// Remove path traversal characters from file name.
    /// Prevents: ../../../etc/passwd, C:\Windows\system32, etc.
    /// </summary>
    public static string StripPath(string? fileName)
    {
        if (string.IsNullOrEmpty(fileName)) return string.Empty;

        // Get just the file name, no directory
        fileName = Path.GetFileName(fileName);

        // Remove any remaining dangerous characters
        fileName = fileName.Replace("..", "")
                          .Replace("/", "")
                          .Replace("\\", "")
                          .Replace(":", "")
                          .Replace("~", "")
                          .Replace("%00", "")     // Null byte
                          .Replace("\0", "");      // Null char

        return fileName.Trim();
    }

    /// <summary>
    /// Validate that a file path stays within an allowed directory.
    /// Prevents directory traversal attacks.
    /// </summary>
    public static bool IsPathSafe(string filePath, string allowedDirectory)
    {
        try
        {
            var fullPath = Path.GetFullPath(filePath);
            var allowedDir = Path.GetFullPath(allowedDirectory);
            return fullPath.StartsWith(allowedDir, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    // ═══════════════════════════════════════════════════════════
    //  SENSITIVE DATA MASKING (for logging)
    // ═══════════════════════════════════════════════════════════

    /// <summary>
    /// Mask sensitive values before logging.
    /// "9876543210" → "98****3210"
    /// </summary>
    public static string MaskMobile(string? mobile)
    {
        if (string.IsNullOrEmpty(mobile) || mobile.Length < 6) return "****";
        return mobile[..2] + new string('*', mobile.Length - 4) + mobile[^4..];
    }

    /// <summary>"user@example.com" → "u***@example.com"</summary>
    public static string MaskEmail(string? email)
    {
        if (string.IsNullOrEmpty(email) || !email.Contains('@')) return "****";
        var parts = email.Split('@');
        var name = parts[0].Length > 1 ? parts[0][..1] + new string('*', parts[0].Length - 1) : "*";
        return name + "@" + parts[1];
    }

    /// <summary>"123456789012" → "1234****9012"</summary>
    public static string MaskAadhaar(string? aadhaar)
    {
        if (string.IsNullOrEmpty(aadhaar) || aadhaar.Length < 8) return "****";
        return aadhaar[..4] + new string('*', aadhaar.Length - 8) + aadhaar[^4..];
    }

    /// <summary>Mask any string: show first and last N chars.</summary>
    public static string Mask(string? value, int showChars = 2)
    {
        if (string.IsNullOrEmpty(value)) return "****";
        if (value.Length <= showChars * 2) return new string('*', value.Length);
        return value[..showChars] + new string('*', value.Length - showChars * 2) + value[^showChars..];
    }
}
