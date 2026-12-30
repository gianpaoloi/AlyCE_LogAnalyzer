using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

namespace LogAnalyzer.Services.Updates;

/// <summary>
/// Asks GitHub whether a newer release than the running build has been published.
/// <para>
/// Registered as a singleton so the answer is fetched once and shared: the sidebar asks on every
/// page, and every navigation would otherwise be a network request. Unauthenticated GitHub API calls
/// are rate limited to 60 per hour per IP address, which a busy afternoon of restarts could reach.
/// </para>
/// <para>
/// Nothing here throws for an unreachable or unhelpful GitHub. The check is a convenience in a log
/// viewer; a corporate proxy, an offline laptop or a rate-limit response must all end as a quiet
/// <see cref="UpdateStatus.Failed"/> that the UI simply does not show.
/// </para>
/// </summary>
public sealed class UpdateChecker : IDisposable
{
    /// <summary>
    /// The API version header GitHub asks clients to pin, so a future breaking change to the release
    /// payload does not silently change what this parses.
    /// </summary>
    private const string ApiVersion = "2022-11-28";

    /// <summary>
    /// Ceiling on GitHub's release answer. A release payload with its assets is tens of KB; this
    /// is far past that and only refuses a body that cannot be a release description.
    /// </summary>
    public const long MaxResponseBytes = 2L * 1024 * 1024;

    private UpdateOptions _options;
    private readonly UpdateOptions _defaults;
    private readonly Storage.AppDatabase? _db;
    private readonly HttpClient _http;
    private readonly ReleaseVersion? _current;
    private readonly string _currentText;

    private const string StoredKey = "updates.options";

    // One check at a time, and the result reused until it goes stale. A gate rather than a lock
    // because the work inside is asynchronous.
    private readonly SemaphoreSlim _gate = new(1, 1);
    private UpdateCheckResult? _last;
    private DateTimeOffset _nextCheckAfter = DateTimeOffset.MinValue;

    /// <param name="options">Settings; the defaults are what the app ships with.</param>
    /// <param name="handler">
    /// Test seam. Left null in the app so the client owns a normal handler.
    /// </param>
    /// <param name="currentVersion">
    /// The version to compare against, defaulting to the running build's. Also a test seam: without
    /// it, a test's expectations would depend on the version of whatever assembly runs it.
    /// </param>
    /// <param name="db">Where the settings edited in the app are kept; they win over <paramref name="options"/>. Null keeps none.</param>
    public UpdateChecker(UpdateOptions? options = null,
                         HttpMessageHandler? handler = null,
                         string? currentVersion = null,
                         Storage.AppDatabase? db = null)
    {
        _defaults = options ?? new UpdateOptions();
        _db = db;
        _options = LoadStored() ?? _defaults;
        if (db is not null)
            db.Replaced += () =>
            {
                _options = LoadStored() ?? _defaults;
                _nextCheckAfter = DateTimeOffset.MinValue;
            };
        _currentText = currentVersion ?? AppVersion.Display;
        _current = ReleaseVersion.TryParse(_currentText, out var parsed) ? parsed : null;

        // disposeHandler: false for an injected handler — the caller that supplied it owns it.
        _http = handler is null ? new HttpClient() : new HttpClient(handler, disposeHandler: false);
        _http.Timeout = _options.Timeout;

        // GitHub rejects requests without a User-Agent, and answers with the documented media type
        // only when asked for it.
        _http.DefaultRequestHeaders.UserAgent.Add(
            new ProductInfoHeaderValue("AlyCE-LogAnalyzer", UserAgentVersion(_currentText)));
        _http.DefaultRequestHeaders.Accept.Add(
            new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        _http.DefaultRequestHeaders.Add("X-GitHub-Api-Version", ApiVersion);
    }

    /// <summary>The settings in force, so the UI can link to the right repository.</summary>
    public UpdateOptions Options => _options;

    /// <summary>The settings from configuration, which "reset" returns to.</summary>
    public UpdateOptions Defaults => _defaults;

    /// <summary>Raised after <see cref="Configure"/>.</summary>
    public event Action? OptionsChanged;

    private sealed record Stored(bool Enabled, string? Repository, double CheckIntervalHours);

    private UpdateOptions? LoadStored()
    {
        try
        {
            if (_db?.GetMeta(StoredKey) is { Length: > 0 } json
                && System.Text.Json.JsonSerializer.Deserialize<Stored>(json) is { } s)
                return _defaults with
                {
                    Enabled = s.Enabled,
                    Repository = IsValidRepository(s.Repository) ? s.Repository!.Trim() : _defaults.Repository,
                    CheckInterval = s.CheckIntervalHours > 0 ? TimeSpan.FromHours(Math.Min(s.CheckIntervalHours, 24 * 30)) : _defaults.CheckInterval,
                };
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or Microsoft.Data.Sqlite.SqliteException)
        {
            // An unreadable stored value must not stop the app: use the configured settings.
        }

        return null;
    }

    /// <summary>True for an <c>owner/name</c> repository, the only form the releases URL is built from.</summary>
    public static bool IsValidRepository(string? value) =>
        value is not null && System.Text.RegularExpressions.Regex.IsMatch(value.Trim(), @"^[A-Za-z0-9._-]+/[A-Za-z0-9._-]+$");

    /// <summary>
    /// Applies and stores new settings (switch, repository, hours between checks). The next call to
    /// <see cref="CheckAsync"/> goes to the network again. The request timeout is not editable.
    /// </summary>
    /// <exception cref="ArgumentException">The repository is not of the form owner/name.</exception>
    public void Configure(bool enabled, string repository, double checkIntervalHours)
    {
        if (!IsValidRepository(repository))
            throw new ArgumentException("The repository must be written as owner/name.", nameof(repository));

        var hours = Math.Clamp(checkIntervalHours, 1.0 / 60, 24 * 30);
        _db?.SetMeta(StoredKey, System.Text.Json.JsonSerializer.Serialize(new Stored(enabled, repository.Trim(), hours)));
        _options = _defaults with { Enabled = enabled, Repository = repository.Trim(), CheckInterval = TimeSpan.FromHours(hours) };
        _nextCheckAfter = DateTimeOffset.MinValue;
        OptionsChanged?.Invoke();
    }

    /// <summary>Goes back to the configured settings.</summary>
    public void ResetOptions() =>
        Configure(_defaults.Enabled, _defaults.Repository, _defaults.CheckInterval.TotalHours);

    /// <summary>The running build's version as displayed, even when it could not be parsed.</summary>
    public string CurrentVersion => _currentText;

    /// <summary>
    /// The most recent result, without triggering a check. Null until one has run — which is what
    /// lets a component render immediately and fill the answer in afterwards.
    /// </summary>
    public UpdateCheckResult? Last => _last;

    /// <summary>
    /// Returns what GitHub last said, checking first if the answer is stale or absent.
    /// </summary>
    /// <param name="force">
    /// Ignore the cached answer and go to the network — what the "Check now" button passes.
    /// </param>
    public async Task<UpdateCheckResult> CheckAsync(bool force = false,
                                                    CancellationToken cancellationToken = default)
    {
        if (!_options.Enabled) return _last = UpdateCheckResult.Disabled;

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!force && _last is not null && DateTimeOffset.UtcNow < _nextCheckAfter) return _last;

            var result = await FetchAsync(cancellationToken).ConfigureAwait(false);

            // A failure is retried sooner than a success is refreshed: a laptop that was offline at
            // startup should not stay uninformed for the rest of the day.
            _nextCheckAfter = DateTimeOffset.UtcNow + (result.Status == UpdateStatus.Failed
                ? _options.RetryInterval
                : _options.CheckInterval);

            return _last = result;
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<UpdateCheckResult> FetchAsync(CancellationToken cancellationToken)
    {
        if (_current is null)
        {
            // No point asking: whatever comes back could not be compared with this build.
            return new UpdateCheckResult(UpdateStatus.Failed, null,
                $"This build reports its version as '{_currentText}', which cannot be compared with a release tag.");
        }

        var url = $"https://api.github.com/repos/{_options.Repository}/releases/latest";

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            using var response = await _http.SendAsync(
                request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                return new UpdateCheckResult(UpdateStatus.Failed, null, Describe(response.StatusCode));

            var json = await ByteCaps.ReadStringCappedAsync(
                response.Content, MaxResponseBytes, "GitHub's release answer", cancellationToken)
                .ConfigureAwait(false);
            var release = GitHubReleaseParser.Parse(json);

            if (release is null)
                return new UpdateCheckResult(UpdateStatus.Failed, null,
                    "GitHub's reply did not contain a release with a version tag.");

            release = release with { Repository = _options.Repository };
            return release.Version.IsNewerThan(_current)
                ? new UpdateCheckResult(UpdateStatus.UpdateAvailable, release)
                : new UpdateCheckResult(UpdateStatus.UpToDate, release);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // The caller gave up (page navigated away); that is not a failed check.
            throw;
        }
        catch (OperationCanceledException)
        {
            // HttpClient reports its own timeout as a cancellation with no token requested.
            return new UpdateCheckResult(UpdateStatus.Failed, null,
                $"GitHub did not answer within {_options.Timeout.TotalSeconds:0} seconds.");
        }
        catch (HttpRequestException ex)
        {
            return new UpdateCheckResult(UpdateStatus.Failed, null, $"Could not reach GitHub: {ex.Message}");
        }
        catch (JsonException)
        {
            return new UpdateCheckResult(UpdateStatus.Failed, null, "GitHub's reply could not be read.");
        }
        catch (InvalidDataException ex)
        {
            // The byte ceiling above: reported like any other unhelpful answer, never thrown.
            return new UpdateCheckResult(UpdateStatus.Failed, null, ex.Message);
        }
    }

    private string Describe(HttpStatusCode status) => status switch
    {
        HttpStatusCode.NotFound =>
            $"{_options.Repository} has no published release yet.",
        // GitHub answers an exhausted unauthenticated quota with 403, not 429.
        HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests =>
            "GitHub's rate limit for anonymous requests has been reached; the check will run again later.",
        _ => $"GitHub answered {(int)status} {status}.",
    };

    /// <summary>
    /// Keeps only the characters valid in a User-Agent version token — the running version can be
    /// "unknown", or carry a suffix, and an invalid token would throw while building the client.
    /// </summary>
    private static string UserAgentVersion(string version)
    {
        var cleaned = new string(version.Where(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-').ToArray());
        return cleaned.Length > 0 ? cleaned : "unknown";
    }

    public void Dispose()
    {
        // Safe even for an injected handler: the client was built with disposeHandler: false.
        _http.Dispose();
        _gate.Dispose();
    }
}
