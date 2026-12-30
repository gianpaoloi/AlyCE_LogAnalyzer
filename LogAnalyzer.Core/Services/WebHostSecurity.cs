namespace LogAnalyzer.Services;

/// <summary>
/// The web host's declared security posture: response headers and the resource limits of the
/// Blazor/SignalR surface. Kept in Core as plain values so the rules are unit-tested; the host
/// only applies them.
/// </summary>
public static class WebHostSecurity
{
    /// <summary>
    /// Content Security Policy compatible with Blazor Server and Radzen:
    /// <list type="bullet">
    /// <item><c>script-src 'self'</c> — every script is a file the host serves
    /// (<c>blazor.web.js</c>, Radzen, <c>download.js</c>); no inline script, no eval.</item>
    /// <item><c>style-src 'self' 'unsafe-inline'</c> — components and Radzen set inline
    /// <c>style</c> attributes everywhere, and skins apply CSS variables at runtime.</item>
    /// <item><c>img-src 'self' data: blob: https:</c> — the logo, generated downloads, and
    /// remote images in rendered Markdown READMEs over HTTPS.</item>
    /// <item><c>connect-src 'self'</c> — the SignalR circuit talks to this origin only.</item>
    /// <item><c>frame-ancestors 'none'</c>, <c>object-src 'none'</c>, <c>base-uri 'self'</c>,
    /// <c>form-action 'self'</c> — the app is never framed, embeds nothing, and its forms and
    /// base address cannot be repointed by injected markup.</item>
    /// </list>
    /// </summary>
    public const string ContentSecurityPolicy =
        "default-src 'self'; " +
        "script-src 'self'; " +
        "style-src 'self' 'unsafe-inline'; " +
        "img-src 'self' data: blob: https:; " +
        "font-src 'self' data:; " +
        "connect-src 'self'; " +
        "object-src 'none'; " +
        "base-uri 'self'; " +
        "form-action 'self'; " +
        "frame-ancestors 'none'";

    /// <summary>Headers sent on every response, errors included.</summary>
    public static readonly IReadOnlyDictionary<string, string> Headers =
        new Dictionary<string, string>
        {
            ["Content-Security-Policy"] = ContentSecurityPolicy,
            ["X-Content-Type-Options"] = "nosniff",
            ["Referrer-Policy"] = "no-referrer",
            // Fallback for browsers without frame-ancestors; the CSP above is the real rule.
            ["X-Frame-Options"] = "DENY",
            ["Cross-Origin-Opener-Policy"] = "same-origin",
            ["Cross-Origin-Resource-Policy"] = "same-origin",
        };

    /// <summary>
    /// Largest SignalR message the hub accepts. Generous for the real uses — a pasted log
    /// excerpt and the chunked <c>InputFile</c> uploads — and well below the previous 10 MB,
    /// so a client cannot make the process buffer unbounded payloads circuit after circuit.
    /// </summary>
    public const long MaxSignalRMessageBytes = 4L * 1024 * 1024;

    /// <summary>
    /// Concurrent Blazor circuits. This is a single-user local app: a few tabs and a reconnect
    /// or two are legitimate, dozens of circuits each holding a dataset are not.
    /// </summary>
    public const int MaxConcurrentCircuits = 32;

    /// <summary>Disconnected circuits kept for reconnection (the framework default is 100).</summary>
    public const int MaxRetainedDisconnectedCircuits = 10;

    /// <summary>How long a disconnected circuit is kept before its state is dropped.</summary>
    public static readonly TimeSpan DisconnectedCircuitRetention = TimeSpan.FromMinutes(3);
}

/// <summary>
/// Counts live Blazor circuits and refuses new ones past a generous ceiling. Each circuit holds
/// its own dataset, watcher and listener, so the count is the memory bound that matters.
/// </summary>
public sealed class CircuitLimiter
{
    private readonly int _max;
    private int _live;

    public CircuitLimiter(int max = WebHostSecurity.MaxConcurrentCircuits)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(max, 1);
        _max = max;
    }

    /// <summary>Circuits currently admitted.</summary>
    public int Live => Volatile.Read(ref _live);

    /// <summary>Admits one circuit, or returns false when the ceiling is already reached.</summary>
    public bool TryAcquire()
    {
        while (true)
        {
            var live = Volatile.Read(ref _live);
            if (live >= _max) return false;
            if (Interlocked.CompareExchange(ref _live, live + 1, live) == live) return true;
        }
    }

    /// <summary>Releases one admitted circuit. Extra releases are ignored, never negative.</summary>
    public void Release()
    {
        while (true)
        {
            var live = Volatile.Read(ref _live);
            if (live <= 0) return;
            if (Interlocked.CompareExchange(ref _live, live - 1, live) == live) return;
        }
    }
}
