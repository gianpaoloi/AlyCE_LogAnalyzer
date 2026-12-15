using LogAnalyzer.Services;
using Xunit;

namespace LogAnalyzer.Tests;

public class AppLogTailTests
{
    private static string NewFile(string content)
    {
        var folder = Path.Combine(Path.GetTempPath(), "alyce-applogtail-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, "app-2026-12-15.log");
        File.WriteAllText(path, content);
        return path;
    }

    [Fact]
    public void Missing_path_or_file_returns_null()
    {
        Assert.Null(AppLogTail.Read(null));
        Assert.Null(AppLogTail.Read(Path.Combine(Path.GetTempPath(), "no-such-" + Guid.NewGuid().ToString("N") + ".log")));
    }

    [Fact]
    public void Empty_file_returns_empty_text()
    {
        Assert.Equal(string.Empty, AppLogTail.Read(NewFile(string.Empty)));
    }

    [Fact]
    public void Short_file_is_returned_whole_without_trailing_newline()
    {
        var path = NewFile("2026-12-15 10:00:00.000 ERROR [A] first\n2026-12-15 10:00:01.000 ERROR [A] second\n");

        Assert.Equal("2026-12-15 10:00:00.000 ERROR [A] first\n2026-12-15 10:00:01.000 ERROR [A] second", AppLogTail.Read(path));
    }

    [Fact]
    public void Long_file_keeps_only_the_newest_whole_lines_within_the_limit()
    {
        var lines = Enumerable.Range(1, 200).Select(i => $"line {i:000} " + new string('x', 20)).ToArray();
        var path = NewFile(string.Join("\n", lines));

        var text = AppLogTail.Read(path, maxChars: 300)!;

        Assert.True(text.Length <= 300);
        Assert.EndsWith(lines[^1], text);
        // Every kept line is whole: the first one starts at the beginning of a line from the file.
        Assert.StartsWith("line ", text);
        Assert.All(text.Split('\n'), l => Assert.Contains(l, lines));
    }

    [Fact]
    public void Only_the_tail_of_a_large_file_is_read()
    {
        var path = NewFile(string.Concat(Enumerable.Repeat("old entry that is no longer needed\n", 10_000))
                           + "the newest entry\n");

        var text = AppLogTail.Read(path)!;

        Assert.EndsWith("the newest entry", text);
        Assert.True(text.Length <= AppLogTail.MaxChars);
    }

    [Fact]
    public void Code_fences_inside_the_log_cannot_close_the_issue_fence()
    {
        var path = NewFile("2026-12-15 10:00:00.000 ERROR [A] pasted ```csharp code```\n");

        var text = AppLogTail.Read(path)!;

        Assert.DoesNotContain("```", text);
        Assert.Contains("'''csharp code'''", text);
    }
}
