namespace LogAnalyzer.Services;

/// <summary>What the user decided when the size guardrail stopped a load.</summary>
public enum LoadChoiceKind
{
    /// <summary>Load everything.</summary>
    Proceed,

    /// <summary>Do not load.</summary>
    Cancel,

    /// <summary>Load a smaller part, described by <see cref="LoadChoice.Restriction"/>.</summary>
    Restrict,
}

/// <summary>
/// A way to load less than the whole input. <paramref name="Window"/> keeps only the entries within
/// that span of the newest entry in the sources (not of "now": an old export would otherwise load
/// nothing); <paramref name="SkipDebug"/> drops DEBUG lines.
/// </summary>
public sealed record LoadRestriction(TimeSpan? Window, bool SkipDebug)
{
    public bool IsEmpty => Window is null && !SkipDebug;

    /// <summary>Short text for the load panel and logs, e.g. "last 7 days, without DEBUG".</summary>
    public string Describe()
    {
        var parts = new List<string>();
        if (Window is { } window)
        {
            parts.Add(window.TotalDays >= 1 && window.TotalDays == Math.Floor(window.TotalDays)
                ? FormattableString.Invariant($"last {window.TotalDays:0} day(s)")
                : FormattableString.Invariant($"last {window.TotalHours:0.#} hour(s)"));
        }

        if (SkipDebug) parts.Add("without DEBUG");
        return string.Join(", ", parts);
    }

    /// <summary>The stricter of two restrictions: the shorter window, and DEBUG skipped if either skips it.</summary>
    public LoadRestriction Combine(LoadRestriction other) => new(
        Window is { } a && other.Window is { } b ? (a < b ? a : b) : Window ?? other.Window,
        SkipDebug || other.SkipDebug);
}

/// <summary>The answer to a guardrail question.</summary>
public sealed record LoadChoice(LoadChoiceKind Kind, LoadRestriction? Restriction = null)
{
    public static LoadChoice Proceed { get; } = new(LoadChoiceKind.Proceed);
    public static LoadChoice Cancel { get; } = new(LoadChoiceKind.Cancel);
    public static LoadChoice Restrict(LoadRestriction restriction) => new(LoadChoiceKind.Restrict, restriction);
}

/// <summary>What the guardrail dialog may offer for this particular load.</summary>
/// <param name="CanRestrict">The sources can be cut down (files, folder, ZIP, upload). Not true for a Grafana stream.</param>
/// <param name="CanLoadAnyway">Loading everything is allowed. False when the load is blocked outright.</param>
/// <param name="DebugIncluded">DEBUG lines are part of this load, so skipping them is an option.</param>
public sealed record LoadChoiceContext(bool CanRestrict, bool CanLoadAnyway, bool DebugIncluded);
