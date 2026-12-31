using LogAnalyzer.Models;

namespace LogAnalyzer.Services;

/// <summary>Aggregated signature statistics for one dataset, without keeping its entries.</summary>
public sealed record SignatureStat(
    string Level, string Logger, string Signature, int Count,
    DateTime FirstSeen, DateTime LastSeen, string SampleMessage);

/// <summary>
/// A captured baseline: signature counts of a dataset the user loaded earlier. Only aggregates
/// and one short sample per signature are kept, so a baseline costs a fraction of a second
/// snapshot and the load guardrail still governs every real load on its own.
/// </summary>
public sealed record BaselineSnapshot(
    string Label, int EntryCount, DateTime CapturedAt,
    IReadOnlyDictionary<(string Level, string Logger, string Signature), SignatureStat> Signatures);

/// <summary>One signature row of a baseline comparison. A zero count means absent on that side.</summary>
public sealed record SignatureDelta(
    string Level, string Logger, string Signature,
    int BaselineCount, int CurrentCount, string SampleMessage,
    DateTime? FirstSeen, DateTime? LastSeen)
{
    public int Delta => CurrentCount - BaselineCount;
}

/// <summary>New, vanished and shared signatures between a baseline and the current dataset.</summary>
public sealed record BaselineComparisonResult(
    IReadOnlyList<SignatureDelta> New,
    IReadOnlyList<SignatureDelta> Vanished,
    IReadOnlyList<SignatureDelta> Shared);

/// <summary>
/// Incident baseline comparison: what is new, what vanished and what changed volume since a
/// known-good load. Pure functions over entries; keys are level, logger and the masked message
/// signature, so numbers and ids inside a message do not create false "new" signatures.
/// </summary>
public static class BaselineComparison
{
    public static BaselineSnapshot Capture(IReadOnlyList<LogEntry> entries, string label)
    {
        ArgumentNullException.ThrowIfNull(entries);
        return new BaselineSnapshot(label ?? "", entries.Count, DateTime.Now, Aggregate(entries));
    }

    public static BaselineComparisonResult Compare(BaselineSnapshot baseline, IReadOnlyList<LogEntry> current)
    {
        ArgumentNullException.ThrowIfNull(baseline);
        ArgumentNullException.ThrowIfNull(current);
        var now = Aggregate(current);
        var fresh = new List<SignatureDelta>();
        var vanished = new List<SignatureDelta>();
        var shared = new List<SignatureDelta>();

        foreach (var (key, stat) in now)
        {
            if (baseline.Signatures.TryGetValue(key, out var before))
                shared.Add(new SignatureDelta(stat.Level, stat.Logger, stat.Signature,
                    before.Count, stat.Count, stat.SampleMessage, stat.FirstSeen, stat.LastSeen));
            else
                fresh.Add(new SignatureDelta(stat.Level, stat.Logger, stat.Signature,
                    0, stat.Count, stat.SampleMessage, stat.FirstSeen, stat.LastSeen));
        }
        foreach (var (key, stat) in baseline.Signatures)
        {
            if (!now.ContainsKey(key))
                vanished.Add(new SignatureDelta(stat.Level, stat.Logger, stat.Signature,
                    stat.Count, 0, stat.SampleMessage, stat.FirstSeen, stat.LastSeen));
        }

        // New errors first, then volume: the incident question is "what broke", not alphabetical.
        fresh.Sort((a, b) => Rank(b).CompareTo(Rank(a)));
        vanished.Sort((a, b) => b.BaselineCount.CompareTo(a.BaselineCount));
        shared.Sort((a, b) => Math.Abs(b.Delta).CompareTo(Math.Abs(a.Delta)));
        return new BaselineComparisonResult(fresh, vanished, shared);
    }

    private static int Rank(SignatureDelta d) =>
        (d.Level.Equals("ERROR", StringComparison.OrdinalIgnoreCase) ||
         d.Level.Equals("FATAL", StringComparison.OrdinalIgnoreCase) ? 1_000_000 : 0) + d.CurrentCount;

    private static Dictionary<(string, string, string), SignatureStat> Aggregate(IReadOnlyList<LogEntry> entries)
    {
        var map = new Dictionary<(string, string, string), SignatureStat>();
        foreach (var e in entries)
        {
            var key = (e.Level ?? "", e.Logger ?? "", e.Signature ?? "");
            if (map.TryGetValue(key, out var s))
                map[key] = s with
                {
                    Count = s.Count + 1,
                    FirstSeen = e.Time < s.FirstSeen ? e.Time : s.FirstSeen,
                    LastSeen = e.Time > s.LastSeen ? e.Time : s.LastSeen,
                };
            else
                map[key] = new SignatureStat(key.Item1, key.Item2, key.Item3, 1, e.Time, e.Time, e.ShortMessage);
        }
        return map;
    }
}
