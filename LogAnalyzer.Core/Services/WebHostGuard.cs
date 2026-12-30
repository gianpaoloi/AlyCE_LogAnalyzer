using System.Net;
using System.Security.Cryptography;
using System.Text;

namespace LogAnalyzer.Services;

/// <summary>
/// Request checks for the loopback web host, which has no authentication: anyone who can open
/// a Blazor circuit can read any file the process can reach and use the saved AI/Grafana
/// credentials through the app. Binding to loopback keeps the network out, but not a web page
/// the user visits while the app runs:
/// <list type="bullet">
/// <item>DNS rebinding makes an attacker's domain resolve to 127.0.0.1 and become same-origin
/// with the host — refused by requiring a loopback <c>Host</c> header, in code, so a widened
/// <c>AllowedHosts</c> in configuration cannot undo it.</item>
/// <item>Cross-site WebSocket hijacking talks the SignalR protocol from a foreign origin,
/// WebSockets not being subject to the same-origin policy — refused by validating
/// <c>Origin</c>/<c>Sec-Fetch-Site</c> on every request, negotiate and upgrade included.</item>
/// <item>Other local users/processes can still connect to loopback — refused when the launcher
/// sets a per-launch access token (<c>ALYCE_ACCESS_TOKEN</c>), exchanged for a cookie on first
/// navigation. Without a token this residual risk is inherent to the no-auth design.</item>
/// </list>
/// Pure functions, in Core, so the rules are unit-tested rather than only exercised by a browser.
/// </summary>
public static class WebHostGuard
{
    /// <summary>Environment variable the launcher sets to a fresh random token per launch.</summary>
    public const string TokenEnvironmentVariable = "ALYCE_ACCESS_TOKEN";

    /// <summary>Query parameter the launcher's first navigation carries the token in.</summary>
    public const string TokenQueryParameter = "alyce_token";

    /// <summary>Cookie the token is exchanged for, so it does not stay in the address bar.</summary>
    public const string TokenCookieName = "alyce_access";

    /// <summary>
    /// True when the <c>Host</c> header names this machine's loopback: <c>localhost</c>, a
    /// 127.0.0.0/8 address, or <c>::1</c>, with or without a port. Anything else — above all a
    /// public domain name rebound to loopback — is refused.
    /// </summary>
    public static bool IsLoopbackHostHeader(string? hostHeader)
    {
        var host = HostOnly(hostHeader);
        if (host is null) return false;
        if (host.Equals("localhost", StringComparison.OrdinalIgnoreCase)) return true;
        return IPAddress.TryParse(host, out var address) && IPAddress.IsLoopback(address);
    }

    /// <summary>
    /// True when the request announces a foreign origin: <c>Sec-Fetch-Site: cross-site</c>, or an
    /// <c>Origin</c> whose host differs from the <c>Host</c> header. Requests with neither header
    /// (a typed address, a bookmark, curl) are not cross-site by this check; the host and token
    /// checks are what bound those.
    /// </summary>
    public static bool IsCrossSiteRequest(string? origin, string? secFetchSite, string? hostHeader)
    {
        if (string.Equals(secFetchSite?.Trim(), "cross-site", StringComparison.OrdinalIgnoreCase))
            return true;

        if (string.IsNullOrWhiteSpace(origin)) return false;
        if (!Uri.TryCreate(origin.Trim(), UriKind.Absolute, out var originUri)) return true;

        var host = HostOnly(hostHeader);
        return host is null || !originUri.Host.Equals(host, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Constant-time token comparison; an empty expected token never matches.</summary>
    public static bool TokenMatches(string? provided, string? expected)
    {
        if (string.IsNullOrEmpty(provided) || string.IsNullOrEmpty(expected)) return false;
        var a = Encoding.UTF8.GetBytes(provided);
        var b = Encoding.UTF8.GetBytes(expected);
        return a.Length == b.Length && CryptographicOperations.FixedTimeEquals(a, b);
    }

    /// <summary>The host part of a <c>Host</c> header value, port and IPv6 brackets removed.</summary>
    private static string? HostOnly(string? hostHeader)
    {
        var value = hostHeader?.Trim();
        if (string.IsNullOrEmpty(value)) return null;

        if (value.StartsWith('['))
        {
            var close = value.IndexOf(']');
            return close > 1 ? value[1..close] : null;
        }

        var colon = value.LastIndexOf(':');
        if (colon > 0 && int.TryParse(value[(colon + 1)..], out _))
            value = value[..colon];

        return value.Length > 0 ? value : null;
    }
}
