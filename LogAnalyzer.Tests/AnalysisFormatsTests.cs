using System.Globalization;
using System.Text;
using LogAnalyzer.Models;
using LogAnalyzer.Services.Analysis;
using Xunit;

namespace LogAnalyzer.Tests;

public class AnalysisFormatsTests
{
    private const string Secret = "Bearer abcDEF123456ghiJKL789mnoPQR";

    private static readonly DateTime Start = new(2026, 7, 8, 10, 0, 0);

    private static LogEntry Entry(string message, string level = "ERROR", int minute = 0) => new()
    {
        Time = Start.AddMinutes(minute),
        Level = level,
        Logger = "Payments.Api",
        Message = message,
    };

    private static AnalysisDocument Document(IReadOnlyList<LogEntry> entries, string? answer = null,
                                             string title = "Payments review", int maxSamples = 50)
    {
        var stats = new LogStats
        {
            TotalEntries = entries.Count,
            FileCount = 1,
            FirstTime = entries.Count > 0 ? entries.Min(e => e.Time) : null,
            LastTime = entries.Count > 0 ? entries.Max(e => e.Time) : null,
            ByLevel = entries.GroupBy(e => e.Level).ToDictionary(g => g.Key, g => g.Count()),
            ByLogger = entries.GroupBy(e => e.Logger).ToDictionary(g => g.Key, g => g.Count()),
            Timeline = [new TimeBucket { Start = Start, Error = entries.Count }],
        };
        var problems = entries
            .GroupBy(e => e.Level + "|" + e.Signature, StringComparer.Ordinal)
            .Select(g => new MessageGroup
            {
                Level = g.First().Level,
                Signature = g.First().Signature,
                SampleMessage = g.First().Message,
                Count = g.Count(),
                FirstSeen = g.Min(e => e.Time),
                LastSeen = g.Max(e => e.Time),
            }).ToList();
        var input = new AnalysisReportInput(entries, stats, problems, "payments.log", false, answer,
            new DateTime(2026, 7, 9, 8, 30, 0));
        var template = new ReportTemplate
        {
            Name = "All",
            Title = title,
            Sections = [.. ReportSections.All],
            MaxProblems = 20,
            MaxSamples = maxSamples,
        };
        return AnalysisReport.Compose(template, input);
    }

    private static AnalysisDocument SecretDocument() => Document(
        [Entry($"request rejected, header {Secret}"), Entry("ledger timeout")],
        answer: "Check the header " + Secret);

    [Fact]
    public void TextFormatHasHeadingsKeyValuesAndTables()
    {
        var text = AnalysisReportRenderers.ToText(Document([Entry("ledger timeout"), Entry("ledger timeout", minute: 1)]));

        Assert.Contains("Summary", text);
        Assert.Contains("=======", text);
        Assert.Matches(@"Entries\s*: 2", text);
        Assert.Contains("Level", text);
        Assert.Contains("ledger timeout", text);
        Assert.DoesNotContain("<table", text);
        Assert.DoesNotContain("<td", text);
    }

    [Fact]
    public void MarkdownEscapesMarkupInLogText()
    {
        var md = AnalysisReportRenderers.ToMarkdown(Document([Entry("a|b [x] *y* <i>z</i> `c`")]));

        Assert.Contains("a\\|b \\[x\\] \\*y\\* \\<i\\>z\\</i\\> \\`c\\`", md);
        Assert.Contains("| Level |", md);
        Assert.Contains("---:", md);
        Assert.DoesNotContain("<i>", md);
    }

    [Fact]
    public void MarkdownPreformattedAnswerUsesAFenceLongerThanAnyBacktickRun()
    {
        var answer = "use ``` in the config";
        var md = AnalysisReportRenderers.ToMarkdown(Document([Entry("x")], answer: answer));

        Assert.Contains("````\nuse ``` in the config\n````", md);
    }

    [Fact]
    public void AllFormatsCarryTheSameMaskedCountAndNoFormatLeaksTheSecret()
    {
        var document = SecretDocument();
        var html = AnalysisReportRenderers.ToHtml(document);
        var text = AnalysisReportRenderers.ToText(document);
        var md = AnalysisReportRenderers.ToMarkdown(document);
        var pdf = Latin1(AnalysisReportRenderers.Render(document, ReportFormat.Pdf));

        Assert.True(document.MaskedValues >= 2);
        var footer = $"Values masked: {document.MaskedValues}";
        Assert.Contains(footer, html);
        Assert.Contains(footer, text);
        Assert.Contains(footer, md);
        Assert.Contains(footer, pdf);

        foreach (var output in new[] { html, text, md, pdf })
            Assert.DoesNotContain("abcDEF123456ghiJKL789mnoPQR", output);
    }

    [Fact]
    public void TheSameMaskedTextAppearsInEveryFormat()
    {
        // The redactor runs once, when the document is composed; each format only encodes that result.
        var document = SecretDocument();

        Assert.Contains("Bearer [redacted]", AnalysisReportRenderers.ToText(document));
        Assert.Contains("Bearer [redacted]", AnalysisReportRenderers.ToMarkdown(document));
        Assert.Contains("Bearer [redacted]", AnalysisReportRenderers.ToHtml(document));
    }

    [Fact]
    public void FormatDescriptionsGiveExtensionAndMimeType()
    {
        Assert.Equal(("html", "text/html"), AnalysisReportRenderers.Describe(ReportFormat.Html));
        Assert.Equal(("txt", "text/plain"), AnalysisReportRenderers.Describe(ReportFormat.Text));
        Assert.Equal(("md", "text/markdown"), AnalysisReportRenderers.Describe(ReportFormat.Markdown));
        Assert.Equal(("pdf", "application/pdf"), AnalysisReportRenderers.Describe(ReportFormat.Pdf));
    }

    [Fact]
    public void TextTableKeepsTheLastColumnWithinTheWidthAndMarksTheCut()
    {
        var table = new ReportTable(["A", "Message"], [["1", new string('m', 200)]], [0]);

        var lines = AnalysisReportRenderers.TableLines(table, 60);

        Assert.All(lines, l => Assert.True(l.Length <= 60, $"line too long: {l.Length}"));
        Assert.Contains("...", lines[^1]);
    }

    [Fact]
    public void PdfStructureIsValidAndTheXrefPointsAtEveryObject()
    {
        var pdf = AnalysisReportRenderers.Render(Document([Entry("ledger timeout")]), ReportFormat.Pdf);
        var text = Latin1(pdf);

        Assert.StartsWith("%PDF-1.4", text);
        Assert.EndsWith("%%EOF\n", text);

        var startxref = long.Parse(text[(text.LastIndexOf("startxref", StringComparison.Ordinal) + "startxref".Length)..].Trim()
            .Split('\n')[0], CultureInfo.InvariantCulture);
        var xrefStart = (int)startxref;
        Assert.Equal("xref", Latin1(pdf[xrefStart..(xrefStart + 4)]));

        var xrefLines = text[(int)startxref..].Split('\n');
        var count = int.Parse(xrefLines[1].Split(' ')[1], CultureInfo.InvariantCulture);
        for (var obj = 1; obj < count; obj++)
        {
            var entry = xrefLines[2 + obj];
            var offset = int.Parse(entry[..10], CultureInfo.InvariantCulture);
            Assert.StartsWith($"{obj} 0 obj", text[offset..(offset + $"{obj} 0 obj".Length)]);
        }
    }

    [Fact]
    public void PdfPageCountMatchesTheContentAndLongReportsSpanSeveralPages()
    {
        var entries = Enumerable.Range(0, 300).Select(i => Entry($"failure number {i}", minute: i % 600)).ToList();
        var pdf = Latin1(AnalysisReportRenderers.Render(Document(entries, maxSamples: 300), ReportFormat.Pdf));

        var count = int.Parse(System.Text.RegularExpressions.Regex.Match(pdf, @"/Count (\d+)").Groups[1].Value,
            CultureInfo.InvariantCulture);
        Assert.True(count >= 2, $"expected several pages, got {count}");
        Assert.Equal(count, System.Text.RegularExpressions.Regex.Matches(pdf, @"/Type /Page /").Count);
    }

    [Fact]
    public void PdfTextEscapesParenthesesAndBackslashes()
    {
        var pdf = Latin1(AnalysisReportRenderers.Render(Document([Entry(@"call (a) \ b")]), ReportFormat.Pdf));

        Assert.Contains(@"call \(a\) \\ b", pdf);
    }

    [Fact]
    public void PdfKeepsLatinAccentsAndReplacesCharactersOutsideWindows1252()
    {
        Assert.Equal((byte)0xE8, AnalysisPdf.Win1252('è'));
        Assert.Equal((byte)0x85, AnalysisPdf.Win1252('…'));
        Assert.Equal((byte)'?', AnalysisPdf.Win1252('→'));
        Assert.Equal((byte)'?', AnalysisPdf.Win1252('\uD83D'));
    }

    [Fact]
    public void PdfWrapBreaksLongWordsAndWordsAtTheWidth()
    {
        Assert.Equal(new[] { "a b", "c" }, AnalysisPdf.Wrap("a b c", 3));
        Assert.Equal(new[] { "abc", "def", "g" }, AnalysisPdf.Wrap("abcdefg", 3));
        Assert.Equal(new[] { "" }, AnalysisPdf.Wrap("", 10));
    }

    private static string Latin1(byte[] bytes) => Encoding.Latin1.GetString(bytes);

}
