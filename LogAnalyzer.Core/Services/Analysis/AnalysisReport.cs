using LogAnalyzer.Models;
using LogAnalyzer.Services.Ai;

namespace LogAnalyzer.Services.Analysis;

/// <summary>The fixed words of the report, so the file follows the app language. The defaults are English.</summary>
public sealed record AnalysisReportLabels(
    string Lang = "en",
    string Title = "Log analysis report",
    string Generated = "Generated",
    string Source = "Source file",
    string Masked = "Values masked",
    string Incomplete = "Anonymization was incomplete for this load. Review the file before sharing it.",
    string Summary = "Summary",
    string Entries = "Entries",
    string Files = "Files",
    string Environments = "Environments",
    string Loggers = "Loggers",
    string Errors = "Errors",
    string Warnings = "Warnings",
    string Period = "Period",
    string Levels = "Levels",
    string Level = "Level",
    string Count = "Count",
    string Timeline = "Volume per hour",
    string TimelineNote = "Showing {0} of {1} hours.",
    string Hour = "Hour",
    string DebugInfo = "Debug and info",
    string Warn = "Warnings",
    string Error = "Errors",
    string Problems = "Most frequent problems",
    string First = "First seen",
    string Last = "Last seen",
    string Message = "Message",
    string Samples = "Sample lines",
    string SamplesNote = "Showing {0} of {1} warning and error lines.",
    string Answer = "AI answer",
    string AnswerNote = "Generated with AI. Check it against the log before you rely on it.",
    string Footer = "Generated locally by AlyCE Log Analyzer. Redaction is best-effort, not a guarantee: review the file before sharing it.",
    string LevelsIncluded = "Levels included: {0}",
    string None = "None");

/// <summary>What the report is built from: the loaded entries and their aggregates, the problem groups and the source.</summary>
public sealed record AnalysisReportInput(
    IReadOnlyList<LogEntry> Entries,
    LogStats Stats,
    IReadOnlyList<MessageGroup> Problems,
    string SourceName,
    bool AnonymizationIncomplete,
    string? AiAnswer,
    DateTime GeneratedAt);

/// <summary>The report file in one format, and how many values the redactor masked in it.</summary>
public sealed record AnalysisReportResult(string Html, int MaskedValues);

/// <summary>How a paragraph of the report is styled. Plain is the default.</summary>
public enum ReportTextStyle { Plain, Muted, Note }

/// <summary>One block of a report section. The text in a block is already redacted; renderers only encode it.</summary>
public abstract record ReportBlock;

/// <summary>Label and value pairs, one per line.</summary>
public sealed record ReportKeyValues(IReadOnlyList<(string Key, string Value)> Rows) : ReportBlock;

/// <summary>A table. <see cref="NumericColumns"/> are right-aligned and hold counts.</summary>
public sealed record ReportTable(
    IReadOnlyList<string> Headers,
    IReadOnlyList<IReadOnlyList<string>> Rows,
    IReadOnlyList<int> NumericColumns) : ReportBlock;

public sealed record ReportText(string Text, ReportTextStyle Style = ReportTextStyle.Plain) : ReportBlock;

/// <summary>Text that keeps its line breaks, such as an AI answer or a stack trace.</summary>
public sealed record ReportPreformatted(string Text) : ReportBlock;

public sealed record ReportSection(string Heading, IReadOnlyList<ReportBlock> Blocks);

/// <summary>
/// The report as data: the same content whatever the output format. Built once by <see cref="AnalysisReport.Compose"/>,
/// so the preview and every download show exactly the same text, already redacted and masked.
/// </summary>
public sealed record AnalysisDocument(
    string Lang,
    string Title,
    string Meta,
    string? Warning,
    IReadOnlyList<ReportSection> Sections,
    string Footer,
    int MaskedValues);

/// <summary>
/// Builds the report content from a <see cref="ReportTemplate"/>. Every string that comes from the log or from the AI
/// answer passes through <see cref="AiRedactor"/> here, once. Rendering never sees unredacted text.
/// </summary>
public static class AnalysisReport
{
    /// <summary>Longest message text kept in one cell; the rest is cut and marked.</summary>
    public const int MaxCellChars = 300;

    /// <summary>Most timeline rows kept; a longer timeline is cut and the report says so.</summary>
    public const int MaxTimelineRows = 500;

    public static AnalysisDocument Compose(ReportTemplate template, AnalysisReportInput input,
                                           AnalysisReportLabels? labels = null)
    {
        ArgumentNullException.ThrowIfNull(template);
        ArgumentNullException.ThrowIfNull(input);
        labels ??= new AnalysisReportLabels();

        var masked = 0;
        string Redact(string? text)
        {
            var (redacted, count) = AiRedactor.Redact(Cut(text ?? ""));
            masked += count;
            return redacted;
        }

        var sections = template.Sections.ToHashSet(StringComparer.Ordinal);
        var stats = input.Stats;
        var result = new List<ReportSection>();

        // The levels the report includes. Summary totals always describe the whole file; every other section is filtered.
        var levels = ReportLevels.Normalize(template.Levels).ToHashSet(StringComparer.Ordinal);
        bool Included(string? level) => levels.Contains(LogLevels.Series(level));

        if (sections.Contains(ReportSections.Summary))
        {
            var errors = stats.ByLevel.Where(kv => LogLevels.Series(kv.Key) == LogLevels.Error).Sum(kv => kv.Value);
            var warnings = stats.ByLevel.Where(kv => LogLevels.Series(kv.Key) == LogLevels.Warn).Sum(kv => kv.Value);
            var period = stats.FirstTime is { } first && stats.LastTime is { } last
                ? $"{first:yyyy-MM-dd HH:mm:ss} → {last:yyyy-MM-dd HH:mm:ss}"
                : labels.None;
            result.Add(new ReportSection(labels.Summary, [new ReportKeyValues(
            [
                (labels.Entries, stats.TotalEntries.ToString("N0")),
                (labels.Files, stats.FileCount.ToString("N0")),
                (labels.Environments, stats.ByEnvironment.Count.ToString("N0")),
                (labels.Loggers, stats.ByLogger.Count.ToString("N0")),
                (labels.Errors, errors.ToString("N0")),
                (labels.Warnings, warnings.ToString("N0")),
                (labels.Period, period),
            ])]));
        }

        if (sections.Contains(ReportSections.Levels))
        {
            var rows = stats.ByLevel.Where(kv => Included(kv.Key)).OrderByDescending(kv => kv.Value).ToList();
            var blocks = new List<ReportBlock>
            {
                rows.Count == 0
                    ? new ReportText(labels.None, ReportTextStyle.Muted)
                    : new ReportTable(
                        [labels.Level, labels.Count],
                        rows.Select(kv => (IReadOnlyList<string>)[Redact(kv.Key), kv.Value.ToString("N0")]).ToList(),
                        [1]),
            };
            if (levels.Count < ReportLevels.All.Count)
                blocks.Add(new ReportText(string.Format(labels.LevelsIncluded, string.Join(", ", ReportLevels.All.Where(levels.Contains))),
                    ReportTextStyle.Muted));
            result.Add(new ReportSection(labels.Levels, blocks));
        }

        if (sections.Contains(ReportSections.Timeline))
        {
            var buckets = stats.Timeline.OrderBy(b => b.Start).Take(MaxTimelineRows).ToList();
            var blocks = new List<ReportBlock>();

            // One column per included group: debug and info share a column, warnings and errors have their own.
            var showDebugInfo = Included(LogLevels.Debug) || Included(LogLevels.Info);
            var showWarn = Included(LogLevels.Warn);
            var showError = Included(LogLevels.Error);
            var headers = new List<string> { labels.Hour };
            if (showDebugInfo) headers.Add(labels.DebugInfo);
            if (showWarn) headers.Add(labels.Warn);
            if (showError) headers.Add(labels.Error);

            if (buckets.Count == 0 || headers.Count == 1)
                blocks.Add(new ReportText(labels.None, ReportTextStyle.Muted));
            else
            {
                blocks.Add(new ReportTable(
                    headers,
                    buckets.Select(b =>
                    {
                        var cells = new List<string> { b.Start.ToString("yyyy-MM-dd HH:mm") };
                        if (showDebugInfo)
                            cells.Add(((Included(LogLevels.Debug) ? b.Debug : 0) + (Included(LogLevels.Info) ? b.Info : 0)).ToString("N0"));
                        if (showWarn) cells.Add(b.Warn.ToString("N0"));
                        if (showError) cells.Add(b.Error.ToString("N0"));
                        return (IReadOnlyList<string>)cells;
                    }).ToList(),
                    Enumerable.Range(1, headers.Count - 1).ToList()));
                if (stats.Timeline.Count > buckets.Count)
                    blocks.Add(new ReportText(string.Format(labels.TimelineNote, buckets.Count, stats.Timeline.Count),
                        ReportTextStyle.Muted));
            }
            result.Add(new ReportSection(labels.Timeline, blocks));
        }

        if (sections.Contains(ReportSections.Problems))
        {
            var problems = input.Problems.Where(g => Included(g.Level)).Take(Math.Max(0, template.MaxProblems)).ToList();
            ReportBlock block = problems.Count == 0
                ? new ReportText(labels.None, ReportTextStyle.Muted)
                : new ReportTable(
                    [labels.Level, labels.Count, labels.First, labels.Last, labels.Message],
                    problems.Select(g => (IReadOnlyList<string>)
                    [
                        Redact(g.Level),
                        g.Count.ToString("N0"),
                        g.FirstSeen.ToString("yyyy-MM-dd HH:mm"),
                        g.LastSeen.ToString("yyyy-MM-dd HH:mm"),
                        Redact(g.SampleMessage),
                    ]).ToList(),
                    [1]);
            result.Add(new ReportSection(labels.Problems, [block]));
        }

        if (sections.Contains(ReportSections.Samples))
        {
            var lines = input.Entries
                .Where(e => Included(e.Level) && LogLevels.Series(e.Level) is LogLevels.Warn or LogLevels.Error)
                .ToList();
            var shown = lines.Take(Math.Max(0, template.MaxSamples)).ToList();
            var blocks = new List<ReportBlock>
            {
                new ReportText(string.Format(labels.SamplesNote, shown.Count, lines.Count), ReportTextStyle.Muted),
            };
            if (shown.Count > 0)
                blocks.Add(new ReportTable(
                    [labels.Hour, labels.Level, labels.Loggers, labels.Message],
                    shown.Select(e => (IReadOnlyList<string>)
                    [
                        e.Time.ToString("yyyy-MM-dd HH:mm:ss"),
                        Redact(e.Level),
                        Redact(e.Logger),
                        Redact(e.ShortMessage),
                    ]).ToList(),
                    []));
            result.Add(new ReportSection(labels.Samples, blocks));
        }

        if (sections.Contains(ReportSections.Answer) && !string.IsNullOrWhiteSpace(input.AiAnswer))
        {
            result.Add(new ReportSection(labels.Answer,
            [
                new ReportText(labels.AnswerNote, ReportTextStyle.Note),
                new ReportPreformatted(Redact(input.AiAnswer)),
            ]));
        }

        var meta = $"{labels.Generated}: {input.GeneratedAt:yyyy-MM-dd HH:mm} · {labels.Source}: {Redact(input.SourceName)}";
        var title = string.IsNullOrWhiteSpace(template.Title) ? labels.Title : template.Title.Trim();
        var footer = $"{labels.Masked}: {masked:N0}. {labels.Footer}";
        return new AnalysisDocument(
            labels.Lang,
            title,
            meta,
            input.AnonymizationIncomplete ? labels.Incomplete : null,
            result,
            footer,
            masked);
    }

    /// <summary>The HTML file for the template. Kept for callers that only need the HTML.</summary>
    public static AnalysisReportResult Build(ReportTemplate template, AnalysisReportInput input,
                                             AnalysisReportLabels? labels = null)
    {
        var document = Compose(template, input, labels);
        return new AnalysisReportResult(AnalysisReportRenderers.ToHtml(document), document.MaskedValues);
    }

    private static string Cut(string text) =>
        text.Length <= MaxCellChars ? text : text[..MaxCellChars] + "…";
}
