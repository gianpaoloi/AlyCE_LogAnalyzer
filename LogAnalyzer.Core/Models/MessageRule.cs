using System.Text.RegularExpressions;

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
/// Mutable on purpose: the Explorer binds its controls straight to these objects. The compiled matcher
/// is built on first use and dropped whenever a setting changes, so the pattern is compiled once per
/// query rather than once per entry.
/// </para>
/// </summary>
public sealed class MessageRule
{
    /// <summary>A regex that runs longer than this is treated as not matching, so one bad pattern cannot stall the grid.</summary>
    private static readonly TimeSpan RegexTimeout = TimeSpan.FromMilliseconds(250);

    private string _text = "";
    private bool _caseSensitive;
    private bool _useRegex;
    private MessageFilterMode _mode = MessageFilterMode.Include;

    private Func<string, bool>? _matcher;
    private string? _error;

    public MessageFilterMode Mode
    {
        get => _mode;
        set { _mode = value; _matcher = null; }
    }

    public string Text
    {
        get => _text;
        set { _text = value ?? ""; _matcher = null; }
    }

    public bool CaseSensitive
    {
        get => _caseSensitive;
        set { _caseSensitive = value; _matcher = null; }
    }

    public bool UseRegex
    {
        get => _useRegex;
        set { _useRegex = value; _matcher = null; }
    }

    /// <summary>Why the pattern cannot be used, or null. Only a regex can be invalid.</summary>
    public string? Error
    {
        get { EnsureCompiled(); return _error; }
    }

    /// <summary>True when the rule has text and a usable pattern, so it narrows the results.</summary>
    public bool IsActive => !string.IsNullOrWhiteSpace(Text) && Error is null;

    /// <summary>True if the message contains (or, for a regex, matches) the rule's text. Inactive rules match nothing.</summary>
    public bool Matches(string? message)
    {
        if (!IsActive) return false;
        return EnsureCompiled() && _matcher!(message ?? "");
    }

    private bool EnsureCompiled()
    {
        if (_matcher is not null) return _error is null;
        _error = null;
        _matcher = Build();
        return _error is null;
    }

    private Func<string, bool> Build()
    {
        if (string.IsNullOrWhiteSpace(Text)) return _ => false;

        if (!UseRegex)
        {
            var comparison = CaseSensitive ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
            var needle = Text;
            return message => message.IndexOf(needle, comparison) >= 0;
        }

        var options = RegexOptions.CultureInvariant;
        if (!CaseSensitive) options |= RegexOptions.IgnoreCase;
        try
        {
            var regex = new Regex(Text, options, RegexTimeout);
            return message =>
            {
                try { return regex.IsMatch(message); }
                catch (RegexMatchTimeoutException) { return false; }
            };
        }
        catch (ArgumentException e)
        {
            _error = e.Message;
            return _ => false;
        }
    }
}
