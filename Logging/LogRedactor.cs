using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace MetaPonder.SharpKit.Logging;

/// <summary>
/// Turns parameters into JSON for the logs, with sensitive values replaced by "****".
/// Used automatically by SafeTable / SafeList / SafeExec and BulkInsertHelper.
/// </summary>
public static class LogRedactor
{
    private const string Masked = "****";

    // Masked when the name contains any of these
    private static readonly string[] SensitiveParts =
    {
        "password", "passwd", "passcode", "pwd", "secret", "token", "apikey", "privatekey",
        "connectionstring", "credential", "aadhaar", "aadhar", "cardnumber", "cardno", "accountnumber", "accountno",
    };

    // Masked only as the whole name, because they are common inside other words (pin → shipping)
    private static readonly HashSet<string> SensitiveNames = new() { "pass", "pin", "mpin", "upin", "otp", "cvv", "cvc" };

    /// <summary>Serialize parameters to JSON for logging, masking sensitive values.</summary>
    public static string? Serialize(object? param)
    {
        if (param == null) return null;
        try
        {
            var json = JToken.FromObject(param);
            Redact(json);
            return json.ToString(Formatting.None);
        }
        catch
        {
            // Not ToString(): on an anonymous object that prints every value unmasked
            return $"[{param.GetType().Name} could not be serialized]";
        }
    }

    private static void Redact(JToken token)
    {
        if (token is JProperty property && IsSensitive(property.Name))
        {
            if (property.Value.Type != JTokenType.Null) property.Value = Masked;
            return;
        }
        foreach (var child in token.Children().ToList())
            Redact(child);
    }

    private static bool IsSensitive(string name)
    {
        var plain = new string(name.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();
        return SensitiveNames.Contains(plain) || SensitiveParts.Any(plain.Contains);
    }
}
