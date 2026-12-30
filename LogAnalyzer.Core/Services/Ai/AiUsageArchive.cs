using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace LogAnalyzer.Services.Ai;

/// <summary>
/// Keeps a copy of the answers the log drops, before they are deleted. Each month has one zip file, and each pruning adds
/// one CSV entry to it, so the copy is never lost even when the log is trimmed often.
/// </summary>
public sealed class AiUsageArchive
{
    private const string Header = "at_utc,provider_id,model,input_tokens,output_tokens,duration_ms";

    private readonly string _folder;

    public AiUsageArchive(string folder)
    {
        _folder = folder;
    }

    /// <summary>The zip file that holds the given month's archive entries (UTC month).</summary>
    public string ZipPathFor(DateTime utc) =>
        Path.Combine(_folder, $"ai-usage-{utc:yyyy-MM}.zip");

    /// <summary>
    /// Adds the answers to the month's zip as one CSV entry. Throws when the zip cannot be written; the caller then keeps
    /// the answers in the database rather than delete them unsaved.
    /// </summary>
    public void Append(IReadOnlyList<AiUsageEvent> events, DateTime nowUtc)
    {
        if (events.Count == 0) return;

        PrivateFiles.EnsurePrivateDirectory(_folder);
        var entryName = $"ai_usage_event_{nowUtc:yyyyMMdd_HHmmss_fffffff}.csv";
        var csv = BuildCsv(events);

        var zipPath = ZipPathFor(nowUtc);
        using var stream = new FileStream(zipPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        PrivateFiles.RestrictFile(zipPath);
        using var zip = new ZipArchive(stream, stream.Length == 0 ? ZipArchiveMode.Create : ZipArchiveMode.Update);
        var entry = zip.CreateEntry(entryName, CompressionLevel.Optimal);
        using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        writer.Write(csv);
    }

    /// <summary>The CSV text: a header line, then one line per answer, timestamps as the database stores them.</summary>
    public static string BuildCsv(IEnumerable<AiUsageEvent> events)
    {
        var builder = new StringBuilder();
        builder.Append(Header).Append("\r\n");
        foreach (var e in events)
        {
            builder.Append(Field(FormatUtc(e.AtUtc))).Append(',')
                   .Append(Field(e.ProviderId)).Append(',')
                   .Append(Field(e.Model)).Append(',')
                   .Append(Field(e.InputTokens?.ToString(CultureInfo.InvariantCulture))).Append(',')
                   .Append(Field(e.OutputTokens?.ToString(CultureInfo.InvariantCulture))).Append(',')
                   .Append(Field(e.DurationMs?.ToString(CultureInfo.InvariantCulture)))
                   .Append("\r\n");
        }

        return builder.ToString();
    }

    /// <summary>
    /// Quotes a CSV field when it holds a comma, a quote or a line break, doubling any quotes
    /// inside it, and defuses a leading formula character the same way the log export does:
    /// provider and model names come from configuration a database import can replace.
    /// </summary>
    private static string Field(string? value)
    {
        if (string.IsNullOrEmpty(value)) return "";
        var escape = LogExport.LooksLikeFormula(value);
        if (!escape && value.IndexOfAny([',', '"', '\r', '\n']) < 0) return value;
        return "\"" + (escape ? "'" : "") + value.Replace("\"", "\"\"") + "\"";
    }

    private static string FormatUtc(DateTime value) =>
        DateTime.SpecifyKind(value, DateTimeKind.Utc).ToString("yyyy-MM-ddTHH:mm:ss.fffffffZ", CultureInfo.InvariantCulture);
}
