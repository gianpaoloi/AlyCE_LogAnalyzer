using System.Text;

namespace LogAnalyzer.Services;

/// <summary>
/// The newest entries of the application's own log file, for the feedback form. The text travels inside the
/// GitHub issue URL, so only the tail is read and it is kept short enough for <see cref="IssueLink.MaxUrlLength"/>.
/// <para>
/// The file is opened with the same sharing as <see cref="FileLoggerProvider"/> writes it, so reading it never
/// blocks the app from logging. Every failure returns <c>null</c>: a feedback form must not fail because a log
/// could not be read.
/// </para>
/// </summary>
public static class AppLogTail
{
    /// <summary>Upper bound on the characters taken from the end of the file.</summary>
    public const int MaxChars = 1500;

    /// <summary>Only this many bytes from the end are read; a day's file can be large at Debug level.</summary>
    private const int MaxBytes = 64 * 1024;

    /// <summary>
    /// The newest complete lines of <paramref name="path"/>, at most <paramref name="maxChars"/> characters.
    /// Returns <c>null</c> when there is no path or no file, and an empty string when the file has no text yet.
    /// </summary>
    public static string? Read(string? path, int maxChars = MaxChars)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return null;

        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var start = Math.Max(0, stream.Length - MaxBytes);
            stream.Seek(start, SeekOrigin.Begin);

            using var reader = new StreamReader(stream, Encoding.UTF8);
            var text = reader.ReadToEnd().TrimEnd();

            // Seeking into the middle of a line leaves a fragment at the front; it is not a whole entry.
            if (start > 0) text = DropFirstLine(text);

            if (text.Length > maxChars)
            {
                // A single line longer than the limit is kept cut rather than shown as "no entries".
                var tail = text[^maxChars..];
                var whole = DropFirstLine(tail);
                text = whole.Length > 0 ? whole : tail;
            }

            // The text is placed inside a Markdown code fence, so a fence inside a log line must not close it.
            return text.Replace("```", "'''");
        }
        catch
        {
            return null;
        }
    }

    private static string DropFirstLine(string text)
    {
        var newline = text.IndexOf('\n');
        return newline < 0 ? string.Empty : text[(newline + 1)..];
    }
}
