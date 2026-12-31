using System.Net;
using System.Text;
using LogAnalyzer.Models;
using LogAnalyzer.Services.Ai;

namespace LogAnalyzer.Services;

/// <summary>Options for <see cref="IncidentReport"/>.</summary>
public sealed record IncidentReportOptions(
    string Title = "Incident report",
    int MaxGroups = 100,
    bool AnonymizationIncomplete = false);

/// <summary>
/// Self-contained anonymized HTML incident report: no external requests, inline CSS only, CSP
/// <c>default-src 'none'</c>. Every log-derived string is redacted with <see cref="AiRedactor"/>
/// and HTML-escaped before rendering, so log content can never inject markup or script. The
/// header declares how many values were masked and whether anonymization was incomplete;
/// redaction is best-effort and the report says so instead of promising a clean file.
/// </summary>
public static class IncidentReport
{
    public static string Build(
        IReadOnlyList<LogEntry> entries,
        BaselineComparisonResult? comparison = null,
        IncidentReportOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(entries);
        options ??= new IncidentReportOptions();
        var masked = 0;
        string Safe(string? text)
        {
            var (redacted, count) = AiRedactor.Redact(text ?? "");
            masked += count;
            return WebUtility.HtmlEncode(redacted);
        }

        var groups = DuplicateGrouper.Sort(
            DuplicateGrouper.Group(entries), DuplicateGrouper.SortByCount);
        var body = new StringBuilder();
        body.Append("<h2>Summary</h2><ul>");
        body.Append($"<li>Entries: {entries.Count:N0}</li>");
        body.Append($"<li>Signature groups: {groups.Count:N0}</li>");
        if (entries.Count > 0)
            body.Append($"<li>Range: {entries.Min(e => e.Time):yyyy-MM-dd HH:mm:ss} – {entries.Max(e => e.Time):yyyy-MM-dd HH:mm:ss}</li>");
        body.Append("</ul>");

        if (comparison is not null)
        {
            body.Append("<h2>Baseline comparison</h2>");
            AppendDeltas(body, "New signatures", comparison.New, Safe, options.MaxGroups);
            AppendDeltas(body, "Vanished signatures", comparison.Vanished, Safe, options.MaxGroups);
            AppendDeltas(body, "Changed volume", comparison.Shared.Where(d => d.Delta != 0).ToList(), Safe, options.MaxGroups);
        }

        body.Append("<h2>Top signature groups</h2><table><tr><th>Count</th><th>Level</th><th>Logger</th><th>Sample</th><th>First</th><th>Last</th></tr>");
        foreach (var g in groups.Take(Math.Max(0, options.MaxGroups)))
            body.Append($"<tr><td>{g.Count:N0}</td><td>{Safe(g.Representative.Level)}</td><td>{Safe(g.Representative.Logger)}</td>" +
                        $"<td>{Safe(g.Representative.ShortMessage)}</td><td>{g.FirstSeen:yyyy-MM-dd HH:mm:ss}</td><td>{g.LastSeen:yyyy-MM-dd HH:mm:ss}</td></tr>");
        body.Append("</table>");

        var incomplete = options.AnonymizationIncomplete
            ? "<p><strong>Warning: anonymization was incomplete.</strong> Review this file before sharing it.</p>"
            : "";
        return "<!DOCTYPE html><html><head><meta charset=\"utf-8\">" +
               "<meta http-equiv=\"Content-Security-Policy\" content=\"default-src 'none'; style-src 'unsafe-inline'\">" +
               $"<title>{Safe(options.Title)}</title>" +
               "<style>body{font-family:system-ui,sans-serif;margin:2rem}table{border-collapse:collapse}td,th{border:1px solid #999;padding:.3rem .5rem;text-align:left}</style>" +
               $"</head><body><h1>{Safe(options.Title)}</h1>" +
               $"<p>Generated locally by AlyCE Log Analyzer on {DateTime.Now:yyyy-MM-dd HH:mm}. " +
               $"Masked values: {masked:N0}. Redaction is best-effort, not a guarantee: review before sharing.</p>" +
               incomplete + body + "</body></html>";
    }

    private static void AppendDeltas(StringBuilder body, string heading,
        IReadOnlyList<SignatureDelta> rows, Func<string?, string> safe, int max)
    {
        body.Append($"<h3>{WebUtility.HtmlEncode(heading)} ({rows.Count:N0})</h3>");
        if (rows.Count == 0) { body.Append("<p>None.</p>"); return; }
        body.Append("<table><tr><th>Level</th><th>Logger</th><th>Baseline</th><th>Current</th><th>Delta</th><th>Sample</th></tr>");
        foreach (var d in rows.Take(Math.Max(0, max)))
            body.Append($"<tr><td>{safe(d.Level)}</td><td>{safe(d.Logger)}</td><td>{d.BaselineCount:N0}</td>" +
                        $"<td>{d.CurrentCount:N0}</td><td>{d.Delta:+#,##0;-#,##0;0}</td><td>{safe(d.SampleMessage)}</td></tr>");
        body.Append("</table>");
    }
}
