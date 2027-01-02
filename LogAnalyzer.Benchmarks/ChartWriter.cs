using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;

namespace LogAnalyzer.Benchmarks;

/// <summary>Turns the BenchmarkDotNet JSON reports into the SVG charts and the markdown table used by the documentation. No dependencies: the SVG is written by hand.</summary>
public static class ChartWriter
{
    private sealed record Row(string Method, Dictionary<string, string> Parameters, double MeanNs, double AllocatedBytes);

    private static readonly string[] Colors = ["#4c8bf5", "#f5883b", "#3fb27f", "#a463f2"];

    public static int Run(string resultsDir, string outDir)
    {
        Directory.CreateDirectory(outDir);
        var load = Read(resultsDir, "LoadScalingBenchmarks");
        var micro = Read(resultsDir, "AnonymizerBenchmarks");
        var parser = Read(resultsDir, "ParserBenchmarks");
        var sizeLoad = Read(resultsDir, "FileSizeLoadBenchmarks");
        var sizeOps = Read(resultsDir, "FileSizeOperationBenchmarks");
        var dedup = Read(resultsDir, "DeduplicationBenchmarks");
        var dedupCold = Read(resultsDir, "DeduplicationColdBenchmarks");
        if (load.Count == 0 && micro.Count == 0 && sizeLoad.Count == 0 && sizeOps.Count == 0 && dedup.Count == 0 && dedupCold.Count == 0)
        {
            Console.Error.WriteLine($"No BenchmarkDotNet *-report-full.json found in {resultsDir}. Run the benchmarks first.");
            return 1;
        }

        var md = new StringBuilder();
        var sizeMd = new StringBuilder();

        if (sizeLoad.Count > 0)
        {
            var sizes = sizeLoad.Select(r => int.Parse(r.Parameters["SizeMb"], CultureInfo.InvariantCulture)).Distinct().Order().ToList();
            List<double?> Series(bool anonymize, Func<Row, double> pick) => sizes.Select(n =>
                sizeLoad.Where(r => r.Parameters["SizeMb"] == n.ToString(CultureInfo.InvariantCulture)
                                    && r.Parameters["Anonymize"].Equals(anonymize.ToString(), StringComparison.OrdinalIgnoreCase))
                        .Select(r => (double?)pick(r)).FirstOrDefault()).ToList();

            var labels = sizes.Select(n => $"{n} MB").ToList();
            var timeOff = Series(false, r => r.MeanNs / 1e9);
            var timeOn = Series(true, r => r.MeanNs / 1e9);
            var allocOff = Series(false, r => r.AllocatedBytes / 1048576.0);
            var allocOn = Series(true, r => r.AllocatedBytes / 1048576.0);
            List<double?> Mbps(List<double?> t) => sizes.Select((n, i) => t[i] is { } s ? (double?)(n / s) : null).ToList();
            var mbpsOff = Mbps(timeOff);
            var mbpsOn = Mbps(timeOn);

            File.WriteAllText(Path.Combine(outDir, "size-load-time.svg"),
                LineChart("Load time by file size", "seconds", "file size", labels, [("Anonymize off", timeOff), ("Anonymize on", timeOn)]));
            File.WriteAllText(Path.Combine(outDir, "size-load-allocations.svg"),
                LineChart("Memory allocated while loading, by file size", "MB (temporary)", "file size", labels, [("Anonymize off", allocOff), ("Anonymize on", allocOn)]));
            File.WriteAllText(Path.Combine(outDir, "size-load-throughput.svg"),
                LineChart("Load throughput by file size", "MB per second", "file size", labels, [("Anonymize off", mbpsOff), ("Anonymize on", mbpsOn)]));

            sizeMd.AppendLine("| File size | Time off (s) | Time on (s) | MB/s off | MB/s on | Allocated off (MB) | Allocated on (MB) |");
            sizeMd.AppendLine("|---:|---:|---:|---:|---:|---:|---:|");
            for (var i = 0; i < sizes.Count; i++)
            {
                if (timeOff[i] is not { } t0 || timeOn[i] is not { } t1 || allocOff[i] is not { } a0 || allocOn[i] is not { } a1) continue;
                sizeMd.AppendLine(string.Create(CultureInfo.InvariantCulture,
                    $"| {sizes[i]} MB | {t0:F2} | {t1:F2} | {sizes[i] / t0:F0} | {sizes[i] / t1:F0} | {a0:F0} | {a1:F0} |"));
            }
            sizeMd.AppendLine();
        }

        if (sizeOps.Count > 0)
        {
            var sizes = sizeOps.Select(r => int.Parse(r.Parameters["SizeMb"], CultureInfo.InvariantCulture)).Distinct().Order().ToList();
            var methods = sizeOps.Select(r => r.Method).Distinct().ToList();
            var labels = sizes.Select(n => $"{n} MB").ToList();
            List<double?> Series(string method, Func<Row, double> pick) => sizes.Select(n =>
                sizeOps.Where(r => r.Method == method && r.Parameters["SizeMb"] == n.ToString(CultureInfo.InvariantCulture))
                       .Select(r => (double?)pick(r)).FirstOrDefault()).ToList();

            var time = methods.Select(m => (m, Series(m, r => r.MeanNs / 1e9))).ToList();
            var alloc = methods.Select(m => (m, Series(m, r => r.AllocatedBytes / 1048576.0))).ToList();
            File.WriteAllText(Path.Combine(outDir, "size-ops-time.svg"),
                LineChart("Operations on a loaded log, by file size", "seconds", "file size", labels, time));
            File.WriteAllText(Path.Combine(outDir, "size-ops-allocations.svg"),
                LineChart("Memory allocated by each operation", "MB (temporary)", "file size", labels, alloc));

            sizeMd.AppendLine("| Operation | " + string.Join(" | ", labels.Select(l => $"{l} time (s) / alloc (MB)")) + " |");
            sizeMd.AppendLine("|---|" + string.Concat(labels.Select(_ => "---:|")));
            for (var m = 0; m < methods.Count; m++)
                sizeMd.AppendLine($"| {methods[m]} | " + string.Join(" | ", sizes.Select((_, i) =>
                    string.Create(CultureInfo.InvariantCulture, $"{time[m].Item2[i]:F2} / {alloc[m].Item2[i]:F0}"))) + " |");
            sizeMd.AppendLine();
        }

        if (load.Count > 0)
        {
            var sizes = load.Select(r => int.Parse(r.Parameters["Lines"], CultureInfo.InvariantCulture)).Distinct().Order().ToList();
            List<double?> Series(bool anonymize, Func<Row, double> pick) => sizes.Select(n =>
                load.Where(r => r.Parameters["Lines"] == n.ToString(CultureInfo.InvariantCulture)
                                && r.Parameters["Anonymize"].Equals(anonymize.ToString(), StringComparison.OrdinalIgnoreCase))
                    .Select(r => (double?)pick(r)).FirstOrDefault()).ToList();

            var labels = sizes.Select(n => n >= 1_000_000 ? $"{n / 1_000_000}M" : $"{n / 1000}k").ToList();
            var timeOff = Series(false, r => r.MeanNs / 1e9);
            var timeOn = Series(true, r => r.MeanNs / 1e9);
            var allocOff = Series(false, r => r.AllocatedBytes / 1048576.0);
            var allocOn = Series(true, r => r.AllocatedBytes / 1048576.0);

            File.WriteAllText(Path.Combine(outDir, "load-time.svg"),
                LineChart("Load time by log size", "seconds", "lines in the log", labels, [("Anonymize off", timeOff), ("Anonymize on", timeOn)]));
            File.WriteAllText(Path.Combine(outDir, "load-allocations.svg"),
                LineChart("Memory allocated while loading", "MB (temporary)", "lines in the log", labels, [("Anonymize off", allocOff), ("Anonymize on", allocOn)]));

            md.AppendLine("| Lines | Time off (s) | Time on (s) | Time × | Allocated off (MB) | Allocated on (MB) | Allocated × |");
            md.AppendLine("|---:|---:|---:|---:|---:|---:|---:|");
            for (var i = 0; i < sizes.Count; i++)
            {
                if (timeOff[i] is not { } t0 || timeOn[i] is not { } t1 || allocOff[i] is not { } a0 || allocOn[i] is not { } a1) continue;
                md.AppendLine(string.Create(CultureInfo.InvariantCulture,
                    $"| {sizes[i]:N0} | {t0:F2} | {t1:F2} | {t1 / t0:F1}× | {a0:F0} | {a1:F0} | {a1 / a0:F1}× |"));
            }
            md.AppendLine();
        }

        if (micro.Count > 0)
        {
            var methods = micro.Select(r => r.Method).Distinct().ToList();
            List<double?> Series(string rules, Func<Row, double> pick) => methods.Select(m =>
                micro.Where(r => r.Method == m && r.Parameters["ExampleRules"].Equals(rules, StringComparison.OrdinalIgnoreCase))
                     .Select(r => (double?)pick(r)).FirstOrDefault()).ToList();

            var nsEmpty = Series("False", r => r.MeanNs);
            var nsExample = Series("True", r => r.MeanNs);
            var bytesEmpty = Series("False", r => r.AllocatedBytes);
            var bytesExample = Series("True", r => r.AllocatedBytes);

            File.WriteAllText(Path.Combine(outDir, "text-time.svg"),
                BarChart("Anonymizing one text, by kind of message", "nanoseconds per call", methods, [("Empty rules", nsEmpty), ("Example rules", nsExample)]));
            File.WriteAllText(Path.Combine(outDir, "text-allocations.svg"),
                BarChart("Memory allocated per call", "bytes per call", methods, [("Empty rules", bytesEmpty), ("Example rules", bytesExample)]));

            md.AppendLine("| Message | Time, empty rules (ns) | Time, example rules (ns) | Allocated, empty (B) | Allocated, example (B) |");
            md.AppendLine("|---|---:|---:|---:|---:|");
            for (var i = 0; i < methods.Count; i++)
                md.AppendLine(string.Create(CultureInfo.InvariantCulture,
                    $"| {methods[i]} | {nsEmpty[i]:F0} | {nsExample[i]:F0} | {bytesEmpty[i]:F0} | {bytesExample[i]:F0} |"));
            md.AppendLine();
        }

        if (parser.Count > 0)
        {
            md.AppendLine("| Parsing one line | Time (ns) | Allocated (B) |");
            md.AppendLine("|---|---:|---:|");
            foreach (var r in parser.OrderBy(r => r.Parameters["Anonymize"]))
                md.AppendLine(string.Create(CultureInfo.InvariantCulture,
                    $"| Anonymize {(r.Parameters["Anonymize"].Equals("True", StringComparison.OrdinalIgnoreCase) ? "on" : "off")} | {r.MeanNs:F0} | {r.AllocatedBytes:F0} |"));
        }

        if (dedup.Count > 0 || dedupCold.Count > 0) DedupOutputs(dedup, dedupCold, outDir);
        if (md.Length > 0) File.WriteAllText(Path.Combine(outDir, "results.md"), md.ToString());
        if (sizeMd.Length > 0) File.WriteAllText(Path.Combine(outDir, "results-size.md"), sizeMd.ToString());
        Console.WriteLine(md);
        Console.WriteLine(sizeMd);
        Console.WriteLine($"Charts written to {Path.GetFullPath(outDir)}");
        return 0;
    }

    private static List<Row> Read(string dir, string benchmarkClass)
    {
        var rows = new List<Row>();
        foreach (var file in Directory.GetFiles(dir, $"*.{benchmarkClass}-report-full.json"))
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(file));
            foreach (var b in doc.RootElement.GetProperty("Benchmarks").EnumerateArray())
            {
                var parameters = (b.TryGetProperty("Parameters", out var p) ? p.GetString() ?? "" : "")
                    .Split('&', StringSplitOptions.RemoveEmptyEntries)
                    .Select(x => x.Split('=', 2)).Where(x => x.Length == 2)
                    .ToDictionary(x => x[0], x => x[1]);
                rows.Add(new Row(b.GetProperty("Method").GetString() ?? "", parameters,
                    b.GetProperty("Statistics").GetProperty("Mean").GetDouble(),
                    b.GetProperty("Memory").GetProperty("BytesAllocatedPerOperation").GetDouble()));
            }
        }

        return rows;
    }

    private const int W = 760, H = 420, Left = 78, Right = 24, Top = 56, Bottom = 86;

    private static string Fmt(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);

    private static double NiceMax(double max)
    {
        if (max <= 0) return 1;
        var pow = Math.Pow(10, Math.Floor(Math.Log10(max)));
        foreach (var m in new[] { 1, 2, 2.5, 5, 10 }) if (m * pow >= max) return m * pow;
        return 10 * pow;
    }

    /// <summary>Opens the SVG with the background, title, optional subtitle and axis labels. The grid is drawn by the caller.</summary>
    private static void Frame(string title, string subtitle, string yLabel, string xLabel, out StringBuilder sb)
    {
        sb = new StringBuilder();
        sb.Append(CultureInfo.InvariantCulture, $"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 {W} {H}\" width=\"{W}\" height=\"{H}\" font-family=\"Segoe UI, Arial, sans-serif\" font-size=\"12\">\n");
        sb.Append(CultureInfo.InvariantCulture, $"<rect width=\"{W}\" height=\"{H}\" fill=\"#ffffff\"/>\n");
        sb.Append(CultureInfo.InvariantCulture, $"<text x=\"{W / 2}\" y=\"26\" text-anchor=\"middle\" font-size=\"16\" font-weight=\"600\" fill=\"#222\">{WebUtility.HtmlEncode(title)}</text>\n");
        if (subtitle.Length > 0)
            sb.Append(CultureInfo.InvariantCulture, $"<text x=\"{W / 2}\" y=\"44\" text-anchor=\"middle\" fill=\"#555\">{WebUtility.HtmlEncode(subtitle)}</text>\n");
        var plotH = H - Top - Bottom;
        sb.Append(CultureInfo.InvariantCulture, $"<text x=\"16\" y=\"{Top + plotH / 2}\" transform=\"rotate(-90 16 {Top + plotH / 2})\" text-anchor=\"middle\" fill=\"#555\">{WebUtility.HtmlEncode(yLabel)}</text>\n");
        if (xLabel.Length > 0)
            sb.Append(CultureInfo.InvariantCulture, $"<text x=\"{(Left + W - Right) / 2}\" y=\"{H - 36}\" text-anchor=\"middle\" fill=\"#555\">{WebUtility.HtmlEncode(xLabel)}</text>\n");
    }

    private static void Header(string title, string yLabel, string xLabel, double yMax, out StringBuilder sb)
    {
        Frame(title, "", yLabel, xLabel, out sb);
        var plotH = H - Top - Bottom;
        for (var i = 0; i <= 5; i++)
        {
            var y = Top + plotH - plotH * i / 5.0;
            sb.Append(CultureInfo.InvariantCulture, $"<line x1=\"{Left}\" y1=\"{Fmt(y)}\" x2=\"{W - Right}\" y2=\"{Fmt(y)}\" stroke=\"#e3e3e3\"/>\n");
            sb.Append(CultureInfo.InvariantCulture, $"<text x=\"{Left - 8}\" y=\"{Fmt(y + 4)}\" text-anchor=\"end\" fill=\"#555\">{Fmt(yMax * i / 5)}</text>\n");
        }
    }

    /// <summary>Line chart on a log10 value axis, one decade per gridline. Used when the series span several orders of magnitude.</summary>
    private static string LogLineChart(string title, string subtitle, string yLabel, string xLabel, IReadOnlyList<string> categories,
                                       IReadOnlyList<(string Name, List<double?> Values)> series)
    {
        var positive = series.SelectMany(s => s.Values).Where(v => v is > 0).Select(v => v!.Value).ToList();
        var lo = Math.Pow(10, Math.Floor(Math.Log10(positive.Count > 0 ? positive.Min() : 1)));
        var hi = Math.Pow(10, Math.Ceiling(Math.Log10(positive.Count > 0 ? positive.Max() : 10)));
        if (hi <= lo) hi = lo * 10;
        var decades = (int)Math.Round(Math.Log10(hi / lo));
        Frame(title, subtitle, yLabel, xLabel, out var sb);
        var plotW = W - Left - Right;
        var plotH = H - Top - Bottom;
        double X(int i) => Left + plotW * (i + 0.5) / categories.Count;
        double Y(double v) => Top + plotH - plotH * (Math.Log10(v) - Math.Log10(lo)) / (Math.Log10(hi) - Math.Log10(lo));

        for (var d = 0; d <= decades; d++)
        {
            var v = lo * Math.Pow(10, d);
            var y = Y(v);
            sb.Append(CultureInfo.InvariantCulture, $"<line x1=\"{Left}\" y1=\"{Fmt(y)}\" x2=\"{W - Right}\" y2=\"{Fmt(y)}\" stroke=\"#e3e3e3\"/>\n");
            sb.Append(CultureInfo.InvariantCulture, $"<text x=\"{Left - 8}\" y=\"{Fmt(y + 4)}\" text-anchor=\"end\" fill=\"#555\">{v.ToString("#,0.##", CultureInfo.InvariantCulture)}</text>\n");
        }

        for (var i = 0; i < categories.Count; i++)
            sb.Append(CultureInfo.InvariantCulture, $"<text x=\"{Fmt(X(i))}\" y=\"{Top + plotH + 18}\" text-anchor=\"middle\" fill=\"#555\">{WebUtility.HtmlEncode(categories[i])}</text>\n");

        for (var s = 0; s < series.Count; s++)
        {
            var color = Colors[s % Colors.Length];
            var points = series[s].Values.Select((v, i) => (v, i)).Where(p => p.v is > 0).ToList();
            sb.Append($"<polyline fill=\"none\" stroke=\"{color}\" stroke-width=\"2.5\" points=\"{string.Join(" ", points.Select(p => $"{Fmt(X(p.i))},{Fmt(Y(p.v!.Value))}"))}\"/>\n");
            foreach (var (v, i) in points)
            {
                var isHighest = series.All(o => o.Values[i] is not { } ov || ov <= v!.Value);
                var label = v!.Value >= 100 ? v.Value.ToString("#,0", CultureInfo.InvariantCulture) : Fmt(v.Value);
                sb.Append(CultureInfo.InvariantCulture, $"<circle cx=\"{Fmt(X(i))}\" cy=\"{Fmt(Y(v.Value))}\" r=\"4\" fill=\"{color}\"/>\n");
                sb.Append(CultureInfo.InvariantCulture, $"<text x=\"{Fmt(X(i))}\" y=\"{Fmt(isHighest ? Y(v.Value) - 9 : Y(v.Value) + 18)}\" text-anchor=\"middle\" font-size=\"11\" fill=\"{color}\">{label}</text>\n");
            }
        }

        Legend(sb, series.Select(s => s.Name).ToList());
        return sb.Append("</svg>\n").ToString();
    }

    /// <summary>Duplicate grouping: the warm similar-first time and allocation charts by duplicate share, and the full tables.</summary>
    private static void DedupOutputs(List<Row> warm, List<Row> cold, string outDir)
    {
        var md = new StringBuilder();
        var inv = CultureInfo.InvariantCulture;
        string[] variantOrder = ["similar-first", "similar-count", "exact-first", "exact-count", "anyLogger-first", "anyLogger-count"];

        if (warm.Count > 0)
        {
            var rowCounts = warm.Select(r => int.Parse(r.Parameters["Rows"], inv)).Distinct().Order().ToList();
            var shares = warm.Select(r => int.Parse(r.Parameters["DuplicatePercent"], inv)).Distinct().Order().ToList();
            Row? Find(int n, int p, string variant) => warm.FirstOrDefault(r =>
                r.Parameters["Rows"] == n.ToString(inv) && r.Parameters["DuplicatePercent"] == p.ToString(inv) && r.Parameters["Variant"] == variant);
            double? Pick(int n, int p, string variant, Func<Row, double> pick) => Find(n, p, variant) is { } r ? pick(r) : null;
            string Cell(int n, int p, string variant)
            {
                var r = Find(n, p, variant);
                if (r is null) return "-";
                var ms = r.MeanNs / 1e6;
                var mb = r.AllocatedBytes / 1048576.0;
                return string.Create(inv, $"{(ms < 10 ? ms.ToString("0.0", inv) : ms.ToString("#,0", inv))} ms / {(mb < 10 ? mb.ToString("0.00", inv) : mb.ToString("0.0", inv))} MB");
            }

            var labels = shares.Select(p => $"{p}%").ToList();
            var timeSeries = new List<(string Name, List<double?> Values)>();
            var allocSeries = new List<(string Name, List<double?> Values)>();
            foreach (var n in rowCounts)
            {
                var name = $"{n.ToString("#,0", inv)} rows";
                timeSeries.Add((name, shares.Select(p => Pick(n, p, "similar-first", r => r.MeanNs / 1e6)).ToList()));
                allocSeries.Add((name, shares.Select(p => Pick(n, p, "similar-first", r => r.AllocatedBytes / 1048576.0)).ToList()));
            }

            const string subtitle = "Warm similar-first grouping; grouping off measured ~0 ms / 0 MB";
            File.WriteAllText(Path.Combine(outDir, "dedup-grouping-time.svg"),
                LogLineChart("Duplicate grouping time by duplicate share", subtitle, "ms per grouping pass (log scale)", "duplicate rows", labels, timeSeries));
            File.WriteAllText(Path.Combine(outDir, "dedup-grouping-allocations.svg"),
                LogLineChart("Duplicate grouping allocations by duplicate share", subtitle, "MB allocated per grouping pass (log scale)", "duplicate rows", labels, allocSeries));

            foreach (var n in rowCounts)
            {
                var variants = variantOrder.Where(v => warm.Any(r => r.Parameters["Variant"] == v)).ToList();
                md.AppendLine($"### {n.ToString("#,0", inv)} rows");
                md.AppendLine();
                md.AppendLine("| Duplicates | " + string.Join(" | ", variants) + " |");
                md.AppendLine("|---:|" + string.Concat(variants.Select(_ => "---:|")));
                foreach (var p in shares)
                    md.AppendLine($"| {p}% | " + string.Join(" | ", variants.Select(v => Cell(n, p, v))) + " |");
                md.AppendLine();
            }
        }

        if (cold.Count > 0)
        {
            string[] keys = ["similar", "exact", "anyLogger"];
            md.AppendLine("### Cold first activation");
            md.AppendLine();
            md.AppendLine("| Rows | Duplicates | similar | exact | anyLogger |");
            md.AppendLine("|---:|---:|---:|---:|---:|");
            foreach (var n in cold.Select(r => int.Parse(r.Parameters["Rows"], inv)).Distinct().Order())
            foreach (var p in cold.Select(r => int.Parse(r.Parameters["DuplicatePercent"], inv)).Distinct().Order())
            {
                string ColdCell(string key)
                {
                    var r = cold.FirstOrDefault(x => x.Parameters["Rows"] == n.ToString(inv) && x.Parameters["DuplicatePercent"] == p.ToString(inv) && x.Parameters["Key"] == key);
                    if (r is null) return "-";
                    var ms = r.MeanNs / 1e6;
                    var mb = r.AllocatedBytes / 1048576.0;
                    return string.Create(inv, $"{(ms < 10 ? ms.ToString("0.0", inv) : ms.ToString("#,0", inv))} ms / {(mb < 10 ? mb.ToString("0.00", inv) : mb.ToString("0.0", inv))} MB");
                }
                md.AppendLine($"| {n.ToString("#,0", inv)} | {p}% | " + string.Join(" | ", keys.Select(ColdCell)) + " |");
            }
            md.AppendLine();
        }

        File.WriteAllText(Path.Combine(outDir, "results-dedup.md"), md.ToString());
    }

    private static void Legend(StringBuilder sb, IReadOnlyList<string> names)
    {
        var x = Left;
        for (var i = 0; i < names.Count; i++)
        {
            sb.Append(CultureInfo.InvariantCulture, $"<rect x=\"{x}\" y=\"{H - 20}\" width=\"12\" height=\"12\" fill=\"{Colors[i % Colors.Length]}\"/>");
            sb.Append(CultureInfo.InvariantCulture, $"<text x=\"{x + 18}\" y=\"{H - 10}\" fill=\"#333\">{WebUtility.HtmlEncode(names[i])}</text>\n");
            x += 40 + names[i].Length * 7;
        }
    }

    private static string LineChart(string title, string yLabel, string xLabel, IReadOnlyList<string> categories,
                                    IReadOnlyList<(string Name, List<double?> Values)> series)
    {
        var yMax = NiceMax(series.SelectMany(s => s.Values).Where(v => v.HasValue).Select(v => v!.Value).DefaultIfEmpty(1).Max());
        Header(title, yLabel, xLabel, yMax, out var sb);
        var plotW = W - Left - Right;
        var plotH = H - Top - Bottom;
        double X(int i) => Left + plotW * (i + 0.5) / categories.Count;
        double Y(double v) => Top + plotH - plotH * v / yMax;

        for (var i = 0; i < categories.Count; i++)
            sb.Append(CultureInfo.InvariantCulture, $"<text x=\"{Fmt(X(i))}\" y=\"{Top + plotH + 18}\" text-anchor=\"middle\" fill=\"#555\">{WebUtility.HtmlEncode(categories[i])}</text>\n");

        for (var s = 0; s < series.Count; s++)
        {
            var color = Colors[s % Colors.Length];
            var points = series[s].Values.Select((v, i) => (v, i)).Where(p => p.v.HasValue).ToList();
            sb.Append($"<polyline fill=\"none\" stroke=\"{color}\" stroke-width=\"2.5\" points=\"{string.Join(" ", points.Select(p => $"{Fmt(X(p.i))},{Fmt(Y(p.v!.Value))}"))}\"/>\n");
            foreach (var (v, i) in points)
            {
                // The label goes above the point when this series is the highest at that size and below otherwise;
                // a fixed side per series made the labels of two crossing or close lines overlap.
                var isHighest = series.All(o => o.Values[i] is not { } ov || ov <= v!.Value);
                sb.Append($"<circle cx=\"{Fmt(X(i))}\" cy=\"{Fmt(Y(v!.Value))}\" r=\"4\" fill=\"{color}\"/>\n");
                sb.Append($"<text x=\"{Fmt(X(i))}\" y=\"{Fmt(isHighest ? Y(v.Value) - 9 : Y(v.Value) + 18)}\" text-anchor=\"middle\" font-size=\"11\" fill=\"{color}\">{Fmt(v.Value)}</text>\n");
            }
        }

        Legend(sb, series.Select(s => s.Name).ToList());
        return sb.Append("</svg>\n").ToString();
    }

    private static string BarChart(string title, string yLabel, IReadOnlyList<string> groups,
                                   IReadOnlyList<(string Name, List<double?> Values)> series)
    {
        var yMax = NiceMax(series.SelectMany(s => s.Values).Where(v => v.HasValue).Select(v => v!.Value).DefaultIfEmpty(1).Max());
        Header(title, yLabel, "", yMax, out var sb);
        var plotW = W - Left - Right;
        var plotH = H - Top - Bottom;
        var groupW = plotW / (double)groups.Count;
        var barW = groupW * 0.8 / series.Count;

        for (var g = 0; g < groups.Count; g++)
        {
            var gx = Left + groupW * g + groupW * 0.1;
            for (var s = 0; s < series.Count; s++)
            {
                if (series[s].Values[g] is not { } v) continue;
                var h = plotH * v / yMax;
                var x = gx + barW * s;
                sb.Append($"<rect x=\"{Fmt(x)}\" y=\"{Fmt(Top + plotH - h)}\" width=\"{Fmt(barW - 2)}\" height=\"{Fmt(h)}\" fill=\"{Colors[s % Colors.Length]}\"/>\n");
                sb.Append($"<text x=\"{Fmt(x + barW / 2 - 1)}\" y=\"{Fmt(Top + plotH - h - 4)}\" text-anchor=\"middle\" font-size=\"10\" fill=\"#333\">{Fmt(Math.Round(v))}</text>\n");
            }

            var cx = Left + groupW * (g + 0.5);
            sb.Append($"<text x=\"{Fmt(cx)}\" y=\"{Top + plotH + 14}\" text-anchor=\"end\" transform=\"rotate(-30 {Fmt(cx)} {Top + plotH + 14})\" fill=\"#555\">{WebUtility.HtmlEncode(groups[g])}</text>\n");
        }

        Legend(sb, series.Select(s => s.Name).ToList());
        return sb.Append("</svg>\n").ToString();
    }
}
