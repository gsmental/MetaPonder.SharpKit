using MetaPonder.SharpKit.Logging;
using Microsoft.AspNetCore.Builder;
using System.Diagnostics;

namespace MetaPonder.SharpKit.Security;

/// <summary>
/// Logs every API request: who called what, from where, how long it took.
/// Logs slow requests as warnings. Tracks suspicious activity.
///
/// SETUP (one line in Program.cs):
///   app.UseRequestLogger(slowThresholdMs: 3000);  // log warning if >3 seconds
/// </summary>
public static class RequestLoggerMiddleware
{
    public static IApplicationBuilder UseRequestLogger(
        this IApplicationBuilder app,
        int slowThresholdMs = 3000,
        bool logAllRequests = false)
    {
        return app.Use(async (context, next) =>
        {
            var sw = Stopwatch.StartNew();
            var ip = context.Request.Headers["X-Forwarded-For"].FirstOrDefault()
                     ?? context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
            var method = context.Request.Method;
            var path = context.Request.Path.ToString();

            await next();

            sw.Stop();
            var elapsed = sw.ElapsedMilliseconds;
            var statusCode = context.Response.StatusCode;

            // Log slow requests as warning
            if (elapsed > slowThresholdMs)
            {
                ErrorLogger.LogMessage(
                    $"SLOW REQUEST: {method} {path} took {elapsed}ms (threshold: {slowThresholdMs}ms)",
                    severity: "Warning",
                    controller: path);
            }

            // Log failed requests (500 errors)
            if (statusCode >= 500)
            {
                ErrorLogger.LogMessage(
                    $"SERVER ERROR: {method} {path} returned {statusCode} from IP {ip}",
                    severity: "Critical",
                    controller: path);
            }

            // Log suspicious patterns
            if (IsSuspicious(path))
            {
                ErrorLogger.LogMessage(
                    $"SUSPICIOUS REQUEST: {method} {path} from IP {ip}",
                    severity: "Warning",
                    controller: "SecurityAlert");
            }

            // Optional: log every request (for audit/debugging — high volume!)
            if (logAllRequests)
            {
                Debug.WriteLine($"[{DateTime.Now:HH:mm:ss}] {statusCode} {method} {path} ({elapsed}ms) IP:{ip}");
            }
        });
    }

    private static bool IsSuspicious(string path)
    {
        var lower = path.ToLower();
        return lower.Contains("..") ||          // Path traversal
               lower.Contains("//") ||          // Double slash
               lower.Contains("<script") ||     // XSS attempt
               lower.Contains("' or ") ||       // SQL injection
               lower.Contains("cmd.exe") ||     // Command injection
               lower.Contains("/etc/passwd") || // Linux path
               lower.Contains("wp-admin") ||    // WordPress scanner
               lower.Contains("phpmyadmin") ||  // PHP scanner
               lower.Contains(".env") ||        // Env file scan
               lower.Contains("web.config");    // IIS config scan
    }
}
