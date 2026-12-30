using LogAnalyzer.Models;

namespace LogAnalyzer.Services;

/// <summary>
/// One collapsed set of duplicate rows in the Explorer: entries that share level, logger and
/// message signature. <see cref="Representative"/> is the first occurrence in result order and
/// is what the group row renders; every occurrence stays reachable for detail and correlation.
/// </summary>
public sealed record LogEntryGroup(
    LogEntry Representative,
    int Count,
    DateTime FirstSeen,
    DateTime LastSeen,
    IReadOnlyList<LogEntry> Occurrences);

/// <summary>
/// Groups an already-filtered Explorer result by (Level, Logger, Signature) for presentation.
/// Pure function of the input list: the snapshot, guardrail accounting, counts elsewhere and
/// export keep working on the real entries. Signature grouping merges messages that differ
/// only in masked values (numbers, ids, quoted strings) — declared in the UI help.
/// </summary>
public static class DuplicateGrouper
{
    public static IReadOnlyList<LogEntryGroup> Group(IReadOnlyList<LogEntry> filtered)
    {
        ArgumentNullException.ThrowIfNull(filtered);
        if (filtered.Count == 0) return Array.Empty<LogEntryGroup>();

        var order = new List<Builder>();
        var byKey = new Dictionary<(string Level, string Logger, string Signature), Builder>();
        foreach (var entry in filtered)
        {
            var key = (entry.Level ?? "", entry.Logger ?? "", entry.Signature ?? "");
            if (!byKey.TryGetValue(key, out var builder))
            {
                builder = new Builder(entry);
                byKey[key] = builder;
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
