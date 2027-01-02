using System.Globalization;
using System.Text;

namespace LogAnalyzer.Services.Analysis;

/// <summary>
/// A small PDF writer for the log analysis report: A4 pages of text in the three standard Type 1 fonts (Helvetica,
/// Helvetica-Bold, Courier), no images, no compression, no external library. Text is encoded as WinAnsi (Windows-1252),
/// so Latin accents are kept and other characters become "?". The file has a cross-reference table and a trailer, so
/// readers that check the structure accept it.
/// </summary>
public static class AnalysisPdf
{
    private const double PageWidth = 595;
    private const double PageHeight = 842;
    private const double Margin = 50;
    private const double TopY = PageHeight - 60;
    private const double BottomY = 50;

    /// <summary>Characters per line that fit the text width in each face.</summary>
    private const int ProseChars = 92;
    private const int MonoChars = 100;

    private enum Face { Regular, Bold, Mono }

    private sealed record Line(string Text, Face Face, double Size, double SpaceBefore = 0);

    private sealed record Placed(Face Face, double Size, double Y, string Text);

    public static byte[] Render(AnalysisDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        var pages = Paginate(Lines(document));
        return Write(pages, document.Title);
    }

    // ---- layout

    private static List<Line> Lines(AnalysisDocument document)
    {
        var lines = new List<Line>();
        void Add(string text, Face face, double size, double before = 0)
        {
            var parts = Wrap(text, face == Face.Mono ? MonoChars : ProseChars);
            for (var i = 0; i < parts.Count; i++)
                lines.Add(new Line(parts[i], face, size, i == 0 ? before : 0));
        }

        Add(document.Title, Face.Bold, 16);
        Add(document.Meta, Face.Regular, 9, 4);
        if (document.Warning is not null) Add(document.Warning, Face.Bold, 9, 4);

        foreach (var section in document.Sections)
        {
            Add(section.Heading, Face.Bold, 12, 14);
            foreach (var block in section.Blocks)
            {
                switch (block)
                {
                    case ReportKeyValues kv:
                        // Proportional type: no padding, the colon follows each label directly.
                        foreach (var (key, value) in kv.Rows)
                            Add(key + ": " + value, Face.Regular, 10, 2);
                        break;
                    case ReportTable table:
                        foreach (var line in AnalysisReportRenderers.TableLines(table, MonoChars))
                            lines.Add(new Line(line, Face.Mono, 8));
                        break;
                    case ReportText text:
                        Add(text.Text, Face.Regular, 10, 6);
                        break;
                    case ReportPreformatted pre:
                        foreach (var raw in pre.Text.Replace("\r\n", "\n").Split('\n'))
                            Add(raw, Face.Mono, 8, 2);
                        break;
                }
            }
        }

        Add(document.Footer, Face.Regular, 8, 16);
        return lines;
    }

    private static List<List<Placed>> Paginate(IReadOnlyList<Line> lines)
    {
        var pages = new List<List<Placed>>();
        var page = new List<Placed>();
        var y = TopY;
        foreach (var line in lines)
        {
            y -= line.SpaceBefore;
            if (y - line.Size < BottomY)
            {
                pages.Add(page);
                page = new List<Placed>();
                y = TopY;
            }
            if (line.Text.Length > 0)
                page.Add(new Placed(line.Face, line.Size, y, line.Text));
            y -= line.Size * 1.45;
        }
        pages.Add(page);
        return pages;
    }

    /// <summary>Breaks text at spaces into lines of at most <paramref name="width"/> characters.</summary>
    internal static List<string> Wrap(string text, int width)
    {
        var result = new List<string>();
        var current = "";
        foreach (var word0 in text.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ').Split(' '))
        {
            var word = word0;
            while (word.Length > width)
            {
                if (current.Length > 0)
                {
                    result.Add(current);
                    current = "";
                }
                result.Add(word[..width]);
                word = word[width..];
            }
            if (current.Length == 0) current = word;
            else if (current.Length + 1 + word.Length <= width) current += " " + word;
            else
            {
                result.Add(current);
                current = word;
            }
        }
        if (current.Length > 0 || result.Count == 0) result.Add(current);
        return result;
    }

    // ---- PDF objects

    private static byte[] Write(IReadOnlyList<List<Placed>> pages, string title)
    {
        // Object numbers: 1 catalog, 2 page tree, 3-5 fonts, 6 info, then a page and a content stream per page.
        var objects = new List<byte[]>();
        byte[] Ascii(string s) => Encoding.ASCII.GetBytes(s);

        objects.Add(Ascii("<< /Type /Catalog /Pages 2 0 R >>"));
        var kids = string.Join(" ", Enumerable.Range(0, pages.Count).Select(i => $"{7 + 2 * i} 0 R"));
        objects.Add(Ascii($"<< /Type /Pages /Kids [ {kids} ] /Count {pages.Count} >>"));
        objects.Add(Ascii("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>"));
        objects.Add(Ascii("<< /Type /Font /Subtype /Type1 /BaseFont /Courier /Encoding /WinAnsiEncoding >>"));
        objects.Add(Ascii("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica-Bold /Encoding /WinAnsiEncoding >>"));
        var info = new List<byte>(Ascii("<< /Title (")); info.AddRange(Escaped(title)); info.AddRange(Ascii(") /Producer (AlyCE Log Analyzer) /Creator (AlyCE Log Analyzer) >>"));
        objects.Add(info.ToArray());

        foreach (var page in pages)
        {
            var content = ContentStream(page);
            objects.Add(Ascii("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 " +
                              $"{PageWidth.ToString(CultureInfo.InvariantCulture)} {PageHeight.ToString(CultureInfo.InvariantCulture)}] " +
                              "/Resources << /Font << /F1 3 0 R /F2 4 0 R /F3 5 0 R >> >> " +
                              $"/Contents {objects.Count + 2} 0 R >>"));
            var stream = new List<byte>(Ascii($"<< /Length {content.Length} >>\nstream\n"));
            stream.AddRange(content);
            stream.AddRange(Ascii("\nendstream"));
            objects.Add(stream.ToArray());
        }

        using var output = new MemoryStream();
        void Put(byte[] bytes) => output.Write(bytes, 0, bytes.Length);
        Put(Ascii("%PDF-1.4\n%"));
        Put([0xE2, 0xE3, 0xCF, 0xD3]);
        Put(Ascii("\n"));

        var offsets = new List<long>();
        for (var i = 0; i < objects.Count; i++)
        {
            offsets.Add(output.Position);
            Put(Ascii($"{i + 1} 0 obj\n"));
            Put(objects[i]);
            Put(Ascii("\nendobj\n"));
        }

        var xref = output.Position;
        var sb = new StringBuilder();
        sb.Append("xref\n0 ").Append(objects.Count + 1).Append('\n');
        sb.Append("0000000000 65535 f \n");
        foreach (var offset in offsets)
            sb.Append(offset.ToString("D10", CultureInfo.InvariantCulture)).Append(" 00000 n \n");
        sb.Append("trailer\n<< /Size ").Append(objects.Count + 1).Append(" /Root 1 0 R /Info 6 0 R >>\n");
        sb.Append("startxref\n").Append(xref.ToString(CultureInfo.InvariantCulture)).Append("\n%%EOF\n");
        Put(Ascii(sb.ToString()));
        return output.ToArray();
    }

    private static byte[] ContentStream(IEnumerable<Placed> placed)
    {
        var bytes = new List<byte>();
        foreach (var item in placed)
        {
            var font = item.Face switch { Face.Regular => "F1", Face.Mono => "F2", _ => "F3" };
            bytes.AddRange(Encoding.ASCII.GetBytes(
                $"BT /{font} {item.Size.ToString(CultureInfo.InvariantCulture)} Tf " +
                $"1 0 0 1 {Margin.ToString(CultureInfo.InvariantCulture)} {item.Y.ToString("F2", CultureInfo.InvariantCulture)} Tm ("));
            bytes.AddRange(Escaped(item.Text));
            bytes.AddRange(Encoding.ASCII.GetBytes(") Tj ET\n"));
        }
        return bytes.ToArray();
    }

    /// <summary>The text as WinAnsi bytes, with the PDF string delimiters and backslash escaped.</summary>
    private static IEnumerable<byte> Escaped(string text)
    {
        foreach (var ch in text)
        {
            var b = Win1252(ch);
            if (b is (byte)'(' or (byte)')' or (byte)'\\') yield return (byte)'\\';
            yield return b;
        }
    }

    /// <summary>The Windows-1252 byte for a character, or '?' when there is none.</summary>
    internal static byte Win1252(char c)
    {
        if (c < 0x80) return c < 0x20 ? (byte)' ' : (byte)c;
        if (c >= 0xA0 && c <= 0xFF) return (byte)c;
        return c switch
        {
            '€' => 0x80,
            '‚' => 0x82,
            '…' => 0x85,
            '‘' => 0x91,
            '’' => 0x92,
            '“' => 0x93,
            '”' => 0x94,
            '•' => 0x95,
            '–' => 0x96,
            '—' => 0x97,
            _ => (byte)'?',
        };
    }
}
