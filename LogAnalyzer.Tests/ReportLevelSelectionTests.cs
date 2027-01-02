using LogAnalyzer.Models;
using LogAnalyzer.Services.Analysis;
using Xunit;

namespace LogAnalyzer.Tests;

public class ReportLevelSelectionTests
{
    private static readonly DateTime Start = new(2026, 7, 8, 10, 0, 0);

    private static readonly LogEntry[] Entries =
    [
        new() { Time = Start, Level = "DEBUG", Logger = "Payments.Api", Message = "debug detail" },
        new() { Time = Start.AddMinutes(1), Level = "INFO", Logger = "Payments.Api", Message = "info detail" },
        new() { Time = Start.AddMinutes(2), Level = "WARNING", Logger = "Payments.Api", Message = "slow payment" },
        new() { Time = Start.AddMinutes(3), Level = "ERROR", Logger = "Payments.Api", Message = "payment failed" },
        new() { Time = Start.AddMinutes(4), Level = "FATAL", Logger = "Payments.Api", Message = "payment crashed" },
    ];

    private static AnalysisReportInput Input()
    {
        var stats = new LogStats
        {
            TotalEntries = Entries.Length,
            FileCount = 1,
            FirstTime = Start,
            LastTime = Start.AddMinutes(4),
            ByLevel = Entries.GroupBy(e => e.Level).ToDictionary(g => g.Key, g => g.Count()),
            ByLogger = new() { ["Payments.Api"] = Entries.Length },
            Timeline = [new TimeBucket { Start = Start, Debug = 1, Info = 1, Warn = 1, Error = 2 }],
        };
        var problems = Entries
            .Where(e => LogLevels.Series(e.Level) is LogLevels.Warn or LogLevels.Error)
            .Select(e => new MessageGroup { Level = e.Level, Signature = e.Message, SampleMessage = e.Message, Count = 1, FirstSeen = e.Time, LastSeen = e.Time })
            .ToList();
        return new AnalysisReportInput(Entries, stats, problems, "payments.log", false, null, new DateTime(2026, 7, 9));
    }

    private static ReportTemplate Template(IReadOnlyList<string> levels) => new()
    {
        Name = "Levels",
        Sections = [ReportSections.Levels, ReportSections.Timeline, ReportSections.Problems, ReportSections.Samples],
        Levels = levels.ToList(),
        MaxProblems = 20,
        MaxSamples = 50,
    };

    private static ReportSection Section(AnalysisDocument document, string heading) =>
        document.Sections.Single(s => s.Heading == heading);

    [Fact]
    public void EveryLevelIsIncludedByDefault()
    {
        var template = new ReportTemplate { Name = "Default", Sections = [ReportSections.Levels] };

        var document = AnalysisReport.Compose(template, Input());

        var table = Assert.IsType<ReportTable>(Section(document, "Levels").Blocks[0]);
        Assert.Equal(5, table.Rows.Count); // raw levels: DEBUG, INFO, WARNING, ERROR, FATAL
        Assert.Single(Section(document, "Levels").Blocks);
    }

    [Fact]
    public void LevelsTableKeepsOnlyTheChosenLevels()
    {
        var document = AnalysisReport.Compose(Template([LogLevels.Warn, LogLevels.Error]), Input());

        var blocks = Section(document, "Levels").Blocks;
        var table = Assert.IsType<ReportTable>(blocks[0]);
        Assert.Equal(new[] { "ERROR", "FATAL", "WARNING" }, table.Rows.Select(r => r[0]).OrderBy(x => x).ToArray());
        var note = Assert.IsType<ReportText>(blocks[1]);
        Assert.Equal("Levels included: WARN, ERROR", note.Text);
    }

    [Fact]
    public void ProblemsAndSampleLinesFollowTheSameSelection()
    {
        var document = AnalysisReport.Compose(Template([LogLevels.Error]), Input());

        var problems = Assert.IsType<ReportTable>(Section(document, "Most frequent problems").Blocks[0]);
        Assert.All(problems.Rows, r => Assert.Equal(LogLevels.Error, LogLevels.Series(r[0])));
        var samples = Section(document, "Sample lines").Blocks.OfType<ReportTable>().Single();
        Assert.Equal(2, samples.Rows.Count); // ERROR and FATAL lines; the WARNING line is not chosen
        Assert.Contains(samples.Rows, r => r[3].Contains("payment failed"));
    }

    [Fact]
    public void TimelineOnlyShowsColumnsForTheChosenLevels()
    {
        var document = AnalysisReport.Compose(Template([LogLevels.Info, LogLevels.Error]), Input());

        var table = Assert.IsType<ReportTable>(Section(document, "Volume per hour").Blocks[0]);
        Assert.Equal(new[] { "Hour", "Debug and info", "Errors" }, table.Headers);
        Assert.Equal(new[] { "1", "2" }, table.Rows[0].Skip(1));
        Assert.Equal(new[] { 1, 2 }, table.NumericColumns);
    }

    [Fact]
    public void TheTimelineWithNoLevelChosenSaysNone()
    {
        var document = AnalysisReport.Compose(Template([LogLevels.Other]), Input());

        var block = Assert.IsType<ReportText>(Section(document, "Volume per hour").Blocks[0]);
        Assert.Equal("None", block.Text);
    }

    [Fact]
    public void SummaryTotalsStillDescribeTheWholeFile()
    {
        var document = AnalysisReport.Compose(
            new ReportTemplate { Name = "Summary", Sections = [ReportSections.Summary], Levels = [LogLevels.Info] },
            Input());

        var summary = Assert.IsType<ReportKeyValues>(Section(document, "Summary").Blocks[0]);
        Assert.Contains(summary.Rows, r => r.Key == "Entries" && r.Value == "5");
    }

    [Fact]
    public void EmptyOrUnknownLevelsMeanEveryLevel()
    {
        Assert.Equal(ReportLevels.All, ReportLevels.Normalize([]));
        Assert.Equal(ReportLevels.All, ReportLevels.Normalize(["SOMETHING ELSE"]));
        Assert.Equal(new[] { LogLevels.Warn, LogLevels.Error }, ReportLevels.Normalize(["ERROR", "WARN", "bogus"]));
    }

    [Fact]
    public void TheChosenLevelsSurviveSanitizeInReportOrder()
    {
        var clean = ReportTemplateSettings.Sanitize(
        [
            new ReportTemplate { Name = "Errors only", Sections = [ReportSections.Levels], Levels = [LogLevels.Error, LogLevels.Debug] },
        ]);

        Assert.Equal(new[] { LogLevels.Debug, LogLevels.Error }, clean[0].Levels);
    }
}
