using System.Text;
using LogAnalyzer.Services;
using Xunit;

namespace LogAnalyzer.Tests;

/// <summary>
/// Priority plan Phase 1: one large file parsed as line-aligned byte ranges must
/// produce exactly the sequential result — same entries, same order.
/// </summary>
public class ParallelParsingTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"alyce-par-{Guid.NewGuid():N}");
    private readonly long _savedMin = LogStore.ParallelParseMinBytes;
    private readonly long _savedRange = LogStore.ParallelParseRangeBytes;

    public ParallelParsingTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        LogStore.ParallelParseMinBytes = _savedMin;
        LogStore.ParallelParseRangeBytes = _savedRange;
        try { Directory.Delete(_dir, recursive: true); } catch { /* best effort */ }
    }

    private static string Line(int i, string level = "INFO") =>
        $$"""{ "time": "2026-07-08 10:{{i / 60 % 60:D2}}:{{i % 60:D2}}.0000", "level": "{{level}}", "message": "entry {{i}} {{new string('x', i % 97)}}", "logger": "A.B{{i % 5}}" }""";

    private async Task<string[]> LoadMessagesAsync(string path, bool parallel)
    {
        // Tiny ranges force many boundaries; a huge threshold forces sequential.
        LogStore.ParallelParseMinBytes = parallel ? 1 : long.MaxValue;
        LogStore.ParallelParseRangeBytes = 512;
        var store = new LogStore();
        await store.LoadFromPathsAsync([path], includeDebug: true, CancellationToken.None);
        Assert.Null(store.LoadError);
        return store.Entries.Select(e => $"{e.Time:o}|{e.Level}|{e.Logger}|{e.Message}").ToArray();
    }

    private async Task AssertEquivalentAsync(string name, byte[] content)
    {
        var path = Path.Combine(_dir, name);
        await File.WriteAllBytesAsync(path, content);
        var sequential = await LoadMessagesAsync(path, parallel: false);
        var ranged = await LoadMessagesAsync(path, parallel: true);
        Assert.Equal(sequential, ranged);
    }

    [Fact]
    public void Default_threshold_is_64_mb()
    {
        // Benchmarks showed files just above the original 8 MB threshold loading
        // slower in parallel, so the shipped default starts at 64 MB; anything
        // smaller takes the sequential path (length < ParallelParseMinBytes).
        Assert.Equal(64L * 1024 * 1024, _savedMin);
    }

    [Fact]
    public async Task Ranges_match_sequential_on_mixed_corpus()
    {
        var sb = new StringBuilder();
        sb.Append('\uFEFF');                       // BOM on the first line
        for (var i = 0; i < 600; i++)
        {
            if (i % 50 == 25) sb.Append('\n');     // empty line
            if (i % 70 == 35) sb.Append("not json at all\n");
            sb.Append(Line(i, i % 11 == 0 ? "ERROR" : "INFO"));
            sb.Append(i % 3 == 0 ? "\r\n" : "\n"); // CRLF and LF mixed
        }
        sb.Append(Line(9999));                     // no trailing newline
        await AssertEquivalentAsync("mixed.log", Encoding.UTF8.GetBytes(sb.ToString()));
    }

    [Fact]
    public async Task Ranges_match_sequential_with_equal_and_out_of_order_times()
    {
        var lines = Enumerable.Range(0, 400)
            .Select(i => Line(i % 7 * 60));        // many equal timestamps, out of order
        await AssertEquivalentAsync("times.log",
            Encoding.UTF8.GetBytes(string.Join("\n", lines) + "\n"));
    }

    [Fact]
    public async Task One_enormous_line_is_discarded_whole_in_both_paths()
    {
        // Longer than the reader's 8 MB line ceiling, with a valid-looking JSON
        // tail that must not surface as its own entry from a later range.
        var huge = new string('y', 9 * 1024 * 1024) + "\n" + Line(1);
        var content = Line(0) + "\n" + huge + "\n" + Line(2) + "\n";
        await AssertEquivalentAsync("huge.log", Encoding.UTF8.GetBytes(content));
    }

    [Fact]
    public async Task Cancellation_stops_a_ranged_load()
    {
        var path = Path.Combine(_dir, "cancel.log");
        await File.WriteAllTextAsync(path,
            string.Join("\n", Enumerable.Range(0, 2000).Select(i => Line(i))));
        LogStore.ParallelParseMinBytes = 1;
        LogStore.ParallelParseRangeBytes = 512;
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var store = new LogStore();
        await store.LoadFromPathsAsync([path], includeDebug: true, cts.Token);
        Assert.NotNull(store.LoadError);
        Assert.Contains("cancel", store.LoadError, StringComparison.OrdinalIgnoreCase);
    }
}
