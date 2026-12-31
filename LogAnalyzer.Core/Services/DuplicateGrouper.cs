using LogAnalyzer.Models;

namespace LogAnalyzer.Services;

/// <summary>
/// One collapsed set of duplicate rows in the Explorer: entries that share the fields chosen by a
/// <see cref="DuplicateKey"/>. <see cref="Representative"/> is the first occurrence in result order and
/// is what the group row renders; every occurrence stays reachable for detail and correlation.
/// </summary>
public sealed record LogEntryGroup(
    LogEntry Representative,
    int Count,
    DateTime FirstSeen,
    DateTime LastSeen,
    IReadOnlyList<LogEntry> Occurrences);

/// <summary>Which fields decide that two Explorer rows are duplicates.</summary>
public enum DuplicateKey
{
    /// <summary>Level, logger and masked message signature. Numbers, ids and quoted values are merged.</summary>
    LevelLoggerSignature,

    /// <summary>Level, logger and the exact first line of the message. Only the text must match.</summary>
    LevelLoggerExactMessage,

    /// <summary>Level and masked signature across all loggers. The same view as Triage.</summary>
    LevelSignature,
}

/// <summary>
/// Groups an already-filtered Explorer result for presentation. Pure function of the input list:
/// the snapshot, guardrail accounting, counts elsewhere and export keep working on the real entries.
/// Signature keys merge messages that differ only in masked values (numbers, ids, quoted strings),
/// which the UI help declares.
/// </summary>
public static class DuplicateGrouper
{
    /// <summary>Sort code for groups in the order they first appear (the default).</summary>
    public const string SortFirstSeen = "first";

    /// <summary>Sort code for the most frequent groups first.</summary>
    public const string SortByCount = "count";

    /// <summary>
    /// The key a stored UI code stands for: "similar", "exact" or "anyLogger". Null for anything else,
    /// which includes "off" — no grouping.
    /// </summary>
    public static DuplicateKey? KeyForCode(string? code) => code switch
    {
        "similar" => DuplicateKey.LevelLoggerSignature,
        "exact" => DuplicateKey.LevelLoggerExactMessage,
        "anyLogger" => DuplicateKey.LevelSignature,
        _ => null,
    };

    /// <summary>Orders groups for display. Ties keep first-seen order, because the sort is stable.</summary>
    public static IReadOnlyList<LogEntryGroup> Sort(IReadOnlyList<LogEntryGroup> groups, string sortCode) =>
        sortCode == SortByCount
            ? groups.OrderByDescending(g => g.Count).ToList()
            : groups;

    /// <summary>The grouping key of one entry. Null fields normalise to empty string.</summary>
    public static (string Level, string Logger, string Text) KeyOf(
        LogEntry entry, DuplicateKey key = DuplicateKey.LevelLoggerSignature)
    {
        var level = entry.Level ?? "";
        return key switch
        {
            DuplicateKey.LevelLoggerSignature => (level, entry.Logger ?? "", entry.Signature ?? ""),
            DuplicateKey.LevelLoggerExactMessage => (level, entry.Logger ?? "", entry.ShortMessage ?? ""),
            DuplicateKey.LevelSignature => (level, "", entry.Signature ?? ""),
            _ => throw new ArgumentOutOfRangeException(nameof(key), key, null),
        };
    }

    public static IReadOnlyList<LogEntryGroup> Group(
        IReadOnlyList<LogEntry> filtered, DuplicateKey key = DuplicateKey.LevelLoggerSignature)
    {
        ArgumentNullException.ThrowIfNull(filtered);
        if (filtered.Count == 0) return Array.Empty<LogEntryGroup>();

        var order = new List<Builder>();
        var byKey = new Dictionary<(string Level, string Logger, string Text), Builder>();
        foreach (var entry in filtered)
        {
            var groupKey = KeyOf(entry, key);
            if (!byKey.TryGetValue(groupKey, out var builder))
            {
                builder = new Builder(entry);
                byKey[groupKey] = builder;
                order.Add(builder);
            }
            builder.Add(entry);
        }
        return order.ConvertAll(b => b.Build());
    }

    private sealed class Builder(LogEntry first)
    {
        private readonly List<LogEntry> _occurrences = new();
        private DateTime _firstSeen = DateTime.MaxValue;
        private DateTime _lastSeen = DateTime.MinValue;

        public void Add(LogEntry entry)
        {
            _occurrences.Add(entry);
            if (entry.Time < _firstSeen) _firstSeen = entry.Time;
            if (entry.Time > _lastSeen) _lastSeen = entry.Time;
        }

        public LogEntryGroup Build() =>
            new(first, _occurrences.Count, _firstSeen, _lastSeen, _occurrences);
    }
}
