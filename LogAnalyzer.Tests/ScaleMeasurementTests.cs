using System.Diagnostics;
using System.Text;
using LogAnalyzer.Models;
using LogAnalyzer.Models.Query;
using LogAnalyzer.Services;
using Xunit;
using Xunit.Abstractions;

namespace LogAnalyzer.Tests;

/// <summary>
/// Manual calibration of the guardrail constants (<see cref="LoadEstimator.RamBytesPerEntry"/>,
/// <see cref="LoadEstimator.SourceBytesPerEntry"/>) and the query timing targets. Too slow and
/// machine-dependent for CI, so it runs only with <c>LOGANALYZER_MEASURE=1</c>:
/// <c>dotnet test --filter ScaleMeasurementTests --logger "console;verbosity=detailed"</c>.
/// </summary>
public class ScaleMeasurementTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"alyce-measure-{Guid.NewGuid():N}");

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { /* best effort */ }
    }

    private static bool Enabled => Environment.GetEnvironmentVariable("LOGANALYZER_MEASURE") == "1";

    private static readonly string[] Levels = { "INFO", "INFO", "INFO", "INFO", "WARN", "ERROR", "DEBUG" };
    private static readonly string[] Words =
        { "request", "completed", "timeout", "connection", "reset", "payment", "order", "customer", "retry", "cache", "miss", "hit" };

    /// <summary>Deterministic synthetic JSON lines: 40-200 character messages, ~5% with a stack trace.</summary>
    private void Generate(string name, int entries)
    {
        Directory.CreateDirectory(_dir);
        var rnd = new Random(42);
        using var w = new StreamWriter(Path.Combine(_dir, name), false, new UTF8Encoding(false));
        var t = new DateTime(2026, 7, 8, 0, 0, 0, DateTimeKind.Utc);
        for (var i = 0; i < entries; i++)
        {
            var words = rnd.Next(6, 28);
            var msg = new StringBuilder();
            for (var k = 0; k < words; k++) msg.Append(Words[rnd.Next(Words.Length)]).Append(' ');
            msg.Append(i);
            var stack = rnd.Next(20) == 0 ? @"\n   at Some.Namespace.Class.Method() in File.cs:line 42\n   at Other.Method()" : "";
            t = t.AddMilliseconds(rnd.Next(1, 40));
            w.WriteLine($$"""{ "time": "{{t:yyyy-MM-dd HH:mm:ss.ffff}}", "level": "{{Levels[rnd.Next(Levels.Length)]}}", "message": "{{msg}}{{stack}}", "logger": "App.Svc{{rnd.Next(40)}}.Handler", "environment": "env{{rnd.Next(3)}}", "company": "co{{rnd.Next(200)}}" }""");
        }
    }

    [Fact]
    public async Task Measure_ram_per_entry_and_query_timings()
    {
        if (!Enabled) return;

        const int entries = 1_000_000;
        Generate("big.log", entries);
        var bytes = new FileInfo(Path.Combine(_dir, "big.log")).Length;

        GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
        var before = GC.GetTotalMemory(true);

        var store = new LogStore();
        var sw = Stopwatch.StartNew();
        await store.LoadAsync(_dir, includeDebug: true, CancellationToken.None);
        var loadMs = sw.ElapsedMilliseconds;
        Assert.Null(store.LoadError);

        GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
        var after = GC.GetTotalMemory(true);
        var count = store.Entries.Count;
        output.WriteLine($"source: {bytes:N0} B, {count:N0} entries, {(double)bytes / count:F0} source B/entry (assumed {LoadEstimator.SourceBytesPerEntry})");
        output.WriteLine($"steady-state heap: {(after - before) / (double)count:F0} B/entry (assumed {LoadEstimator.RamBytesPerEntry}); load {loadMs:N0} ms");
        output.WriteLine($"last load: accuracy x{store.LastLoad?.EstimateAccuracy:F2}, peak heap delta {store.LastLoad?.HeapBytesPerEntry:F0} B/entry");

        async Task Time(string label, string query)
        {
            var parsed = LogQueryParser.Parse(query);
            Assert.True(parsed.IsValid, parsed.Error);
            var filter = new LogFilter { Query = parsed.Root };
            await store.QueryAsync(filter, CancellationToken.None);           // warm-up (regex compile, JIT)
            var s = Stopwatch.StartNew();
            var r = await store.QueryAsync(filter, CancellationToken.None);
            output.WriteLine($"{label,-40} {s.ElapsedMilliseconds,6} ms  {r.Entries.Count,9:N0} hits");
        }

        await Time("substring: timeout", "timeout");
        await Time("AND of two terms", "timeout AND reset");
        await Time("regex: /timeout \\d+/", "/timeout.*retry/");
        await Time("facet push-down: level:ERROR", "level:ERROR");
        await Time("facet + regex", "level:ERROR AND /timeout.*retry/");
    }
}
