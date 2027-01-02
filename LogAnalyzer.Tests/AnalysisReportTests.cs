using LogAnalyzer.Models;
using LogAnalyzer.Services.Analysis;
using Xunit;

namespace LogAnalyzer.Tests;

public class AnalysisReportTests
{
    private static readonly DateTime Start = new(2026, 7, 8, 10, 0, 0);

    private static LogEntry Entry(string message, string level = "ERROR", int minute = 0) => new()
    {
        Time = Start.AddMinutes(minute),
        Level = level,
        Logger = "Payments.Api",
        Message = message,
    };

    private static LogStats Stats(IReadOnlyList<LogEntry> entries) => new()
    {
        TotalEntries = entries.Count,
        FileCount = 1,
        FirstTime = entries.Count > 0 ? entries.Min(e => e.Time) : null,
        LastTime = entries.Count > 0 ? entries.Max(e => e.Time) : null,
        ByLevel = entries.GroupBy(e => e.Level).ToDictionary(g => g.Key, g => g.Count()),
        ByLogger = entries.GroupBy(e => e.Logger).ToDictionary(g => g.Key, g => g.Count()),
        Timeline = [new TimeBucket { Start = Start, Error = entries.Count }],
    };

    private static AnalysisReportInput Input(IReadOnlyList<LogEntry> entries, string? answer = null,
                                             bool incomplete = false) => new(
        Entries: entries,
        Stats: Stats(entries),
        Problems: entries
            .GroupBy(e => e.Level + "|" + e.Signature, StringComparer.Ordinal)
            .OrderByDescending(g => g.Count())
            .Select(g => new MessageGroup
            {
                Level = g.First().Level,
                Signature = g.First().Signature,
                SampleMessage = g.First().Message,
                Count = g.Count(),
                FirstSeen = g.Min(e => e.Time),
                LastSeen = g.Max(e => e.Time),
            }).ToList(),
        SourceName: "payments.log",
        AnonymizationIncomplete: incomplete,
        AiAnswer: answer,
        GeneratedAt: new DateTime(2026, 7, 9, 8, 30, 0));

    private static ReportTemplate Template(params string[] sections) => new()
    {
        Name = "Test",
        Title = "Payments review",
        Sections = sections.ToList(),
        MaxProblems = 20,
        MaxSamples = 50,
    };

    [Fact]
    public void ReportIsSelfContainedWithStrictContentSecurityPolicy()
    {
        var result = AnalysisReport.Build(ReportTemplate.Standard, Input([Entry("timeout calling ledger")]));

        Assert.Contains("http-equiv=\"Content-Security-Policy\"", result.Html);
        Assert.Contains("default-src 'none'", result.Html);
        Assert.DoesNotContain("<script", result.Html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("<link", result.Html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("src=", result.Html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("href=", result.Html, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void LogContentIsHtmlEncodedSoItCannotInjectMarkup()
    {
        var result = AnalysisReport.Build(ReportTemplate.Standard,
            Input([Entry("<script>alert('x')</script><img src=x onerror=alert(1)>")]));

        Assert.DoesNotContain("<script>alert", result.Html);
        Assert.DoesNotContain("<img", result.Html);
        Assert.Contains("&lt;script&gt;", result.Html);
    }

    [Fact]
    public void SecretsInLogLinesAreMaskedAndCounted()
    {
        var token = "Bearer abcDEF123456ghiJKL789mnoPQR";
        var result = AnalysisReport.Build(ReportTemplate.Standard,
            Input([Entry($"request rejected, header {token}")]));

        Assert.DoesNotContain("abcDEF123456ghiJKL789mnoPQR", result.Html);
        Assert.True(result.MaskedValues > 0);
        Assert.Contains($"Values masked: {result.MaskedValues}", result.Html);
    }

    [Fact]
    public void TemplateSectionsDecideWhatIsIncluded()
    {
        var entries = new[] { Entry("ledger timeout") };

        var summaryOnly = AnalysisReport.Build(Template(ReportSections.Summary), Input(entries)).Html;
        Assert.Contains(">Summary</h2>", summaryOnly);
        Assert.DoesNotContain("Most frequent problems", summaryOnly);
        Assert.DoesNotContain("Sample lines", summaryOnly);
        Assert.DoesNotContain("Volume per hour", summaryOnly);

        var withSamples = AnalysisReport.Build(Template(ReportSections.Samples), Input(entries)).Html;
        Assert.Contains("Sample lines", withSamples);
        Assert.DoesNotContain(">Summary</h2>", withSamples);
    }

    [Fact]
    public void SampleLimitIsHonouredAndSaysHowManyWereLeftOut()
    {
        var entries = Enumerable.Range(0, 5).Select(i => Entry($"failure number {i}", minute: i)).ToList();
        var template = new ReportTemplate
        {
            Name = "Few",
            Sections = [ReportSections.Samples],
            MaxSamples = 2,
        };

        var html = AnalysisReport.Build(template, Input(entries)).Html;

        Assert.Contains("Showing 2 of 5 warning and error lines.", html);
        Assert.Contains("failure number 1", html);
        Assert.DoesNotContain("failure number 2", html);
    }

    [Fact]
    public void ProblemLimitIsHonoured()
    {
        var entries = Enumerable.Range(0, 4)
            .Select(i => Entry($"distinct failure kind {new string('x', i + 3)}", minute: i))
            .ToList();
        var template = new ReportTemplate { Name = "Top1", Sections = [ReportSections.Problems], MaxProblems = 1 };

        var html = AnalysisReport.Build(template, Input(entries)).Html;

        var rows = System.Text.RegularExpressions.Regex.Matches(html, "<tr><td>ERROR</td>").Count;
        Assert.Equal(1, rows);
    }

    [Fact]
    public void IncompleteAnonymizationIsDeclaredInTheHeader()
    {
        var html = AnalysisReport.Build(ReportTemplate.Standard,
            Input([Entry("x")], incomplete: true)).Html;

        Assert.Contains("Anonymization was incomplete for this load", html);
    }

    [Fact]
    public void AiAnswerIsIncludedOnlyWhenTheTemplateAsksForIt()
    {
        var entries = new[] { Entry("ledger timeout") };

        var without = AnalysisReport.Build(Template(ReportSections.Summary), Input(entries, answer: "Likely the ledger.")).Html;
        Assert.DoesNotContain("Likely the ledger.", without);

        var with = AnalysisReport.Build(Template(ReportSections.Answer), Input(entries, answer: "Likely the ledger.")).Html;
        Assert.Contains("Likely the ledger.", with);
        Assert.Contains("Generated with AI.", with);
    }

    [Fact]
    public void AiAnswerIsRedactedAndEscaped()
    {
        var entries = new[] { Entry("ledger timeout") };
        var answer = "<b>check</b> Bearer zzzYYY111222333aaaBBB444ccc";

        var html = AnalysisReport.Build(Template(ReportSections.Answer), Input(entries, answer: answer)).Html;

        Assert.DoesNotContain("<b>check</b>", html);
        Assert.Contains("&lt;b&gt;check&lt;/b&gt;", html);
        Assert.DoesNotContain("zzzYYY111222333aaaBBB444ccc", html);
    }

    [Fact]
    public void LabelsFollowTheLanguageAndTheLanguageIsDeclared()
    {
        var labels = new AnalysisReportLabels(Lang: "it", Title: "Analisi", Summary: "Riepilogo");

        var html = AnalysisReport.Build(Template(ReportSections.Summary), Input([Entry("x")]), labels).Html;

        Assert.Contains("<html lang=\"it\">", html);
        Assert.Contains(">Riepilogo</h2>", html);
        Assert.Contains("<title>Payments review</title>", html);
    }

    [Fact]
    public void EmptyLogStillProducesAValidReport()
    {
        var html = AnalysisReport.Build(ReportTemplate.Standard, Input([])).Html;

        Assert.Contains("<!DOCTYPE html>", html);
        Assert.Contains("</html>", html);
        Assert.Contains("None", html);
    }
}
