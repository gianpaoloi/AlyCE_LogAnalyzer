using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Engines;
using LogAnalyzer.Models;
using LogAnalyzer.Services;

namespace LogAnalyzer.Benchmarks;

/// <summary>
/// Deterministic synthetic corpus for duplicate grouping. DuplicatePercent is the share of rows
/// that repeat an earlier template: the first (100 - DuplicatePercent)% of rows are distinct
/// templates, the rest are drawn from those templates with a Zipf distribution, so a few hot
/// messages dominate like in a real incident. Every occurrence carries varying numbers/ids, so
/// the "similar" key must mask them while the "exact" key sees distinct text.
/// </summary>
internal static class DedupCorpus
{
    private static readonly string[] Levels = ["Information", "Warning", "Error", "Debug"];
    private static readonly string[] Loggers =
    [
        "App.Api.Orders", "App.Api.Payments", "App.Worker.Sync", "App.Db.Repository",
        "App.Auth.Session", "App.Cache.Redis", "App.Http.Client", "App.Jobs.Scheduler",
    ];

    public static List<LogEntry> Build(int rows, int duplicatePercent)
    {
        var templates = Math.Max(1, rows * (100 - duplicatePercent) / 100);
        var rnd = new Random(42);
        var entries = new List<LogEntry>(rows);
        var start = new DateTime(2026, 12, 31, 0, 0, 0, DateTimeKind.Utc);

        // Zipf weights over templates: rank r has weight 1/(r+1).
        var cumulative = new double[templates];
        var total = 0.0;
        for (var r = 0; r < templates; r++)
        {
            total += 1.0 / (r + 1);
            cumulative[r] = total;
        }

        for (var i = 0; i < rows; i++)
        {
            int template;
            if (i < templates)
            {
                template = i;
            }
            else
            {
                var pick = rnd.NextDouble() * total;
                template = Array.BinarySearch(cumulative, pick);
                if (template < 0) template = ~template;
                if (template >= templates) template = templates - 1;
            }

            entries.Add(new LogEntry
            {
                Time = start.AddSeconds(i),
                Level = Levels[template % Levels.Length],
                Logger = Loggers[template % Loggers.Length],
                ThreadId = (i % 16).ToString(),
                Message = $"Operation {TemplateName(template)} failed for order {100000 + i % 7} after {i % 7} ms " +
                          $"with code {template % 50} and session '{GuidFrom(i % 7)}'",
                SourceFile = "bench.log",
            });
        }
        return entries;
    }

    // Letters-only template name: the signature masker strips numbers, so templates must
    // differ in words or every template would collapse into one signature.
    private static string TemplateName(int template)
    {
        var name = "";
        var t = template;
        do { name = (char)('a' + t % 26) + name; t /= 26; } while (t > 0);
        return "svc" + name;
    }

    private static string GuidFrom(int i) =>
        $"{i:x8}-1234-4abc-8def-{i % 1000000:D12}";
}

/// <summary>
/// Duplicate grouping on an already-filtered result, warm: signatures/short messages are
/// materialised in setup, so this measures grouping + sort only, as on a repeat Explorer
/// query or a Live regroup. "off" is the no-grouping presentation baseline (rows as-is);
/// it is intentionally trivial, so read the grouping variants in absolute ms/MB, not as a
/// ratio against off.
/// </summary>
[MemoryDiagnoser]
[SimpleJob(RunStrategy.Monitoring, launchCount: 1, warmupCount: 1, iterationCount: 3)]
public class DeduplicationBenchmarks
{
    [Params(10_000, 100_000, 1_000_000)]
    public int Rows { get; set; }

    [Params(0, 50, 90, 99)]
    public int DuplicatePercent { get; set; }

    [Params("off", "similar-first", "similar-count", "exact-first", "exact-count",
            "anyLogger-first", "anyLogger-count")]
    public string Variant { get; set; } = "off";

    private List<LogEntry> _entries = [];

    [GlobalSetup]
    public void Setup()
    {
        _entries = DedupCorpus.Build(Rows, DuplicatePercent);
        // Warm the lazy caches: this class measures grouping, not signature masking.
        foreach (var entry in _entries)
        {
            _ = entry.Signature;
            _ = entry.ShortMessage;
        }
    }

    [Benchmark]
    public int Group()
    {
        if (Variant == "off") return _entries.Count;
        var parts = Variant.Split('-');
        var key = DuplicateGrouper.KeyForCode(parts[0])!.Value;
        var groups = DuplicateGrouper.Group(_entries, key);
        return DuplicateGrouper.Sort(groups, parts[1]).Count;
    }
}

/// <summary>
/// First activation cost: entries are rebuilt fresh before every iteration (not measured),
/// so the lazy Signature/ShortMessage caches are cold and grouping pays the masking pass,
/// as when the user turns grouping on before Triage ever materialised signatures.
/// </summary>
[MemoryDiagnoser]
[SimpleJob(RunStrategy.Monitoring, launchCount: 1, warmupCount: 1, iterationCount: 3)]
public class DeduplicationColdBenchmarks
{
    [Params(10_000, 100_000, 1_000_000)]
    public int Rows { get; set; }

    [Params(0, 90)]
    public int DuplicatePercent { get; set; }

    [Params("similar", "exact", "anyLogger")]
    public string Key { get; set; } = "similar";

    private List<LogEntry> _entries = [];

    [IterationSetup]
    public void FreshEntries() => _entries = DedupCorpus.Build(Rows, DuplicatePercent);

    [Benchmark]
    public int GroupCold()
    {
        var key = DuplicateGrouper.KeyForCode(Key)!.Value;
        return DuplicateGrouper.Group(_entries, key).Count;
    }
}
