using LogAnalyzer.Models;

namespace LogAnalyzer.Services;

/// <summary>
/// A request from another page to open Log analysis. <see cref="Entries"/>, when set, replace the loaded file as the
/// source: the rows on screen of a watch page. <see cref="Environment"/>, when set, is added to the Explorer filters
/// (the environment chosen on Triage). Read once by the Log analysis page when it opens.
/// </summary>
public sealed record AnalysisHandoff(IReadOnlyList<LogEntry>? Entries, string Label, string? Environment);
