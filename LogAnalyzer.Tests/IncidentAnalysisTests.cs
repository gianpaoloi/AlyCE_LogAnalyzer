using LogAnalyzer.Models;
using LogAnalyzer.Services;
using Xunit;

namespace LogAnalyzer.Tests;

public class IncidentAnalysisTests
{
    private static LogEntry Entry(string message, int second = 0, string level = "INFO", string logger = "A.B") => new()
    {
        Time = new DateTime(2026, 7, 8, 10, 0, second),
        Level = level,
        Logger = logger,
        Message = message,
    };

    [Fact]
    public void Identical_datasets_have_no_new_or_vanished_signatures()
    {
        var rows = new[] { Entry("ping 1"), Entry("ping 2", 1), Entry("boom", 2, "ERROR") };
        var result = BaselineComparison.Compare(BaselineComparison.Capture(rows, "base"), rows);
        Assert.Empty(result.New);
        Assert.Empty(result.Vanished);
        Assert.All(result.Shared, d => Assert.Equal(0, d.Delta));
    }

    [Fact]
    public void New_vanished_and_delta_are_classified_with_masked_numbers()
    {
        var baseline = BaselineComparison.Capture(
            new[] { Entry("ping 1"), Entry("old failure", 1, "ERROR") }, "yesterday");
        var current = new[]
        {
            Entry("ping 99"), Entry("ping 100", 1),
            Entry("new failure for user 42", 2, "ERROR"),
        };
        var result = BaselineComparison.Compare(baseline, current);
        Assert.Single(result.New);
        Assert.Equal("ERROR", result.New[0].Level);
        Assert.Single(result.Vanished);
        var shared = Assert.Single(result.Shared);
        Assert.Equal(1, shared.BaselineCount);
        Assert.Equal(2, shared.CurrentCount);
        Assert.Equal(1, shared.Delta);
    }

    [Fact]
    public void Report_escapes_log_markup_and_masks_secrets()
    {
        var rows = new[]
        {
            Entry("<script>alert(1)</script> password=hunter2 mail a@b.example", 0, "ERROR"),
        };
        var html = IncidentReport.Build(rows);
        Assert.DoesNotContain("<script>alert", html);
        Assert.Contains("&lt;script&gt;", html);
        Assert.DoesNotContain("hunter2", html);
        Assert.DoesNotContain("a@b.example", html);
        Assert.Contains("default-src 'none'", html);
        Assert.Contains("Masked values:", html);
    }

    [Fact]
    public void Report_declares_incomplete_anonymization_and_comparison()
    {
        var baseline = BaselineComparison.Capture(new[] { Entry("ping") }, "base");
        var current = new[] { Entry("ping"), Entry("new error", 1, "ERROR") };
        var html = IncidentReport.Build(current,
            BaselineComparison.Compare(baseline, current),
            new IncidentReportOptions(AnonymizationIncomplete: true));
        Assert.Contains("anonymization was incomplete", html);
        Assert.Contains("New signatures (1)", html);
        Assert.Contains("new error", html);
    }
}
