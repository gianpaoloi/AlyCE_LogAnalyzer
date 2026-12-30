using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace LogAnalyzer.Services;

/// <summary>
/// What to ask Loki for: the stream labels to match and the relative time window ending now.
/// Empty labels are left out of the query, so at least one must be set.
/// </summary>
public sealed record LokiQuery(
    string BaseUrl,
    string DatasourceUid,
    string Team,
    string ServiceName,
    string Environment,
    TimeSpan Window,
    DateTimeOffset? Start = null,
    DateTimeOffset? End = null,
    IReadOnlyList<LokiFieldMatch>? Fields = null,
    IReadOnlyList<LokiLineFilter>? LineFilters = null)
{
    /// <summary>Short name shown as the source of the loaded entries.</summary>
    public string Label
    {
        get
        {
            var parts = new[] { Team, ServiceName, Environment }
                .Where(p => !string.IsNullOrWhiteSpace(p))
                .Select(p => p.Trim());
            return "Grafana " + string.Join(" · ", parts);
        }
    }
}

/// <summary>
/// A filter on a parsed field, applied after the stream selector: <c>detected_level="error"</c> or
/// <c>cid="axoteam"</c>. Taken from the Explore link's level and field pickers.
/// </summary>
public sealed record LokiFieldMatch(string Name, string Value);

/// <summary>
/// A line filter: the log line must contain <see cref="Text"/> (in any case when asked). When
/// <see cref="Exclude"/> is set the line must not contain it, as with Grafana's "!=" line filter.
/// </summary>
public sealed record LokiLineFilter(string Text, bool CaseInsensitive = false, bool Exclude = false);

/// <summary>A Loki datasource the token can see: its uid (used in the proxy URL) and display name.</summary>
public sealed record LokiDatasource(string Uid, string Name);

/// <summary>
/// How the app proves who it is to Grafana. Either a service account token (sent as a Bearer header),
/// or the <c>grafana_session</c> cookie of a browser session that is already signed in through SSO.
/// </summary>
public sealed record GrafanaCredential(string? Token = null, string? SessionCookie = null)
{
    private const string CookieName = "grafana_session";

    public bool IsEmpty => string.IsNullOrWhiteSpace(Token) && string.IsNullOrWhiteSpace(SessionCookie);

    public void Apply(HttpRequestMessage request)
    {
        if (!string.IsNullOrWhiteSpace(Token))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Token.Trim());
            return;
        }

        if (!string.IsNullOrWhiteSpace(SessionCookie))
        {
            // Accept the bare value or the whole "grafana_session=..." pair, as copied from the browser.
            var value = SessionCookie.Trim();
            if (value.StartsWith(CookieName + "=", StringComparison.OrdinalIgnoreCase))
                value = value[(CookieName.Length + 1)..];
            request.Headers.Add("Cookie", $"{CookieName}={value}");
        }
    }
}

/// <summary>The dialog's result: what to query and how to authenticate the query.</summary>
public sealed record GrafanaImportRequest(LokiQuery Query, GrafanaCredential Credential);

/// <summary>
/// Downloads log lines from a Grafana Cloud Loki datasource through Grafana's datasource proxy, so the
/// request is authorised by a Grafana service account token (SSO sign-in alone gives no API access).
/// The lines are written in time order as JSON lines, ready for <see cref="LogParser"/>.
/// </summary>
public sealed class GrafanaLokiClient : IDisposable
{
    /// <summary>Loki's default per-request line cap (max_entries_limit_per_query).</summary>
    public const int PageSize = 5000;

    /// <summary>
    /// Credentials are only sent over HTTPS, except for loopback HTTP used by a local Grafana dev instance.
    /// </summary>
    public static bool IsAllowedAddress(Uri uri)
    {
        if (uri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)) return true;
        if (!uri.Scheme.Equals(Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)) return false;

        if (uri.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase)) return true;
        return IPAddress.TryParse(uri.Host, out var address) && IPAddress.IsLoopback(address);
    }

    /// <summary>
    /// The origin (scheme://host[:port]) of an address, or null when it is not an absolute web
    /// address. Userinfo is never part of it: an origin is compared and shown, and
    /// <c>user:password@</c> must not ride along into either.
    /// </summary>
    public static string? OriginOf(string? address)
    {
        if (!Uri.TryCreate(address?.Trim(), UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
            return null;
        var host = uri.HostNameType == UriHostNameType.IPv6 ? $"[{uri.Host}]" : uri.Host;
        return uri.IsDefaultPort ? $"{uri.Scheme}://{host}" : $"{uri.Scheme}://{host}:{uri.Port}";
    }

    /// <summary>
    /// True when both addresses share one origin. A saved credential belongs to the origin it was
    /// saved for: sending it to a different origin — for example one a pasted Explore link brought
    /// in — would hand the token or session cookie to whoever runs that host.
    /// </summary>
    public static bool SameOrigin(string? first, string? second)
    {
        var a = OriginOf(first);
        var b = OriginOf(second);
        return a is not null && b is not null && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Safety stop for a runaway query. Lines go to a temp file as they arrive, so this is not a memory
    /// limit; the parser then reads the file like any large <c>.log</c>.
    /// </summary>
    public const int MaxLines = 5_000_000;

    /// <summary>
    /// Ceiling on one page's JSON body. A full page is <see cref="PageSize"/> lines, so this allows
    /// roughly 13 KB per line on average — far past a real log line — while a hostile or broken server
    /// cannot make the client buffer an unbounded document before the line cap ever gets a say.
    /// </summary>
    public const long MaxPageBytes = 64L * 1024 * 1024;

    /// <summary>
    /// Ceiling on the JSON received over a whole download, all pages together. Sized to
    /// <see cref="MaxLines"/> at a generous average line size; past it the query is refused with an
    /// error rather than paging (and writing) forever.
    /// </summary>
    public const long MaxTotalBytes = 2L * 1024 * 1024 * 1024;

    /// <summary>
    /// Ceiling on one log line, the same 8 MB the file path allows (<c>Utf8LineReader</c>). A longer
    /// line refuses the download instead of being kept whole in memory.
    /// </summary>
    public const int MaxLineChars = 8 * 1024 * 1024;

    /// <summary>
    /// Ceiling on the wall-clock time of one download. The per-request timeout alone does not bound
    /// paging: a server answering every page just inside it could keep the import busy indefinitely.
    /// </summary>
    public static readonly TimeSpan MaxDownloadDuration = TimeSpan.FromMinutes(30);

    /// <summary>Outcome of a download: how many lines were written.</summary>
    public readonly record struct Result(int Written);

    private readonly HttpClient _http;
    private readonly long _maxPageBytes;
    private readonly long _maxTotalBytes;
    private readonly TimeSpan _maxDuration;
    private long _bytesReceived;
    private long _downloadBaseline;

    /// <summary>
    /// Bytes of response body read from Grafana so far, across all pages. These are the bytes of the JSON
    /// that the proxy sends, so a compressed transfer counts once it is decompressed.
    /// </summary>
    public long BytesReceived => Interlocked.Read(ref _bytesReceived);

    /// <param name="handler">Test seam, like <c>UpdateChecker</c>. Null uses the default network stack.</param>
    public GrafanaLokiClient(HttpMessageHandler? handler = null)
        : this(handler, MaxPageBytes, MaxTotalBytes, MaxDownloadDuration)
    {
    }

    /// <summary>Test seam: the same client with ceilings small enough for a test to reach.</summary>
    internal GrafanaLokiClient(HttpMessageHandler? handler, long maxPageBytes, long maxTotalBytes,
                               TimeSpan maxDuration)
    {
        _http = handler is null
            ? new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
            : new HttpClient(handler, disposeHandler: false);
        _http.Timeout = TimeSpan.FromMinutes(5);
        _maxPageBytes = maxPageBytes;
        _maxTotalBytes = maxTotalBytes;
        _maxDuration = maxDuration;
    }

    /// <summary>
    /// Builds the LogQL stream selector, e.g. <c>{team="tse", service_name="webapi-fin", environment="dev"}</c>.
    /// Values are escaped so a quote or backslash cannot change the query.
    /// </summary>
    /// <exception cref="ArgumentException">No label has a value.</exception>
    public static string BuildSelector(LokiQuery query)
    {
        var matchers = new List<string>(3);
        AddMatcher(matchers, "team", query.Team);
        AddMatcher(matchers, "service_name", query.ServiceName);
        AddMatcher(matchers, "environment", query.Environment);

        if (matchers.Count == 0)
            throw new ArgumentException("Enter at least one of team, service name or environment.");

        return "{" + string.Join(", ", matchers) + "}";
    }

    private static void AddMatcher(List<string> matchers, string label, string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return;
        matchers.Add($"{label}=\"{EscapeLogQl(value.Trim())}\"");
    }

    /// <summary>
    /// The full LogQL: the stream selector, then the line filters, then the field filters. Field filters
    /// need <c>| json</c> first, because fields such as cid are inside the JSON line.
    /// </summary>
    public static string BuildQuery(LokiQuery query)
    {
        var logql = new StringBuilder(BuildSelector(query));
        foreach (var filter in query.LineFilters ?? Array.Empty<LokiLineFilter>())
        {
            var text = filter.CaseInsensitive ? "(?i)" + Regex.Escape(filter.Text) : filter.Text;
            var op = (filter.Exclude, filter.CaseInsensitive) switch
            {
                (false, false) => " |= \"",
                (false, true) => " |~ \"",
                (true, false) => " != \"",
                (true, true) => " !~ \"",
            };
            logql.Append(op).Append(EscapeLogQl(text)).Append('"');
        }

        if (query.Fields is { Count: > 0 } fields)
        {
            logql.Append(" | json");
            foreach (var field in fields)
            {
                if (!IsLabelName(field.Name))
                    throw new ArgumentException($"'{field.Name}' is not a valid field name.");
                logql.Append($" | {field.Name}=\"{EscapeLogQl(field.Value)}\"");
            }
        }

        return logql.ToString();
    }

    private static string EscapeLogQl(string value) => value.Replace("\\", "\\\\").Replace("\"", "\\\"");

    private static readonly Regex LabelNamePattern = new(@"^[A-Za-z_][A-Za-z0-9_]*$");

    /// <summary>True for a name Loki accepts as a label or field (letters, digits, underscore; no leading digit).</summary>
    public static bool IsLabelName(string name) => LabelNamePattern.IsMatch(name);

    /// <summary>
    /// Writes every line the query matches in <paramref name="query"/>'s window, oldest first, to
    /// <paramref name="output"/>. Pages forward from the window start; each page after the first
    /// starts at the newest timestamp of the previous one (Loki's start is inclusive), so the lines
    /// that share that timestamp are read again and skipped by content.
    /// </summary>
    /// <exception cref="InvalidDataException">
    /// Grafana refused the request, the response is not a Loki result, or the window is too large.
    /// </exception>
    public async Task<Result> DownloadAsync(LokiQuery query, GrafanaCredential credential, Stream output,
                                            DateTimeOffset now, CancellationToken ct,
                                            Action<int>? onPage = null,
                                            Func<IReadOnlyList<string>, Task>? onLines = null)
    {
        if (!Uri.TryCreate(query.BaseUrl.Trim(), UriKind.Absolute, out var baseUri) ||
            !IsAllowedAddress(baseUri))
        {
            throw new ArgumentException("Grafana must use HTTPS, or HTTP only on localhost.");
        }

        var logql = BuildQuery(query);
        // An absolute range (from a link) is used as given; otherwise the window ends now.
        var endNs = ToUnixNanoseconds(query.End ?? now);
        var cursorNs = ToUnixNanoseconds(query.Start ?? (now - query.Window));
        var url = $"{query.BaseUrl.TrimEnd('/')}/api/datasources/proxy/uid/" +
                  $"{Uri.EscapeDataString(query.DatasourceUid)}/loki/api/v1/query_range";

        // The total ceiling is per download, not per client: a reused client starts each
        // download with the full budget again.
        _downloadBaseline = BytesReceived;
        var written = 0;
        var boundaryNs = long.MinValue;
        var boundaryLines = new HashSet<string>(StringComparer.Ordinal);

        await using var writer = new StreamWriter(output, new UTF8Encoding(false), bufferSize: 64 * 1024, leaveOpen: true)
        {
            NewLine = "\n",
        };

        // One deadline for the whole download, paging included. The caller's token still wins: a
        // user cancel stays a cancel, only the deadline is reported as the refusal it is.
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(_maxDuration);
        var token = deadline.Token;

        try
        {
            while (true)
            {
                var page = await FetchPageAsync(url, logql, credential, cursorNs, endNs, token);
                if (page.Count == 0) break;

                page.Sort((a, b) => a.Ns.CompareTo(b.Ns));

                var writtenBefore = written;
                var fresh = new List<string>(page.Count);
                foreach (var (ns, line) in page)
                {
                    if (ns == boundaryNs && boundaryLines.Contains(line)) continue;

                    // A raw line break would split one record in two, as in GrafanaExport.
                    var clean = line.Replace('\r', ' ').Replace('\n', ' ');
                    await writer.WriteLineAsync(clean.AsMemory(), token);
                    fresh.Add(clean);
                    written++;
                    if (written > MaxLines)
                        throw new InvalidDataException(
                            $"More than {MaxLines:N0} lines match. Narrow the time range or add a label.");
                }

                // The lines of this page go to the caller now, in time order, so they can be shown while the rest downloads.
                if (onLines is not null && fresh.Count > 0) await onLines(fresh);
                onPage?.Invoke(written);

                // A short page means the window is exhausted.
                if (page.Count < PageSize) break;

                var newestNs = page[^1].Ns;
                if (newestNs >= endNs) break;

                if (written == writtenBefore)
                    throw new InvalidDataException(
                        $"Grafana returned more than {PageSize:N0} lines with the same timestamp. Narrow the query.");

                boundaryNs = newestNs;
                boundaryLines = page.Where(e => e.Ns == newestNs).Select(e => e.Line).ToHashSet(StringComparer.Ordinal);
                cursorNs = newestNs;
            }

            await writer.FlushAsync(token);
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested && !ct.IsCancellationRequested)
        {
            throw new InvalidDataException(
                $"The Grafana download did not finish within {_maxDuration.TotalMinutes:0} minutes " +
                "and was stopped. Narrow the time range or add a label.");
        }

        return new Result(written);
    }

    private async Task<List<(long Ns, string Line)>> FetchPageAsync(
        string url, string logql, GrafanaCredential credential, long startNs, long endNs, CancellationToken ct)
    {
        var requestUri = url +
            $"?query={Uri.EscapeDataString(logql)}&start={startNs}&end={endNs}" +
            $"&limit={PageSize}&direction=forward";

        using var request = new HttpRequestMessage(HttpMethod.Get, requestUri);
        credential.Apply(request);

        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!response.IsSuccessStatusCode)
        {
            var body = await ByteCaps.ReadSnippetAsync(response.Content, 64 * 1024, ct);
            throw new InvalidDataException(DescribeFailure(response.StatusCode, body, credential));
        }

        // The page is parsed from a capped stream: whichever ceiling is nearer — this page's or the
        // whole download's remainder — is the one that refuses the read, with its own message.
        var remaining = _maxTotalBytes - (BytesReceived - _downloadBaseline);
        var pageCap = Math.Min(_maxPageBytes, remaining);
        await using var capped = new CappedReadStream(
            await response.Content.ReadAsStreamAsync(ct), pageCap,
            remaining < _maxPageBytes
                ? "The Grafana download (all pages together)"
                : "One page of the Grafana answer",
            n => Interlocked.Add(ref _bytesReceived, n));
        using var doc = await JsonDocument.ParseAsync(capped, cancellationToken: ct);
        return ReadEntries(doc.RootElement);
    }

    /// <summary>Reads <c>data.result[].values[]</c>, where each value is <c>[nanoseconds, line]</c>.</summary>
    private static List<(long Ns, string Line)> ReadEntries(JsonElement root)
    {
        if (!root.TryGetProperty("status", out var status) || status.GetString() != "success" ||
            !root.TryGetProperty("data", out var data) ||
            !data.TryGetProperty("result", out var streams) || streams.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidDataException("Grafana answered, but not with a Loki log result.");
        }

        var entries = new List<(long Ns, string Line)>();
        foreach (var stream in streams.EnumerateArray())
        {
            if (!stream.TryGetProperty("values", out var values) || values.ValueKind != JsonValueKind.Array)
                continue;

            foreach (var value in values.EnumerateArray())
            {
                if (value.ValueKind != JsonValueKind.Array || value.GetArrayLength() < 2) continue;
                var ts = value[0].GetString();
                var line = value[1].GetString();
                if (ts is null || line is null || !long.TryParse(ts, out var ns)) continue;

                // The limit parameter is a request, not a promise: a server that answers with more
                // than a page, or with a line past the file path's ceiling, is refused outright
                // rather than trimmed, so nothing is silently missing from the result.
                if (line.Length > MaxLineChars)
                    throw new InvalidDataException(
                        $"Grafana returned a log line longer than {MaxLineChars / (1024 * 1024)} MB, " +
                        "which this app does not load. Narrow the query.");
                entries.Add((ns, line));
                if (entries.Count > PageSize)
                    throw new InvalidDataException(
                        $"Grafana returned more than {PageSize:N0} lines in one page, over the limit " +
                        "that was asked for, so the answer was refused.");
            }
        }

        return entries;
    }

    /// <summary>
    /// Lists the Loki datasources the token can see (<c>GET /api/datasources</c>), so the uid does not
    /// have to be copied by hand from an Explore link.
    /// </summary>
    public async Task<IReadOnlyList<LokiDatasource>> ListLokiDatasourcesAsync(
        string baseUrl, GrafanaCredential credential, CancellationToken ct)
    {
        if (!Uri.TryCreate(baseUrl.Trim(), UriKind.Absolute, out var baseUri) ||
            !IsAllowedAddress(baseUri))
        {
            throw new ArgumentException("Grafana must use HTTPS, or HTTP only on localhost.");
        }

        using var request = new HttpRequestMessage(HttpMethod.Get, $"{baseUrl.TrimEnd('/')}/api/datasources");
        credential.Apply(request);

        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!response.IsSuccessStatusCode)
        {
            var body = await ByteCaps.ReadSnippetAsync(response.Content, 64 * 1024, ct);
            throw new InvalidDataException(DescribeFailure(response.StatusCode, body, credential));
        }

        await using var stream = new CappedReadStream(
            await response.Content.ReadAsStreamAsync(ct), 16L * 1024 * 1024, "The Grafana datasource list");
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
        if (doc.RootElement.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("Grafana answered, but not with a datasource list.");

        var found = new List<LokiDatasource>();
        foreach (var ds in doc.RootElement.EnumerateArray())
        {
            if (!ds.TryGetProperty("type", out var type) || type.GetString() != "loki") continue;
            if (!ds.TryGetProperty("uid", out var uidValue) || uidValue.GetString() is not { Length: > 0 } uid) continue;

            var name = ds.TryGetProperty("name", out var nameValue) ? nameValue.GetString() : null;
            found.Add(new LokiDatasource(uid, string.IsNullOrWhiteSpace(name) ? uid : name));
        }

        return found;
    }

    private static string DescribeFailure(HttpStatusCode code, string body, GrafanaCredential credential)
    {
        var snippet = body.Length > 300 ? body[..300] + "…" : body;
        var usingToken = !string.IsNullOrWhiteSpace(credential.Token);
        return code switch
        {
            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden when usingToken =>
                $"Grafana rejected the service account token (HTTP {(int)code}). Check that it was copied in full " +
                "and that its service account has at least Viewer access.",
            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden =>
                $"Grafana did not accept the grafana_session cookie (HTTP {(int)code}). It may have expired or been " +
                "copied incorrectly: sign in to Grafana in the browser again, copy the grafana_session value " +
                "again, and paste it into Sign-in.",
            HttpStatusCode.NotFound =>
                "Grafana could not find that Loki datasource (HTTP 404). Check the datasource uid.",
            _ => $"Grafana returned HTTP {(int)code}: {snippet.Trim()}",
        };
    }

    private static long ToUnixNanoseconds(DateTimeOffset time) => time.ToUnixTimeMilliseconds() * 1_000_000L;

    public void Dispose() => _http.Dispose();
}

