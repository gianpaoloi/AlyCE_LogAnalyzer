using System.Text.RegularExpressions;
using LogAnalyzer.Models.Query;

namespace LogAnalyzer.Models;

/// <summary>Whether a message rule keeps the entries it matches or hides them.</summary>
public enum MessageFilterMode
{
    /// <summary>The entry is kept only if it matches.</summary>
    Include,

    /// <summary>The entry is hidden if it matches.</summary>
    Exclude,
}

/// <summary>
/// One line filter on the message text, in the style of Grafana's Loki line filter: an include or an
/// exclude, a string or a regular expression, and optionally case-sensitive.
/// <para>
/// Mutable on purpose: the Explorer binds its controls straight to these objects. Evaluation never
/// reads the mutable fields directly, though — it goes through an immutable
/// <see cref="CompiledMessageRule"/> snapshot (<see cref="Compile"/>), compiled once and cached until
/// a setting changes. A scan that captured a snapshot keeps using exactly that pattern even if the
/// user edits the rule while it runs, and parallel scan chunks share the snapshot safely.
/// </para>
/// </summary>
public sealed class MessageRule
{
    private readonly object _gate = new();
    private string _text = "";
    private bool _caseSensitive;
    private bool _useRegex;
    private MessageFilterMode _mode = MessageFilterMode.Include;

    private CompiledMessageRule? _compiled;

    public MessageFilterMode Mode
    {
        get { lock (_gate) return _mode; }
        set { lock (_gate) { _mode = value; _compiled = null; } }
    }

    public string Text
    {
        get { lock (_gate) return _text; }
        set { lock (_gate) { _text = value ?? ""; _compiled = null; } }
    }

    public bool CaseSensitive
    {
        get { lock (_gate) return _caseSensitive; }
        set { lock (_gate) { _caseSensitive = value; _compiled = null; } }
    }

    public bool UseRegex
    {
        get { lock (_gate) return _useRegex; }
        set { lock (_gate) { _useRegex = value; _compiled = null; } }
    }

    /// <summary>Why the pattern cannot be used, or null. Only a regex can be invalid.</summary>
    public string? Error => Compile().Error;

    /// <summary>True when the rule has text and a usable pattern, so it narrows the results.</summary>
    public bool IsActive => Compile().IsActive;

    /// <summary>
    /// The immutable snapshot of this rule as it is right now. Cached: repeated calls return the
    /// same instance until a setting changes, so capturing one per query costs no recompilation.
    /// </summary>
    public CompiledMessageRule Compile()
    {
        lock (_gate)
            return _compiled ??= new CompiledMessageRule(_mode, _text, _caseSensitive, _useRegex);
    }

    /// <summary>True if the message contains (or, for a regex, matches) the rule's text. Inactive rules match nothing.</summary>
    public bool Matches(string? message) => Compile().Matches(message);

    /// <summary>As <see cref="Matches(string)"/>, counting regex timeouts into <paramref name="stats"/>.</summary>
    public bool Matches(string? message, QueryEvaluationStats? stats) => Compile().Matches(message, stats);
}

/// <summary>
/// An immutable, thread-safe snapshot of a <see cref="MessageRule"/>: the settings as they were when
/// it was compiled, with the matcher built once. Regexes run on the non-backtracking engine where
/// the pattern allows it — the same choice as the Explorer query language — so a pathological
/// pattern cannot hang the scan; patterns that need the classic engine (lookarounds,
/// backreferences) get a per-match timeout, and a timeout is counted in
/// <see cref="QueryEvaluationStats"/> instead of silently reading as a non-match: past the limit
/// the scan refuses the query (<see cref="QueryTooSlowException"/>) rather than under-report.
/// </summary>
public sealed class CompiledMessageRule
{
    /// <summary>
    /// Longest rule text accepted, aligned with the query language's limit. Past this it is a
    /// paste accident, not a filter — and an unbounded pattern is compile-time and match-time
    /// work nobody asked for. The rule reports it in <see cref="Error"/> and stays inactive.
    /// </summary>
    public const int MaxTextLength = LogQueryParser.MaxQueryLength;

    /// <summary>Per-match timeout for classic-engine regexes, aligned with the query language.</summary>
    private static readonly TimeSpan RegexTimeout = LogQueryParser.RegexMatchTimeout;

    private readonly Func<string, QueryEvaluationStats?, bool> _matcher;

    internal CompiledMessageRule(MessageFilterMode mode, string text, bool caseSensitive, bool useRegex)
    {
        Mode = mode;
        Text = text;
        CaseSensitive = caseSensitive;
        UseRegex = useRegex;
        _matcher = Build(out var error, out var usedFallbackEngine);
        Error = error;
        UsedFallbackEngine = usedFallbackEngine;
    }

    public MessageFilterMode Mode { get; }
    public string Text { get; }
    public bool CaseSensitive { get; }
    public bool UseRegex { get; }

    /// <summary>Why the pattern cannot be used, or null. Only a regex can be invalid.</summary>
    public string? Error { get; }

    /// <summary>True when the regex needed the classic engine (lookarounds, backreferences).</summary>
    public bool UsedFallbackEngine { get; }

    /// <summary>True when the rule has text and a usable pattern, so it narrows the results.</summary>
    public bool IsActive => !string.IsNullOrWhiteSpace(Text) && Error is null;

    /// <summary>True if the message matches. Inactive rules match nothing; timeouts count into <paramref name="stats"/>.</summary>
    public bool Matches(string? message, QueryEvaluationStats? stats = null)
        => IsActive && _matcher(message ?? "", stats);

    private Func<string, QueryEvaluationStats?, bool> Build(out string? error, out bool usedFallbackEngine)
    {
        error = null;
        usedFallbackEngine = false;
        if (string.IsNullOrWhiteSpace(Text)) return (_, _) => false;
        if (Text.Length > MaxTextLength)
        {
            error = $"Rule text is too long (max {MaxTextLength} characters).";
            return (_, _) => false;
        }

        if (!UseRegex)
        {
            var comparison = CaseSensitive ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
            var needle = Text;
            return (message, _) => message.IndexOf(needle, comparison) >= 0;
        }

        var options = RegexOptions.CultureInvariant;
        if (!CaseSensitive) options |= RegexOptions.IgnoreCase;

        Regex regex;
        try
        {
            regex = new Regex(Text, options | RegexOptions.NonBacktracking, RegexTimeout);
        }
        catch (Exception ex) when (ex is ArgumentException or RegexParseException or NotSupportedException)
        {
            // NonBacktracking rejects lookarounds/backreferences. Those are legitimate
            // patterns, so retry on the classic engine — with the timeout that keeps a
            // catastrophic pattern from hanging the scan.
            try
            {
                regex = new Regex(Text, options | RegexOptions.Compiled, RegexTimeout);
                usedFallbackEngine = true;
            }
            catch (Exception fallbackEx) when (fallbackEx is ArgumentException or RegexParseException)
            {
                error = fallbackEx.Message;
                return (_, _) => false;
            }
        }

        return (message, stats) =>
        {
            try { return regex.IsMatch(message); }
            catch (RegexMatchTimeoutException)
            {
                // Not a match, but counted: the caller surfaces the count, and past the
                // limit the scan stops rather than quietly returning incomplete results.
                stats?.NoteRegexTimeout();
                return false;
            }
        };
    }
}
