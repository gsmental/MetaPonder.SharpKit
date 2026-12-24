using System.Collections.Concurrent;
using System.Net;
using Microsoft.AspNetCore.Http;

namespace MetaPonder.SharpKit.Security;

/// <summary>
/// Finds the real client IP without letting clients fake it.
///
/// X-Forwarded-For is only believed when the request arrives from a trusted proxy.
/// The local machine is always trusted. If your proxy or load balancer runs on
/// another server, register it once in Program.cs:
///   ClientIp.TrustProxy("10.0.0.5");
/// </summary>
public static class ClientIp
{
    private static readonly ConcurrentDictionary<IPAddress, byte> _trustedProxies = new();

    /// <summary>Trust X-Forwarded-For when it is sent by this proxy or load balancer.</summary>
    public static void TrustProxy(string ipAddress)
        => _trustedProxies[Normalize(IPAddress.Parse(ipAddress))] = 0;

    /// <summary>Get the client IP address, or "unknown" when there is none.</summary>
    public static string Get(HttpContext context)
    {
        var remote = context.Connection.RemoteIpAddress;
        if (remote == null) return "unknown";

        var current = Normalize(remote);

        // Each proxy appends the address it saw, so walk from the right and stop at
        // the first address that isn't one of our proxies. Anything further left was
        // supplied by the client and can't be trusted.
        var hops = string.Join(",", context.Request.Headers["X-Forwarded-For"].ToArray())
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        for (var i = hops.Length - 1; i >= 0 && IsTrusted(current); i--)
        {
            // IPEndPoint also accepts "ip:port", which some proxies send
            if (!IPEndPoint.TryParse(hops[i], out var hop)) break;
            current = Normalize(hop.Address);
        }

        return current.ToString();
    }

    private static bool IsTrusted(IPAddress ip)
        => IPAddress.IsLoopback(ip) || _trustedProxies.ContainsKey(ip);

    private static IPAddress Normalize(IPAddress ip)
        => ip.IsIPv4MappedToIPv6 ? ip.MapToIPv4() : ip;
}
