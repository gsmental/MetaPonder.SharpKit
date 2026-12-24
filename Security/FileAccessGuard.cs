using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Builder;

namespace MetaPonder.SharpKit.Security;

/// <summary>
/// Blocks direct download of sensitive ASP.NET Core files from the browser.
/// Prevents access to: .cs, .config, .json (settings), .xml, .csproj, .sln,
/// .env, .git, .yml, .yaml, .md, .dll (from source), and more.
///
/// SETUP (one line in Program.cs — add BEFORE app.UseStaticFiles()):
///   app.UseFileAccessGuard();
///
/// Custom blocked extensions:
///   app.UseFileAccessGuard(extraExtensions: ".log", ".bak", ".sql");
///
/// Allow specific paths (e.g., public XML API):
///   app.UseFileAccessGuard(allowPaths: "/api/feed.xml", "/public/data.json");
/// </summary>
public static class FileAccessGuardMiddleware
{
    /// <summary>
    /// Blocked file extensions — NEVER serve these via HTTP.
    /// </summary>
    private static readonly HashSet<string> BlockedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        // ── Source Code ──
        ".cs", ".vb", ".fs",                          // C#, VB.NET, F#
        ".cshtml", ".razor",                           // Razor views
        ".csx",                                        // C# script

        // ── Configuration & Settings ──
        ".config",                                     // web.config, app.config
        ".json",                                       // appsettings.json, secrets
        ".xml",                                        // XML configs
        ".yml", ".yaml",                               // Docker, CI/CD configs
        ".env",                                        // Environment variables
        ".ini", ".cfg",                                // INI configs
        ".toml",                                       // TOML configs

        // ── Project & Build Files ──
        ".csproj", ".vbproj", ".fsproj",               // Project files
        ".sln",                                        // Solution files
        ".props", ".targets",                          // MSBuild
        ".nuspec",                                     // NuGet spec
        ".nupkg",                                      // NuGet package

        // ── Compiled & Binary ──
        ".dll", ".pdb", ".exe",                        // Binaries & debug symbols
        ".mdb",                                        // Mono debug

        // ── Database ──
        ".mdf", ".ldf",                                // SQL Server DB files
        ".db", ".sqlite", ".sqlite3",                  // SQLite
        ".bak",                                        // Database backups
        ".sql",                                        // SQL scripts

        // ── Secrets & Keys ──
        ".key", ".pem", ".pfx", ".cer", ".crt",       // Certificates & keys
        ".p12", ".jks",                                // Java keystore (if present)

        // ── Logs ──
        ".log",                                        // Log files

        // ── Source Control ──
        ".gitignore", ".gitattributes",                // Git files

        // ── Documentation (optional — may contain internal info) ──
        ".md",                                         // Markdown docs

        // ── Other Dangerous ──
        ".bat", ".cmd", ".ps1", ".sh",                 // Scripts
        ".dockerignore",                               // Docker
    };

    /// <summary>
    /// Blocked file names (exact match, case-insensitive).
    /// </summary>
    private static readonly HashSet<string> BlockedFileNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "appsettings.json",
        "appsettings.development.json",
        "appsettings.production.json",
        "appsettings.staging.json",
        "web.config",
        "app.config",
        "dockerfile",
        "docker-compose.yml",
        "docker-compose.yaml",
        ".dockerignore",
        ".gitignore",
        ".gitattributes",
        "global.json",
        "nuget.config",
        "launchsettings.json",
        "secrets.json",
        "bundleconfig.json",
        ".editorconfig",
        "package.json",
        "package-lock.json",
        "tsconfig.json",
        "program.cs",
        "startup.cs",
    };

    /// <summary>
    /// Blocked path segments — block if URL contains these.
    /// </summary>
    private static readonly string[] BlockedPathSegments =
    {
        "/.git/",
        "/.git",
        "/.vs/",
        "/.vscode/",
        "/bin/",
        "/obj/",
        "/properties/",
        "/app_data/",
        "/app_code/",
        "/node_modules/",
        "/.nuget/",
    };

    /// <summary>
    /// Add file access guard middleware. Place BEFORE app.UseStaticFiles().
    /// </summary>
    /// <param name="app">Application builder</param>
    /// <param name="extraExtensions">Additional extensions to block (e.g., ".log", ".bak")</param>
    /// <param name="allowPaths">Specific paths to allow even if extension is blocked (e.g., "/api/feed.xml")</param>
    /// <param name="blockMessage">Custom 404 message (default: generic "not found")</param>
    public static IApplicationBuilder UseFileAccessGuard(
        this IApplicationBuilder app,
        string[]? extraExtensions = null,
        string[]? allowPaths = null,
        string? blockMessage = null)
    {
        // Build allowed paths set
        var allowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (allowPaths != null)
        {
            foreach (var p in allowPaths)
                allowed.Add(p);
        }

        // Build extra blocked extensions
        var extraBlocked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (extraExtensions != null)
        {
            foreach (var ext in extraExtensions)
            {
                var e = ext.StartsWith(".") ? ext : "." + ext;
                extraBlocked.Add(e);
            }
        }

        return app.Use(async (context, next) =>
        {
            var path = context.Request.Path.Value ?? "";

            // Skip API routes — they're handled by controllers
            if (path.StartsWith("/api/", StringComparison.OrdinalIgnoreCase))
            {
                await next();
                return;
            }

            // Check if path is explicitly allowed
            if (allowed.Contains(path))
            {
                await next();
                return;
            }

            // ── Check 1: Blocked path segments ──
            var lowerPath = path.ToLowerInvariant();
            foreach (var segment in BlockedPathSegments)
            {
                if (lowerPath.Contains(segment))
                {
                    await Return404(context, blockMessage);
                    return;
                }
            }

            // ── Check 2: Blocked file names (exact) ──
            var fileName = Path.GetFileName(path);
            if (!string.IsNullOrEmpty(fileName) && BlockedFileNames.Contains(fileName))
            {
                await Return404(context, blockMessage);
                return;
            }

            // ── Check 3: Blocked extensions ──
            var extension = Path.GetExtension(path);
            if (!string.IsNullOrEmpty(extension) && !IsApiDescription(path, extension))
            {
                if (BlockedExtensions.Contains(extension) || extraBlocked.Contains(extension))
                {
                    await Return404(context, blockMessage);
                    return;
                }
            }

            // ── Check 4: Path traversal attempts ──
            if (lowerPath.Contains("..") || lowerPath.Contains("~") ||
                lowerPath.Contains("%2e") || lowerPath.Contains("%252e"))
            {
                await Return404(context, blockMessage);
                return;
            }

            // ── Check 5: Null bytes (classic bypass trick) ──
            if (lowerPath.Contains("%00") || lowerPath.Contains('\0'))
            {
                await Return404(context, blockMessage);
                return;
            }

            await next();
        });
    }

    /// <summary>Swagger / OpenAPI documents are generated by the app, not files on disk.</summary>
    private static bool IsApiDescription(string path, string extension)
        => extension.Equals(".json", StringComparison.OrdinalIgnoreCase)
           && (path.StartsWith("/swagger/", StringComparison.OrdinalIgnoreCase)
               || path.StartsWith("/openapi/", StringComparison.OrdinalIgnoreCase));

    private static async Task Return404(HttpContext context, string? customMessage)
    {
        // Return 404 (NOT 403) — don't reveal that the file exists
        context.Response.StatusCode = 404;
        context.Response.ContentType = "application/json";
        var message = customMessage ?? "The requested resource was not found.";
        await context.Response.WriteAsync(
            $"{{\"success\":false,\"statusCode\":404,\"data\":null,\"message\":\"{message}\"}}");
    }
}
