using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace LogAnalyzer.Services.Analysis;

/// <summary>The output formats of the log analysis report.</summary>
public enum ReportFormat { Html, Text, Markdown, Pdf }

/// <summary>
/// Turns an <see cref="AnalysisDocument"/> into the bytes of one format. The document is already redacted; each
/// renderer only encodes for its own format (HTML encoding, Markdown escaping, plain text, PDF text).
/// </summary>
public static class AnalysisReportRenderers
{
    public const string ContentSecurityPolicy = "default-src 'none'; style-src 'unsafe-inline'";

    public static (string Extension, string MimeType) Describe(ReportFormat format) => format switch
    {
        ReportFormat.Html => ("html", "text/html"),
        ReportFormat.Text => ("txt", "text/plain"),
        ReportFormat.Markdown => ("md", "text/markdown"),
        ReportFormat.Pdf => ("pdf", "application/pdf"),
        _ => throw new ArgumentOutOfRangeException(nameof(format)),
    };

    /// <summary>The bytes of one format. <paramref name="htmlTemplate"/> is used for HTML only; null means the built-in Standard page.</summary>
    public static byte[] Render(AnalysisDocument document, ReportFormat format, string? htmlTemplate = null) => format switch
    {
        ReportFormat.Html => Encoding.UTF8.GetBytes(ToHtml(document, htmlTemplate)),
        ReportFormat.Text => Encoding.UTF8.GetBytes(ToText(document)),
        ReportFormat.Markdown => Encoding.UTF8.GetBytes(ToMarkdown(document)),
        ReportFormat.Pdf => AnalysisPdf.Render(document),
        _ => throw new ArgumentOutOfRangeException(nameof(format)),
    };

    // ---- HTML

    /// <summary>
    /// The HTML page: the template with its placeholders filled. The sections are the body; the heading, the
    /// warning and the footer are placed by the template. The security header is added after the template's own
    /// <c>&lt;head&gt;</c>, so it is always present, whatever the template says.
    /// </summary>
    public static string ToHtml(AnalysisDocument document, string? htmlTemplate = null)
    {
        var body = new StringBuilder();
        foreach (var section in document.Sections)
        {
            body.Append("<section><h2>").Append(Enc(section.Heading)).Append("</h2>");
            foreach (var block in section.Blocks)
                body.Append(HtmlBlock(block));
            body.Append("</section>");
        }

        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["lang"] = Enc(document.Lang),
            ["title"] = Enc(document.Title),
            ["meta"] = Enc(document.Meta),
            ["warning"] = document.Warning is null ? "" : "<p class=\"warn\">" + Enc(document.Warning) + "</p>",
            ["body"] = body.ToString(),
            ["footer"] = Enc(document.Footer),
        };
        var page = HeadOpen.Replace(
            HtmlTemplates.Fill(htmlTemplate ?? HtmlTemplates.BuiltInHtml(HtmlTemplates.Standard), values),
            m => m.Value + SecurityHead, 1).TrimStart();
        return page.StartsWith("<!doctype", StringComparison.OrdinalIgnoreCase) ? page : "<!DOCTYPE html>\n" + page;
    }

    private static readonly Regex HeadOpen = new(@"<head\b[^>]*>", RegexOptions.IgnoreCase);

    private const string SecurityHead =
        "<meta charset=\"utf-8\">" +
        "<meta http-equiv=\"Content-Security-Policy\" content=\"" + ContentSecurityPolicy + "\">" +
        "<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">" +
        "<meta name=\"referrer\" content=\"no-referrer\">";

    private static string HtmlBlock(ReportBlock block) => block switch
    {
        ReportKeyValues kv => "<dl class=\"kv\">" + string.Concat(kv.Rows.Select(r =>
            $"<dt>{Enc(r.Key)}</dt><dd>{Enc(r.Value)}</dd>")) + "</dl>",
        ReportTable table => HtmlTable(table),
        ReportText text => text.Style switch
        {
            ReportTextStyle.Muted => $"<p class=\"muted\">{Enc(text.Text)}</p>",
            ReportTextStyle.Note => $"<p class=\"note\">{Enc(text.Text)}</p>",
            _ => $"<p>{Enc(text.Text)}</p>",
        },
        ReportPreformatted pre => $"<pre>{Enc(pre.Text)}</pre>",
        _ => "",
    };

    private static string HtmlTable(ReportTable table)
    {
        var sb = new StringBuilder("<table><thead><tr>");
        for (var c = 0; c < table.Headers.Count; c++)
            sb.Append(IsNumeric(table, c) ? "<th class=\"num\">" : "<th>").Append(Enc(table.Headers[c])).Append("</th>");
        sb.Append("</tr></thead><tbody>");
        foreach (var row in table.Rows)
        {
            sb.Append("<tr>");
            for (var c = 0; c < row.Count; c++)
                sb.Append(IsNumeric(table, c) ? "<td class=\"num\">" : "<td>").Append(Enc(row[c])).Append("</td>");
            sb.Append("</tr>");
        }
        return sb.Append("</tbody></table>").ToString();
    }

    // ---- plain text

    public static string ToText(AnalysisDocument document)
    {
        var sb = new StringBuilder();
        sb.AppendLine(Flat(document.Title));
        sb.AppendLine(Flat(document.Meta));
        if (document.Warning is not null) sb.AppendLine(Flat(document.Warning));
        foreach (var section in document.Sections)
        {
            sb.AppendLine();
            sb.AppendLine(Flat(section.Heading));
            sb.AppendLine(new string('=', Math.Max(3, Flat(section.Heading).Length)));
            foreach (var block in section.Blocks)
            {
                switch (block)
                {
                    case ReportKeyValues kv:
                        var width = kv.Rows.Count == 0 ? 0 : kv.Rows.Max(r => Flat(r.Key).Length);
                        foreach (var (key, value) in kv.Rows)
                            sb.AppendLine(Flat(key).PadRight(width) + ": " + Flat(value));
                        break;
                    case ReportTable table:
                        foreach (var line in TableLines(table, int.MaxValue))
                            sb.AppendLine(line);
                        break;
                    case ReportText text:
                        sb.AppendLine(Flat(text.Text));
                        break;
                    case ReportPreformatted pre:
                        foreach (var line in pre.Text.Replace("\r\n", "\n").Split('\n'))
                            sb.AppendLine("    " + line);
                        break;
                }
            }
        }
        sb.AppendLine();
        sb.AppendLine(new string('-', 60));
        sb.AppendLine(Flat(document.Footer));
        return sb.ToString();
    }

    /// <summary>
    /// A fixed-width table. Numeric columns are right-aligned, and the last column is not padded. With a
    /// <paramref name="maxWidth"/>, the last column is shortened with "..." so a line never exceeds it.
    /// </summary>
    internal static IReadOnlyList<string> TableLines(ReportTable table, int maxWidth)
    {
        var columns = table.Headers.Count;
        var headers = table.Headers.Select(Flat).ToArray();
        var rows = table.Rows.Select(r => r.Select(Flat).ToArray()).ToList();
        var widths = new int[columns];
        for (var c = 0; c < columns; c++)
            widths[c] = Math.Max(headers[c].Length, rows.Count == 0 ? 0 : rows.Max(r => c < r.Length ? r[c].Length : 0));

        if (columns > 0 && maxWidth < int.MaxValue)
        {
            var used = widths.Take(columns - 1).Sum() + 2 * (columns - 1);
            widths[columns - 1] = Math.Max(headers[columns - 1].Length, Math.Min(widths[columns - 1], Math.Max(8, maxWidth - used)));
        }

        string Line(IReadOnlyList<string> cells)
        {
            var parts = new List<string>();
            for (var c = 0; c < columns; c++)
            {
                var cell = c < cells.Count ? cells[c] : "";
                if (c == columns - 1 && cell.Length > widths[c]) cell = cell[..Math.Max(0, widths[c] - 3)] + "...";
                var numeric = table.NumericColumns.Contains(c);
                if (c == columns - 1) parts.Add(cell);
                else parts.Add(numeric ? cell.PadLeft(widths[c]) : cell.PadRight(widths[c]));
            }
            return string.Join("  ", parts).TrimEnd();
        }

        var lines = new List<string> { Line(headers) };
        lines.Add(string.Join("  ", Enumerable.Range(0, columns).Select(c => new string('-', widths[c]))).TrimEnd());
        lines.AddRange(rows.Select(r => Line(r)));
        return lines;
    }

    // ---- Markdown

    public static string ToMarkdown(AnalysisDocument document)
    {
        var sb = new StringBuilder();
        sb.Append("# ").Append(MdText(document.Title)).Append("\n\n");
        sb.Append(MdText(document.Meta)).Append("\n\n");
        if (document.Warning is not null)
            sb.Append("> ").Append(MdText(document.Warning)).Append("\n\n");
        foreach (var section in document.Sections)
        {
            sb.Append("## ").Append(MdText(section.Heading)).Append("\n\n");
            foreach (var block in section.Blocks)
            {
                switch (block)
                {
                    case ReportKeyValues kv:
                        foreach (var (key, value) in kv.Rows)
                            sb.Append("- **").Append(MdText(key)).Append(":** ").Append(MdText(value)).Append('\n');
                        sb.Append('\n');
                        break;
                    case ReportTable table:
                        sb.Append(MdTable(table)).Append("\n\n");
                        break;
                    case ReportText text:
                        var body = MdText(text.Text);
                        sb.Append(text.Style == ReportTextStyle.Note ? "*" + body + "*" : body).Append("\n\n");
                        break;
                    case ReportPreformatted pre:
                        var fence = new string('`', Math.Max(3, LongestBacktickRun(pre.Text) + 1));
                        sb.Append(fence).Append('\n').Append(pre.Text.TrimEnd('\r', '\n')).Append('\n').Append(fence).Append("\n\n");
                        break;
                }
            }
        }
        sb.Append("---\n\n").Append(MdText(document.Footer)).Append('\n');
        return sb.ToString();
    }

    private static string MdTable(ReportTable table)
    {
        var sb = new StringBuilder();
        sb.Append("| ").Append(string.Join(" | ", table.Headers.Select((h, c) => MdCell(h)))).Append(" |\n");
        sb.Append("| ").Append(string.Join(" | ", table.Headers.Select((_, c) =>
            table.NumericColumns.Contains(c) ? "---:" : "---"))).Append(" |\n");
        foreach (var row in table.Rows)
            sb.Append("| ").Append(string.Join(" | ", row.Select(MdCell))).Append(" |\n");
        return sb.ToString().TrimEnd('\n');
    }

    /// <summary>A table cell: MdText already escapes the pipe, so the cell only needs the same escaping.</summary>
    private static string MdCell(string value) => MdText(value);

    private static int LongestBacktickRun(string text)
    {
        var longest = 0;
        var run = 0;
        foreach (var ch in text)
        {
            run = ch == '`' ? run + 1 : 0;
            longest = Math.Max(longest, run);
        }
        return longest;
    }

    /// <summary>Escapes the characters Markdown would read as markup, after flattening line breaks.</summary>
    private static string MdText(string text)
    {
        var flat = Flat(text);
        var sb = new StringBuilder(flat.Length + 8);
        foreach (var ch in flat)
        {
            if (ch is '\\' or '`' or '*' or '_' or '[' or ']' or '<' or '>' or '|' or '#' or '~')
                sb.Append('\\');
            sb.Append(ch);
        }
        return sb.ToString();
    }

    // ---- shared helpers

    private static bool IsNumeric(ReportTable table, int column) => table.NumericColumns.Contains(column);

    /// <summary>Line breaks and tabs become single spaces, so a value stays on one line.</summary>
    internal static string Flat(string text) =>
        string.Join(' ', text.Split(['\r', '\n', '\t'], StringSplitOptions.RemoveEmptyEntries)).Trim();

    /// <summary>The stylesheet of a built-in template: the shared stylesheet, then its overrides (later rules win).</summary>
    public static string BuiltInCss(string id) => id switch
    {
        HtmlTemplates.Print => Css + PrintOverrides,
        HtmlTemplates.Compact => Css + CompactOverrides,
        _ => Css,
    };

    private static string Enc(string? text) => WebUtility.HtmlEncode(text ?? "");

    private const string Css =
        "body{font-family:system-ui,Segoe UI,Arial,sans-serif;color:#1d2330;margin:2rem;max-width:1100px}" +
        "h1{font-size:1.5rem;margin:0 0 .25rem}h2{font-size:1.1rem;margin:1.5rem 0 .5rem;border-bottom:1px solid #d9dde5;padding-bottom:.25rem}" +
        ".meta,.muted{color:#5b6475;font-size:.9rem}" +
        ".warn{background:#fff4e5;border-left:4px solid #d97706;padding:.5rem .75rem}" +
        ".note{color:#5b6475;font-style:italic}" +
        "dl.kv{display:grid;grid-template-columns:max-content 1fr;gap:.25rem 1rem;margin:0}dl.kv dt{color:#5b6475}dl.kv dd{margin:0}" +
        "table{border-collapse:collapse;width:100%;font-size:.9rem}th,td{text-align:left;padding:.3rem .5rem;border-bottom:1px solid #eceef2;vertical-align:top}" +
        "th{background:#f5f6f8}.num{text-align:right;white-space:nowrap}" +
        "pre{white-space:pre-wrap;word-break:break-word;background:#f5f6f8;padding:.75rem;border-radius:4px;font-size:.9rem}" +
        "footer{margin-top:2rem;color:#5b6475;font-size:.8rem}" +
        "@media print{body{margin:1cm;max-width:none}h2{break-after:avoid}table,pre{break-inside:auto}}";

    private const string PrintOverrides =
        "body{color:#000;background:#fff;max-width:none;margin:0}" +
        "h2{color:#000;border-bottom:1px solid #000}" +
        "th{background:none;color:#000}table th,table td{border-color:#000}" +
        ".meta,.muted,.note,footer{color:#000}" +
        ".warn{background:none;border:1px solid #000}" +
        "pre{background:none;border:1px solid #000}" +
        "@page{margin:1.5cm}";

    private const string CompactOverrides =
        "body{font-size:.85rem;margin:1rem}" +
        "h1{font-size:1.2rem}h2{font-size:1rem;margin:1rem 0 .35rem}" +
        "table{font-size:.8rem}th,td{padding:.15rem .35rem}" +
        "footer{margin-top:1rem}";
}
