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

    private const int MaxSanitizePasses = 20;

    /// <summary>
    /// Remove dangerous HTML tags and attributes. Keeps plain text and simple formatting.
    /// This is a blocklist, so it can't catch every trick. If you don't need to
    /// keep any HTML, use EncodeHtml instead: it is always safe.
    /// </summary>
    public static string SanitizeHtml(string? input)
    {
        if (string.IsNullOrEmpty(input)) return string.Empty;

        // Removing one piece can join the text around it into a new tag
        // (<scr<script></script>ipt>), so repeat until nothing changes.
        for (var pass = 0; pass < MaxSanitizePasses; pass++)
        {
            var cleaned = SanitizeOnce(input);
            if (cleaned == input) return cleaned.Trim();
            input = cleaned;
        }

        // Still changing: deliberately nested input. Don't trust any of its HTML.
        return EncodeHtml(input).Trim();
    }

    private static string SanitizeOnce(string input)
    {
        // Remove script tags and content
        input = Regex.Replace(input, @"<script[^>]*>[\s\S]*?</script[^>]*>", "", RegexOptions.IgnoreCase);

        // Remove event handlers (onclick, onerror, onload, etc.)
        input = Regex.Replace(input, @"\s*on\w+\s*=\s*([""']).*?\1", "", RegexOptions.IgnoreCase | RegexOptions.Singleline);
        input = Regex.Replace(input, @"\s*on\w+\s*=\s*[^\s>]+", "", RegexOptions.IgnoreCase);

        // Remove javascript: and vbscript: protocols
        input = Regex.Replace(input, @"(javascript|vbscript|data)\s*:", "", RegexOptions.IgnoreCase);

        // Same protocols hidden with entities or line breaks (java&#115;cript:)
        input = Regex.Replace(input, @"\b(href|src|action|background|poster)\s*=\s*(""[^""]*""|'[^']*'|[^\s>]+)",
            m => IsScriptUrl(m.Groups[2].Value) ? "" : m.Value, RegexOptions.IgnoreCase);

        // Remove dangerous tags, including unclosed <script> and one cut off at the end of the input
        const string tags = @"(script|svg|math|style|iframe|object|embed|form|input|textarea|button|select|link|meta|base|applet)\b";
        input = Regex.Replace(input, @"<\s*/?\s*" + tags + "[^>]*>|</?" + tags + "[^>]*$", "", RegexOptions.IgnoreCase);

        // Remove style expressions
        input = Regex.Replace(input, @"expression\s*\(", "", RegexOptions.IgnoreCase);
        return Regex.Replace(input, @"url\s*\(", "url (", RegexOptions.IgnoreCase);
    }

    private static bool IsScriptUrl(string attributeValue)
    {
        var url = HttpUtility.HtmlDecode(attributeValue.Trim('"', '\''));
        url = new string(url.Where(c => !char.IsWhiteSpace(c) && !char.IsControl(c)).ToArray());
        return Regex.IsMatch(url, "^(javascript|vbscript|data):", RegexOptions.IgnoreCase);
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
            var allowedDir = Path.TrimEndingDirectorySeparator(Path.GetFullPath(allowedDirectory));

            // Compare with a trailing separator so "C:\uploads-old" isn't taken as inside "C:\uploads"
            var prefix = Path.EndsInDirectorySeparator(allowedDir) ? allowedDir : allowedDir + Path.DirectorySeparatorChar;
            return fullPath.Equals(allowedDir, StringComparison.OrdinalIgnoreCase)
                || fullPath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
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
