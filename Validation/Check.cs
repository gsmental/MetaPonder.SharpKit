using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;

namespace MetaPonder.SharpKit.Validation;

/// <summary>
/// Clean validation methods. Replaces the entire ValidateMain class.
/// All methods are static — no instance needed.
///
/// NAMING CONVENTION:
///   Check.Is___()     → returns bool
///   Check.Require___() → returns bool (must be non-empty + valid)
///
/// USAGE:
///   if (!Check.IsEmail(email)) return ApiResponse.BadRequest("Invalid email");
///   if (!Check.IsMobile(phone)) return ApiResponse.BadRequest("Invalid mobile");
/// </summary>
public static class Check
{
    // ═══════════════════════════════════════════════════════════
    //  STRING CHECKS
    // ═══════════════════════════════════════════════════════════

    public static bool IsEmpty(string? value)
        => string.IsNullOrWhiteSpace(value);

    public static bool IsNotEmpty(string? value)
        => !string.IsNullOrWhiteSpace(value);

    public static bool IsLength(string value, int min, int max)
        => value.Length >= min && value.Length <= max;

    public static bool IsMinLength(string value, int min)
        => value.Length >= min;

    public static bool IsMaxLength(string value, int max)
        => value.Length <= max;

    public static bool IsAlpha(string value)
        => Regex.IsMatch(value, @"^[a-zA-Z]+$");

    public static bool IsNumeric(string value)
        => Regex.IsMatch(value, @"^[0-9]+$");

    public static bool IsAlphaNumeric(string value)
        => Regex.IsMatch(value, @"^[a-zA-Z0-9]+$");

    public static bool IsAlphaNumericUnderscore(string value)
        => Regex.IsMatch(value, @"^[a-zA-Z0-9_]+$");

    public static bool IsUpper(string value)
        => value == value.ToUpper();

    public static bool IsLower(string value)
        => value == value.ToLower();

    public static bool IsIdentical(string a, string b)
        => a.Trim().Equals(b.Trim());


    // ═══════════════════════════════════════════════════════════
    //  CONTACT VALIDATIONS
    // ═══════════════════════════════════════════════════════════

    public static bool IsEmail(string? email)
    {
        if (string.IsNullOrWhiteSpace(email)) return false;
        return Regex.IsMatch(email.Trim(),
            @"^[\w\.-]+@([\w-]+\.)+[a-zA-Z]{2,}$");
    }

    /// <summary>Indian 10-digit mobile starting with 6-9.</summary>
    public static bool IsMobile(string? mobile)
    {
        if (string.IsNullOrWhiteSpace(mobile)) return false;
        return Regex.IsMatch(mobile.Trim(), @"^[6-9]\d{9}$");
    }

    /// <summary>12-digit Aadhaar number.</summary>
    public static bool IsAadhaar(string? aadhaar)
    {
        if (string.IsNullOrWhiteSpace(aadhaar)) return false;
        return Regex.IsMatch(aadhaar.Trim(), @"^\d{12}$");
    }


    // ═══════════════════════════════════════════════════════════
    //  NUMBER VALIDATIONS
    // ═══════════════════════════════════════════════════════════

    public static bool IsPositiveNumber(string value)
        => decimal.TryParse(value, out var n) && n > 0;

    public static bool IsNegativeAllowed(string value)
        => Regex.IsMatch(value, @"^-?[0-9]+$");

    public static bool IsPositiveInt(int value)
        => value > 0;

    /// <summary>Validate multiple numeric string values at once.</summary>
    public static bool RequireAllNumeric(params string[] values)
        => values.All(v => !string.IsNullOrWhiteSpace(v) && IsNumeric(v));

    /// <summary>Validate multiple non-empty strings at once.</summary>
    public static bool RequireAll(params string[] values)
        => values.All(v => !string.IsNullOrWhiteSpace(v));


    // ═══════════════════════════════════════════════════════════
    //  IP ADDRESS
    // ═══════════════════════════════════════════════════════════

    public static bool IsIPv4(string? address)
    {
        if (string.IsNullOrEmpty(address)) return false;
        return IPAddress.TryParse(address, out var ip) && ip.AddressFamily == AddressFamily.InterNetwork;
    }

    public static bool IsIPv6(string? address)
    {
        if (string.IsNullOrEmpty(address)) return false;
        return IPAddress.TryParse(address, out var ip) && ip.AddressFamily == AddressFamily.InterNetworkV6;
    }

    public static bool IsIP(string? address)
        => IsIPv4(address) || IsIPv6(address);


    // ═══════════════════════════════════════════════════════════
    //  DATE
    // ═══════════════════════════════════════════════════════════

    public static bool IsDate(string? value)
        => DateTime.TryParse(value, out _);


    // ═══════════════════════════════════════════════════════════
    //  FILE VALIDATION
    // ═══════════════════════════════════════════════════════════

    /// <summary>
    /// Validate file: check extension, size, and magic bytes.
    /// Replaces: GetFileSizeWithExtention + CheckFileContent (200+ lines → 1 call).
    /// </summary>
    /// <param name="fileName">File name with extension</param>
    /// <param name="fileBytes">File content bytes</param>
    /// <param name="maxSizeKB">Max allowed size in KB</param>
    /// <param name="allowedExtensions">Allowed extensions without dot: "jpg", "pdf", etc.</param>
    /// <returns>Validation result with error message if invalid</returns>
    public static FileCheckResult IsValidFile(string fileName, byte[] fileBytes, int maxSizeKB, params string[] allowedExtensions)
    {
        // Size check
        if (fileBytes.Length / 1024.0 > maxSizeKB)
            return FileCheckResult.Invalid("File size exceeds " + maxSizeKB + " KB");

        // Extension check
        var ext = Path.GetExtension(fileName).TrimStart('.').ToLower();
        if (!allowedExtensions.Any(e => e.ToLower() == ext))
            return FileCheckResult.Invalid("File type '" + ext + "' not allowed");

        // Path traversal check
        if (fileName != Path.GetFileName(fileName))
            return FileCheckResult.Invalid("Invalid file name");

        // Magic bytes check
        if (!CheckMagicBytes(fileBytes, ext))
            return FileCheckResult.Invalid("File content doesn't match extension");

        return FileCheckResult.Valid();
    }

    /// <summary>Safe file name check (no path traversal).</summary>
    public static bool IsSafeFileName(string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName)) return false;
        return fileName == Path.GetFileName(fileName) && !fileName.Contains("..");
    }

    private static bool CheckMagicBytes(byte[] bytes, string ext)
    {
        if (bytes.Length < 4) return false;

        var signatures = new Dictionary<string, byte[][]>
        {
            ["jpg"]  = new[] { new byte[] { 0xFF, 0xD8, 0xFF } },
            ["jpeg"] = new[] { new byte[] { 0xFF, 0xD8, 0xFF } },
            ["png"]  = new[] { new byte[] { 0x89, 0x50, 0x4E, 0x47 } },
            ["gif"]  = new[] { new byte[] { 0x47, 0x49, 0x46, 0x38 } },
            ["pdf"]  = new[] { new byte[] { 0x25, 0x50, 0x44, 0x46 } },
            ["zip"]  = new[] { new byte[] { 0x50, 0x4B, 0x03, 0x04 } },
            ["docx"] = new[] { new byte[] { 0x50, 0x4B, 0x03, 0x04 } },
            ["xlsx"] = new[] { new byte[] { 0x50, 0x4B, 0x03, 0x04 } },
            ["pptx"] = new[] { new byte[] { 0x50, 0x4B, 0x03, 0x04 } },
            ["doc"]  = new[] { new byte[] { 0xD0, 0xCF, 0x11, 0xE0 } },
            ["bmp"]  = new[] { new byte[] { 0x42, 0x4D } },
            ["rar"]  = new[] { new byte[] { 0x52, 0x61, 0x72, 0x21 } },
            ["ico"]  = new[] { new byte[] { 0x00, 0x00, 0x01, 0x00 } },
        };

        if (!signatures.ContainsKey(ext))
            return true; // unknown extension — skip magic byte check

        return signatures[ext].Any(sig =>
            sig.Length <= bytes.Length &&
            sig.Select((b, i) => b == bytes[i]).Count(x => x) >= 2);
    }
}

public class FileCheckResult
{
    public bool IsValid { get; set; }
    public string Error { get; set; } = "";

    public static FileCheckResult Valid() => new() { IsValid = true };
    public static FileCheckResult Invalid(string error) => new() { IsValid = false, Error = error };
}
