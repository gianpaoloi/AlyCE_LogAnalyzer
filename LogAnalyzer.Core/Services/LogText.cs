namespace LogAnalyzer.Services;

/// <summary>Helpers for log text the user has chosen to put into a feedback report.</summary>
public static class LogText
{
    /// <summary>
    /// The newest complete lines of <paramref name="text"/>, at most <paramref name="maxChars"/> characters. A line that
    /// is cut at the front is dropped; a single line longer than the limit is kept cut rather than shown as nothing.
    /// Trailing blank lines are removed.
    /// </summary>
    public static string Newest(string text, int maxChars)
    {
        var trimmed = text.TrimEnd();
        if (trimmed.Length <= maxChars) return trimmed;

        var tail = trimmed[^maxChars..];
        var whole = DropFirstLine(tail);
        return whole.Length > 0 ? whole : tail;
    }

    private static string DropFirstLine(string text)
    {
        var newline = text.IndexOf('\n');
        return newline < 0 ? string.Empty : text[(newline + 1)..];
    }
}
