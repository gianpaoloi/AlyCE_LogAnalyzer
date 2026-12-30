using LogAnalyzer.Services;
using Xunit;

namespace LogAnalyzer.Tests;

/// <summary>
/// The loopback web host has no authentication, so these checks are what keep a visited web
/// page (DNS rebinding, cross-site WebSocket) and other local users out of it.
/// </summary>
public class WebHostGuardTests
{
    [Theory]
    [InlineData("localhost", true)]
    [InlineData("localhost:5000", true)]
    [InlineData("127.0.0.1", true)]
    [InlineData("127.0.0.1:5000", true)]
    [InlineData("127.1.2.3:5000", true)]
    [InlineData("[::1]", true)]
    [InlineData("[::1]:5000", true)]
    // A rebound public domain is the attack: its Host header is the domain, not loopback.
    [InlineData("evil.example", false)]
    [InlineData("evil.example:5000", false)]
    [InlineData("192.168.1.10:5000", false)]
    [InlineData("0.0.0.0:5000", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Only_loopback_host_headers_are_accepted(string? host, bool expected)
    {
        Assert.Equal(expected, WebHostGuard.IsLoopbackHostHeader(host));
    }

    [Theory]
    // Same-origin navigation and hub traffic.
    [InlineData("http://127.0.0.1:5000", "same-origin", "127.0.0.1:5000", false)]
    [InlineData(null, "none", "127.0.0.1:5000", false)]
    [InlineData(null, null, "localhost:5000", false)]
    // A foreign page opening the Blazor hub, or fetching negotiate.
    [InlineData("https://evil.example", "cross-site", "127.0.0.1:5000", true)]
    [InlineData("https://evil.example", null, "127.0.0.1:5000", true)]
    [InlineData(null, "cross-site", "127.0.0.1:5000", true)]
    [InlineData("not a url", null, "127.0.0.1:5000", true)]
    public void Cross_site_requests_are_refused(
        string? origin, string? secFetchSite, string? host, bool expected)
    {
        Assert.Equal(expected, WebHostGuard.IsCrossSiteRequest(origin, secFetchSite, host));
    }

    [Theory]
    [InlineData("abc123", "abc123", true)]
    [InlineData("abc124", "abc123", false)]
    [InlineData("abc12", "abc123", false)]
    [InlineData("", "abc123", false)]
    [InlineData(null, "abc123", false)]
    [InlineData("abc123", null, false)]
    [InlineData("abc123", "", false)]
    public void Token_must_match_exactly(string? provided, string? expected, bool matches)
    {
        Assert.Equal(matches, WebHostGuard.TokenMatches(provided, expected));
    }
}
