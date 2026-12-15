namespace LogAnalyzer.Services.Ai;

/// <summary>
/// The tokens and requests used through one saved provider. A request whose provider reported no token counts
/// is counted in <see cref="Requests"/> but not in <see cref="ReportedRequests"/>, so the totals are never guessed.
/// </summary>
public sealed record AiUsage(int Requests, int ReportedRequests, long InputTokens, long OutputTokens, DateTime? LastUsedUtc)
{
    public static readonly AiUsage None = new(0, 0, 0, 0, null);

    /// <summary>The totals with one more answer added.</summary>
    public AiUsage Add(AiResponse response, DateTime nowUtc)
    {
        var reported = response.InputTokens is not null || response.OutputTokens is not null;
        return new AiUsage(
            Requests + 1,
            ReportedRequests + (reported ? 1 : 0),
            InputTokens + (response.InputTokens ?? 0),
            OutputTokens + (response.OutputTokens ?? 0),
            nowUtc);
    }
}

/// <summary>One provider's usage totals.</summary>
public sealed record AiUsageEntry(string Id, AiUsage Usage);

/// <summary>
/// One answer, as the usage dashboard reads it: when it came, through which saved provider, from which model, and
/// what the provider reported. Counts and times are null when they were not measured, so they are never guessed.
/// </summary>
public sealed record AiUsageEvent(DateTime AtUtc, string ProviderId, string Model,
                                  long? InputTokens, long? OutputTokens, long? DurationMs);

/// <summary>
/// Running token totals for each saved provider, and a log of each answer, kept in the app database (see
/// <see cref="AiDataRepository"/>). This is a per-computer record for the user to read; it is never sent anywhere.
/// A storage failure is ignored, so usage tracking can never stop an answer from being shown.
/// </summary>
public sealed class AiUsageStore
{
    private readonly AiLegacyImport _legacy;
    private readonly AiDataRepository _data;

    public AiUsageStore(AiLegacyImport legacy, AiDataRepository data)
    {
        _legacy = legacy;
        _data = data;
    }

    /// <summary>The totals by provider id. Providers that were never used are absent.</summary>
    public async Task<IReadOnlyDictionary<string, AiUsage>> GetAllAsync()
    {
        await _legacy.EnsureAsync();
        try
        {
            return _data.LoadTotals().ToDictionary(e => e.Id, e => e.Usage, StringComparer.Ordinal);
        }
        catch (Exception)
        {
            // Unreadable database: start from nothing rather than fail the caller.
            return new Dictionary<string, AiUsage>();
        }
    }

    /// <summary>Every answer still kept in the log, oldest first.</summary>
    public async Task<IReadOnlyList<AiUsageEvent>> GetEventsAsync()
    {
        await _legacy.EnsureAsync();
        try
        {
            return _data.LoadEvents();
        }
        catch (Exception)
        {
            return [];
        }
    }

    /// <summary>Adds one answer to the totals and the log of <paramref name="providerId"/>. Does nothing when the id is unknown.</summary>
    public async Task RecordAsync(string? providerId, AiResponse response)
    {
        if (string.IsNullOrEmpty(providerId)) return;

        await _legacy.EnsureAsync();
        try
        {
            _data.RecordAnswer(providerId, response, DateTime.UtcNow);
        }
        catch (Exception)
        {
            // Not saved this time; the answer itself is still shown to the user.
        }
    }

    /// <summary>Clears the totals and the log of one provider.</summary>
    public async Task ResetAsync(string providerId)
    {
        await _legacy.EnsureAsync();
        try
        {
            _data.ResetProvider(providerId);
        }
        catch (Exception)
        {
            // Not cleared this time; the user can press the button again.
        }
    }
}
