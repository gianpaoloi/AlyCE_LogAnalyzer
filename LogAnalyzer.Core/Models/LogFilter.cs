using LogAnalyzer.Models.Query;

namespace LogAnalyzer.Models;

/// <summary>Criteria used to filter log entries in the explorer and the live view.</summary>
public sealed class LogFilter
{
    /// <summary>Selected levels. Empty means "all levels".</summary>
    public HashSet<string> Levels { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Selected environments. Empty means "all environments".</summary>
    public HashSet<string> Environments { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Selected companies. Empty means "all companies".</summary>
    public HashSet<string> Companies { get; } = new(StringComparer.OrdinalIgnoreCase);

    public string? Text { get; set; }

    /// <summary>
    /// Parsed search-box query (operators, fields, regex). Composes in AND with everything
    /// else here, checkbox facets included: <c>level:ERROR</c> in the query with only INFO
    /// ticked matches nothing, which is correct and visible as a zero count.
    /// </summary>
    public QueryNode? Query { get; set; }

    /// <summary>
    /// Line filters on the message, combined with AND: an entry must match every active include and
    /// must match none of the active excludes. Inactive rules (empty or an invalid regex) are ignored.
    /// </summary>
    public List<MessageRule> MessageRules { get; } = new();

    public string? Logger { get; set; }

    /// <summary>Prefix filter from the logger tree: matches the exact logger or any child under it.</summary>
    public string? LoggerPrefix { get; set; }

    /// <summary>Several prefixes from the multi-select logger tree: an entry matches if its logger is under any of them.</summary>
    public List<string> LoggerPrefixes { get; } = new();

    /// <summary>Prefixes unchecked in the logger tree: an entry is dropped if its logger is under any of them.</summary>
    public List<string> ExcludedLoggers { get; } = new();

    public string? Environment { get; set; }
    public DateTime? From { get; set; }
    public DateTime? To { get; set; }

    /// <summary>
    /// The message rules as compiled when this filter was snapshotted for a scan; null on a
    /// filter the caller is still editing, where each rule compiles (cached) on use.
    /// </summary>
    private IReadOnlyList<CompiledMessageRule>? _ruleSnapshot;

    /// <summary>
    /// An immutable copy for one scan: facet sets and prefix lists are copied and the message
    /// rules are captured as compiled snapshots, so editing the original filter or its rules
    /// while the scan runs — the Explorer does exactly that on the next keystroke — cannot
    /// change what the in-flight scan matches, or corrupt it.
    /// </summary>
    internal LogFilter Snapshot()
    {
        var copy = new LogFilter
        {
            Text = Text,
            Query = Query,
            Logger = Logger,
            LoggerPrefix = LoggerPrefix,
            Environment = Environment,
            From = From,
            To = To,
            _ruleSnapshot = MessageRules.Select(rule => rule.Compile())
                                         .Where(rule => rule.IsActive)
                                         .ToArray(),
        };
        copy.Levels.UnionWith(Levels);
        copy.Environments.UnionWith(Environments);
        copy.Companies.UnionWith(Companies);
        copy.LoggerPrefixes.AddRange(LoggerPrefixes);
        copy.ExcludedLoggers.AddRange(ExcludedLoggers);
        return copy;
    }

    public bool Matches(LogEntry e) => Matches(e, null);

    /// <summary>As <see cref="Matches(LogEntry)"/>, counting regex timeouts into <paramref name="stats"/>.</summary>
    public bool Matches(LogEntry e, QueryEvaluationStats? stats)
    {
        if (Levels.Count > 0 && !Levels.Contains(e.Level)) return false;
        if (From is { } f && e.Time < f) return false;
        if (To is { } t && e.Time > t) return false;

        if (!string.IsNullOrWhiteSpace(Environment) &&
            !string.Equals(e.Environment, Environment, StringComparison.OrdinalIgnoreCase))
            return false;

        if (Environments.Count > 0 && (e.Environment is null || !Environments.Contains(e.Environment)))
            return false;

        if (Companies.Count > 0 && (e.Company is null || !Companies.Contains(e.Company)))
            return false;

        if (!string.IsNullOrWhiteSpace(Logger) &&
            (e.Logger is null || e.Logger.IndexOf(Logger, StringComparison.OrdinalIgnoreCase) < 0))
            return false;

        if (!string.IsNullOrWhiteSpace(LoggerPrefix) && !MatchesPrefix(e.Logger, LoggerPrefix))
            return false;

        if (LoggerPrefixes.Count > 0 && !LoggerPrefixes.Any(p => MatchesPrefix(e.Logger, p)))
            return false;

        if (ExcludedLoggers.Count > 0 && ExcludedLoggers.Any(p => IsExcluded(e.Logger, p)))
            return false;

        if (!string.IsNullOrWhiteSpace(Text) &&
            e.Message.IndexOf(Text, StringComparison.OrdinalIgnoreCase) < 0)
            return false;

        if (Query is not null && !QueryEvaluator.Matches(Query, e, stats))
            return false;
        // Snapshotted filters evaluate the compiled rules captured for the scan; a filter
        // still being edited compiles each rule on use (cached inside the rule), which keeps
        // direct Matches calls behaving exactly as before.
        if (_ruleSnapshot is not null)
        {
            foreach (var rule in _ruleSnapshot)
            {
                var hit = rule.Matches(e.Message, stats);
                if (rule.Mode == MessageFilterMode.Include ? !hit : hit) return false;
            }
        }
        else
        {
            foreach (var rule in MessageRules)
            {
                var compiled = rule.Compile();
                if (!compiled.IsActive) continue;
                var hit = compiled.Matches(e.Message, stats);
                if (compiled.Mode == MessageFilterMode.Include ? !hit : hit) return false;
            }
        }

        return true;
    }

    /// <summary>
    /// True if <paramref name="logger"/> is hidden by an exclusion token from the logger tree: "A.B" hides the
    /// logger and everything under it, "=A.B" hides only the exact logger (used when a child is re-checked under
    /// an unchecked parent, so the parent's own entries stay hidden).
    /// </summary>
    public static bool IsExcluded(string? logger, string token) =>
        token.StartsWith('=')
            ? logger is not null && string.Equals(logger, token.Substring(1), StringComparison.OrdinalIgnoreCase)
            : MatchesPrefix(logger, token);

    /// <summary>True if <paramref name="logger"/> equals the prefix or is a descendant (prefix + ".").</summary>
    public static bool MatchesPrefix(string? logger, string prefix)
    {
        if (logger is null) return false;
        if (!logger.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return false;
        return logger.Length == prefix.Length || logger[prefix.Length] == '.';
    }
}
