using System.Security.Claims;
using Microsoft.AspNetCore.Http;

namespace MetaPonder.SharpKit.Security;

/// <summary>
/// JWT helper for extracting claims safely.
/// Use in controllers instead of parsing claims manually.
///
/// USAGE:
///   var userId = JwtHelper.GetUserId(HttpContext);
///   var role   = JwtHelper.GetClaim(HttpContext, "RoleId");
///   var ip     = JwtHelper.GetClientIp(HttpContext);
/// </summary>
public static class JwtHelper
{
    /// <summary>Get a specific claim value. Returns null if not found.</summary>
    public static string? GetClaim(HttpContext context, string claimType)
        => context.User?.FindFirst(claimType)?.Value;

    /// <summary>Get role ID.</summary>
    public static int GetRoleId(HttpContext context)
    {
        var value = GetClaim(context, "RoleId") ?? GetClaim(context, ClaimTypes.Role) ?? "0";
        return int.TryParse(value, out int id) ? id : 0;
    }

    /// <summary>Get client IP address (handles reverse proxy).</summary>
    public static string GetClientIp(HttpContext context)
    {
        var forwarded = context.Request.Headers["X-Forwarded-For"].FirstOrDefault();
        if (!string.IsNullOrEmpty(forwarded))
            return forwarded.Split(',')[0].Trim();
        return context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
    }

    /// <summary>Get all claims as dictionary (for debugging/logging).</summary>
    public static Dictionary<string, string> GetAllClaims(HttpContext context)
    {
        return context.User?.Claims?
            .ToDictionary(c => c.Type, c => c.Value)
            ?? new Dictionary<string, string>();
    }

    /// <summary>Check if user has a specific role.</summary>
    public static bool HasRole(HttpContext context, string role)
        => context.User?.IsInRole(role) ?? false;

    /// <summary>Check if token is about to expire (within N minutes).</summary>
    public static bool IsTokenExpiringSoon(HttpContext context, int withinMinutes = 5)
    {
        var exp = GetClaim(context, "exp");
        if (exp == null || !long.TryParse(exp, out long expUnix)) return false;
        var expTime = DateTimeOffset.FromUnixTimeSeconds(expUnix);
        return expTime < DateTimeOffset.UtcNow.AddMinutes(withinMinutes);
    }
}
