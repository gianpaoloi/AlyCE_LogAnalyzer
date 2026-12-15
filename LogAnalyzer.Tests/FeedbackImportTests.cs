using LogAnalyzer.Services;
using Xunit;

namespace LogAnalyzer.Tests;

public class FeedbackImportTests
{
    [Fact]
    public void Newest_keeps_the_text_when_it_fits()
    {
        Assert.Equal("one\ntwo", LogText.Newest("one\ntwo\n\n", 100));
    }

    [Fact]
    public void Newest_keeps_only_whole_lines_from_the_end_when_too_long()
    {
        var text = string.Join("\n", Enumerable.Range(1, 50).Select(i => $"line {i:D3} with some text"));

        var newest = LogText.Newest(text, 200);

        Assert.True(newest.Length <= 200);
        Assert.EndsWith("line 050 with some text", newest);
        Assert.StartsWith("line ", newest);
        Assert.DoesNotContain("line 0\n", newest);
    }

    [Fact]
    public void Newest_keeps_a_single_long_line_cut_when_it_has_no_newline()
    {
        var text = new string('x', 500);

        Assert.Equal(new string('x', 100), LogText.Newest(text, 100));
    }

    [Fact]
    public void Is_shortened_is_false_for_a_short_text()
    {
        Assert.False(IssueLink.IsShortened("owner/repo", IssueKind.Bug, "Title", "Short steps", "\n\n---\nfooter"));
    }

    [Fact]
    public void Is_shortened_is_true_when_the_text_would_be_cut_to_fit_the_link()
    {
        var text = string.Concat(Enumerable.Repeat("a long log line with spaces & symbols ", 400));

        Assert.True(IssueLink.IsShortened("owner/repo", IssueKind.Bug, "Title", text, null));
        var url = Uri.UnescapeDataString(IssueLink.Build("owner/repo", IssueKind.Bug, "Title", text, null));
        Assert.Contains("shortened to fit", url);
    }
}
