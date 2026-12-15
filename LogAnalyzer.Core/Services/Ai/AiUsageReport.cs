namespace LogAnalyzer.Services.Ai;

/// <summary>
/// Totals over some answers. Token sums add only what the provider reported. The average time is taken only over
/// the answers that were timed, so an answer without a duration never pulls it down.
/// </summary>
public sealed record AiUsageTotals(int Requests, int ReportedRequests, long InputTokens, long OutputTokens, int TimedRequests, long DurationMs)
{
    public static readonly AiUsageTotals Empty = new(0, 0, 0, 0, 0, 0);

    /// <summary>The average answer time in milliseconds, or null when no answer was timed.</summary>
    public long? AverageMs => TimedRequests == 0 ? null : DurationMs / TimedRequests;
}

/// <summary>The answers of one model through one saved provider.</summary>
public sealed record AiModelUsage(string ProviderId, string Model, AiUsageTotals Totals, DateTime FirstUtc, DateTime LastUtc);

/// <summary>The answers of one local day, the models that answered them, and when the last one came (UTC).</summary>
public sealed record AiDayUsage(DateOnly Day, AiUsageTotals Totals, IReadOnlyList<string> Models, DateTime LastUtc);

/// <summary>What the usage dashboard shows: the overall totals, then the breakdown by model and by day.</summary>
/// <summary>
/// What the usage dashboard shows: the overall totals, the breakdown by model and by day, and the answers per local
/// hour of the day (24 counts, index 0 = midnight).
/// </summary>
public sealed record AiUsageSummary(AiUsageTotals Totals, IReadOnlyList<AiModelUsage> ByModel, IReadOnlyList<AiDayUsage> ByDay,
                                    IReadOnlyList<int> ByHour);

/// <summary>
/// Turns the logged answers into the figures the AI page shows. Pure functions only, so the grouping and the
/// retention rules can be tested without the browser.
/// </summary>
public static class AiUsageReport
{
    /// <summary>How long an answer is kept in the log.</summary>
    public static readonly TimeSpan Retention = TimeSpan.FromDays(365);

    /// <summary>The most answers kept. Each one is a short JSON line in browser storage, so the log stays small.</summary>
    public const int MaxEvents = 5000;

    /// <summary>The answers still worth keeping: within the retention, and at most <see cref="MaxEvents"/> of the newest, oldest first.</summary>
    public static IReadOnlyList<AiUsageEvent> Retain(IEnumerable<AiUsageEvent> events, DateTime nowUtc) =>
        events.Where(e => nowUtc - AsUtc(e.AtUtc) <= Retention)
              .OrderBy(e => e.AtUtc)
              .TakeLast(MaxEvents)
              .ToList();

    /// <summary>
    /// The summary for one saved provider (<paramref name="providerId"/>; null or empty means all of them) over the last
    /// <paramref name="days"/> local days, today included (null means all time). Days are taken in <paramref name="zone"/>.
    /// </summary>
    public static AiUsageSummary Build(IEnumerable<AiUsageEvent> events, string? providerId, int? days, DateTime nowUtc,
                                       TimeZoneInfo? zone = null)
    {
        zone ??= TimeZoneInfo.Local;
        var today = DateOnly.FromDateTime(ToLocal(nowUtc, zone));
        var firstDay = days is int d ? today.AddDays(-(Math.Max(d, 1) - 1)) : (DateOnly?)null;

        var chosen = events
            .Where(e => string.IsNullOrEmpty(providerId) || e.ProviderId == providerId)
            .Select(e => (Event: e, Local: ToLocal(e.AtUtc, zone)))
            .Select(x => (x.Event, x.Local, Day: DateOnly.FromDateTime(x.Local)))
            .Where(x => firstDay is null || x.Day >= firstDay.Value)
            .ToList();

        var byHour = Enumerable.Range(0, 24)
            .Select(h => chosen.Count(x => x.Local.Hour == h))
            .ToList();

        var byModel = chosen
            .GroupBy(x => (x.Event.ProviderId, Model: x.Event.Model ?? ""))
            .Select(g => new AiModelUsage(g.Key.ProviderId, g.Key.Model, Sum(g.Select(x => x.Event)),
                                          g.Min(x => AsUtc(x.Event.AtUtc)), g.Max(x => AsUtc(x.Event.AtUtc))))
            .OrderByDescending(m => m.LastUtc)
            .ToList();

        var byDay = chosen
            .GroupBy(x => x.Day)
            .Select(g => new AiDayUsage(g.Key, Sum(g.Select(x => x.Event)),
                                        g.Select(x => x.Event.Model ?? "").Distinct(StringComparer.Ordinal).OrderBy(m => m, StringComparer.Ordinal).ToList(),
                                        g.Max(x => AsUtc(x.Event.AtUtc))))
            .OrderByDescending(x => x.Day)
            .ToList();

        return new AiUsageSummary(Sum(chosen.Select(x => x.Event)), byModel, byDay, byHour);
    }

    private static AiUsageTotals Sum(IEnumerable<AiUsageEvent> events)
    {
        int requests = 0, reported = 0, timed = 0;
        long input = 0, output = 0, duration = 0;
        foreach (var e in events)
        {
            requests++;
            if (e.InputTokens is not null || e.OutputTokens is not null) reported++;
            input += e.InputTokens ?? 0;
            output += e.OutputTokens ?? 0;
            if (e.DurationMs is { } ms)
            {
                timed++;
                duration += ms;
            }
        }
        return new AiUsageTotals(requests, reported, input, output, timed, duration);
    }

    /// <summary>The log stores UTC; a value read back without its "Z" is still UTC, so the kind is set rather than trusted.</summary>
    private static DateTime AsUtc(DateTime value) => DateTime.SpecifyKind(value, DateTimeKind.Utc);

    private static DateTime ToLocal(DateTime utc, TimeZoneInfo zone) => TimeZoneInfo.ConvertTimeFromUtc(AsUtc(utc), zone);
}
