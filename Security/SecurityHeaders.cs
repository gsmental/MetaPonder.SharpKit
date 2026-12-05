
using Microsoft.AspNetCore.Builder;

namespace MetaPonder.SharpKit.Security;

/// <summary>
/// Security headers middleware.
/// Adds HTTP security headers to protect applications against common
/// browser-based attacks, information disclosure and unsafe caching.
///
/// SETUP:
/// app.UseSecurityHeaders();
///
/// Register after forwarded headers middleware and before routing.
/// </summary>
public static class SecurityHeadersMiddleware
{
    public static IApplicationBuilder UseSecurityHeaders(
        this IApplicationBuilder app)
    {
        return app.Use(async (context, next) =>
        {
            var headers = context.Response.Headers;

            // Prevent MIME type sniffing
            headers["X-Content-Type-Options"] = "nosniff";

            // Prevent clickjacking
            headers["X-Frame-Options"] = "DENY";

            // Control referrer information
            headers["Referrer-Policy"] =
                "strict-origin-when-cross-origin";

            // Disable unnecessary browser permissions
            headers["Permissions-Policy"] =
                "camera=(), microphone=(), geolocation=(), payment=()";

            // Prevent legacy cross-domain policy files
            headers["X-Permitted-Cross-Domain-Policies"] = "none";

            // Disable DNS prefetching
            headers["X-DNS-Prefetch-Control"] = "off";

            // Prevent caching of sensitive API responses
            headers["Cache-Control"] = "no-store, no-cache, must-revalidate";
            headers["Pragma"] = "no-cache";

            // Enforce HTTPS (only when the request uses HTTPS)
            if (context.Request.IsHttps)
            {
                headers["Strict-Transport-Security"] =
                    "max-age=31536000";
            }

            // Remove server identification before response starts
            context.Response.OnStarting(() =>
            {
                var responseHeaders = context.Response.Headers;

                responseHeaders.Remove("Server");
                responseHeaders.Remove("X-Powered-By");
                responseHeaders.Remove("X-AspNet-Version");
                responseHeaders.Remove("X-AspNetMvc-Version");

                return Task.CompletedTask;
            });

            await next();
        });
    }
}
