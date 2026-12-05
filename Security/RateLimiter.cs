using System.Collections.Concurrent;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Builder;

namespace MetaPonder.SharpKit.Security;

/// <summary>
/// Simple in-memory rate limiter. Prevents brute-force and DDoS on your API.
///
/// SETUP (one line in Program.cs):
///   app.UseRateLimiter(maxRequests: 100, windowSeconds: 60);
///   // 100 requests per minute per IP
///
/// For login endpoints, use stricter limits:
///   app.UseRateLimiter(maxRequests: 5, windowSeconds: 300, pathFilter: "/api/Auth/");
///   // 5 login attempts per 5 minutes
/// </summary>
public static class RateLimiterMiddleware
{
    public static IApplicationBuilder UseRateLimiter(
        this IApplicationBuilder app,
        int maxRequests = 100,
        int windowSeconds = 60,
        string? pathFilter = null)
    {
        var tracker = new ConcurrentDictionary<string, ClientInfo>();

        // Cleanup old entries every 5 minutes
        var cleanupTimer = new Timer(_ =>
        {
            var cutoff = DateTime.UtcNow.AddMinutes(-10);
            foreach (var key in tracker.Keys.ToList())
            {
                if (tracker.TryGetValue(key, out var info) && info.WindowStart < cutoff)
                    tracker.TryRemove(key, out ClientInfo _);
            }
        }, null, TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(5));

        return app.Use(async (context, next) =>
        {
            // Skip if path filter doesn't match
            if (pathFilter != null &&
                !context.Request.Path.StartsWithSegments(pathFilter, StringComparison.OrdinalIgnoreCase))
            {
                await next();
                return;
            }

            var clientIp = GetClientIp(context);
            var key = pathFilter != null ? $"{clientIp}:{pathFilter}" : clientIp;
            var now = DateTime.UtcNow;

            var info = tracker.GetOrAdd(key, _ => new ClientInfo { WindowStart = now, RequestCount = 0 });

            lock (info)
            {
                // Reset window if expired
                if ((now - info.WindowStart).TotalSeconds > windowSeconds)
                {
                    info.WindowStart = now;
                    info.RequestCount = 0;
                }

                info.RequestCount++;

                if (info.RequestCount > maxRequests)
                {
                    context.Response.StatusCode = 429; // Too Many Requests
                    context.Response.Headers["Retry-After"] = windowSeconds.ToString();
                    context.Response.ContentType = "application/json";
                    var remaining = windowSeconds - (int)(now - info.WindowStart).TotalSeconds;
                    context.Response.WriteAsync(
                        $"{{\"success\":false,\"statusCode\":429,\"data\":null,\"message\":\"Too many requests. Try again in {remaining} seconds.\"}}");
                    return;
                }
            }

            // Add rate limit headers
            context.Response.Headers["X-RateLimit-Limit"] = maxRequests.ToString();
            context.Response.Headers["X-RateLimit-Remaining"] = Math.Max(0, maxRequests - info.RequestCount).ToString();

            await next();
        });
    }

    private static string GetClientIp(HttpContext context)
    {
        // Check for forwarded IP (behind load balancer/reverse proxy)
        var forwarded = context.Request.Headers["X-Forwarded-For"].FirstOrDefault();
        if (!string.IsNullOrEmpty(forwarded))
            return forwarded.Split(',')[0].Trim();

        return context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
    }

    private class ClientInfo
    {
        public DateTime WindowStart { get; set; }
        public int RequestCount { get; set; }
    }
}
