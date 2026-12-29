using System.Text;
using LogAnalyzer.Models;
using LogAnalyzer.Models.Query;
using LogAnalyzer.Services;
using Xunit;

namespace LogAnalyzer.Tests;

/// <summary>
/// A2 (progressive publishing, cancel-keeps-partial, byte progress) and B2 (parallel
/// cancellable query, regex timeout counting, Live query grammar).
/// </summary>
public class ProgressiveLoadAndQueryTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"alyce-tests-{Guid.NewGuid():N}");

    public ProgressiveLoadAndQueryTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { /* best effort */ }
    }

    private static string Line(int second, string level, string message) =>
        $$"""{ "time": "2026-07-08 10:{{second / 60:D2}}:{{second % 60:D2}}.0000", "level": "{{level}}", "message": "{{message}}", "logger": "A.B" }""";

    private void WriteLog(string name, int count, Func<int, string> line)
    {
        var lines = Enumerable.Range(0, count).Select(line).ToArray();
        File.WriteAllLines(Path.Combine(_dir, name), lines, new UTF8Encoding(false));
    }

    [Fact]
    public async Task A_long_load_publishes_partial_snapshots_then_a_final_one()
    {
        for (var f = 0; f < 20; f++)
            WriteLog($"f{f:D2}.log", 2_000, i => Line(i, "INFO", $"file{f}-line{i}"));

        var store = new LogStore { PartialPublishInterval = TimeSpan.Zero };
        var snapshots = new List<(bool Partial, int Count, long Version)>();
        store.DatasetChanged += () =>
        {
            lock (snapshots) snapshots.Add((store.IsPartial, store.Entries.Count, store.DatasetVersion));
        };

        await store.LoadAsync(_dir, includeDebug: false, CancellationToken.None);

        Assert.Null(store.LoadError);
        Assert.False(store.IsPartial);
        Assert.Equal(40_000, store.Entries.Count);
        Assert.Contains(snapshots, s => s.Partial && s.Count is > 0 and < 40_000);
        Assert.False(snapshots[^1].Partial);
        // Versions only ever move forward, so a query can tell its snapshot was superseded.
        Assert.Equal(snapshots.Select(s => s.Version).OrderBy(v => v), snapshots.Select(s => s.Version));
        Assert.True(store.DatasetVersion > 1);
    }

    [Fact]
    public async Task Cancelling_after_the_first_partial_publish_keeps_the_partial_dataset()
    {
        for (var f = 0; f < 40; f++)
            WriteLog($"f{f:D2}.log", 5_000, i => Line(i, "INFO", $"file{f}-line{i}"));

        var store = new LogStore { PartialPublishInterval = TimeSpan.Zero };
        store.DatasetChanged += () =>
        {
            if (store.IsPartial) store.CancelLoad();
        };

        await store.LoadAsync(_dir, includeDebug: false, CancellationToken.None);

        Assert.True(store.IsLoaded);
        Assert.True(store.IsPartial);
        Assert.InRange(store.Entries.Count, 1, 199_999);
        Assert.Contains("partial", store.LoadError);
    }

    [Fact]
    public async Task Cancelling_before_any_publish_leaves_the_previous_dataset_in_place()
    {
        WriteLog("a.log", 1, _ => Line(0, "INFO", "keep me"));
        var store = new LogStore();
        await store.LoadAsync(_dir, includeDebug: false, CancellationToken.None);

        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await store.LoadAsync(_dir, includeDebug: false, cts.Token);

        Assert.Equal("Load cancelled.", store.LoadError);
        Assert.False(store.IsPartial);
        Assert.Equal(new[] { "keep me" }, store.Entries.Select(e => e.Message));
    }

    [Fact]
    public async Task Byte_progress_reaches_the_total_source_size()
    {
        WriteLog("a.log", 5_000, i => Line(i, "INFO", $"line{i}"));
        WriteLog("b.log", 5_000, i => Line(i, "ERROR", $"line{i}"));

        var store = new LogStore();
        await store.LoadAsync(_dir, includeDebug: false, CancellationToken.None);

        var total = Directory.GetFiles(_dir).Sum(f => new FileInfo(f).Length);
        Assert.Equal(total, store.BytesTotal);
        Assert.Equal(store.BytesTotal, store.BytesRead);
    }

    [Fact]
    public async Task The_parallel_query_agrees_with_the_serial_one()
    {
        // 60k entries crosses both the facet-index and parallel-scan thresholds.
        for (var f = 0; f < 3; f++)
            WriteLog($"f{f}.log", 20_000, i => Line(i, i % 10 == 0 ? "ERROR" : "INFO",
                                                    i % 7 == 0 ? $"timeout {f}-{i}" : $"ok {f}-{i}"));

        var store = new LogStore();
        await store.LoadAsync(_dir, includeDebug: false, CancellationToken.None);

        var parsed = LogQueryParser.Parse("level:ERROR AND timeout");
        Assert.True(parsed.IsValid);
        var filter = new LogFilter { Query = parsed.Root };

        var serial = store.Query(filter).Select(e => e.Message).ToList();
        var result = await store.QueryAsync(filter, CancellationToken.None);

        Assert.NotEmpty(serial);
        Assert.Equal(serial, result.Entries.Select(e => e.Message));
        Assert.Equal(store.DatasetVersion, result.DatasetVersion);
        Assert.False(result.IsPartial);
        Assert.Equal(0, result.RegexTimeouts);
    }

    [Fact]
    public async Task The_parallel_query_honours_cancellation()
    {
        WriteLog("a.log", 100, i => Line(i, "INFO", $"line{i}"));
        var store = new LogStore();
        await store.LoadAsync(_dir, includeDebug: false, CancellationToken.None);

        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => store.QueryAsync(new LogFilter(), cts.Token));
    }

    [Fact]
    public void Regex_timeouts_are_counted_and_eventually_refuse_the_query()
    {
        // The lookahead forces the classic engine, where (a+)+$ on a near-miss is catastrophic
        // and the 100 ms per-match timeout is what bounds it.
        var parsed = LogQueryParser.Parse("/(?=a)(a+)+$/");
        Assert.True(parsed.IsValid);
        var filter = new LogFilter { Query = parsed.Root };
        var entry = new LogEntry { Level = "INFO", Message = new string('a', 40) + "b" };

        var stats = new QueryEvaluationStats();
        Assert.False(filter.Matches(entry, stats));
        Assert.Equal(1, stats.RegexTimeouts);

        for (var i = 0; i < QueryEvaluationStats.MaxRegexTimeouts; i++) stats.NoteRegexTimeout();
        Assert.Throws<QueryTooSlowException>(() => stats.ThrowIfTooSlow());
    }

    [Fact]
    public void The_live_buffer_understands_the_explorer_query_grammar()
    {
        var buffer = new LiveEntryBuffer { TextFilter = "level:ERROR AND timeout" };
        Assert.Null(buffer.QueryError);

        buffer.Ingest(new[]
        {
            new LogEntry { Level = "ERROR", Message = "timeout after 30s", Logger = "A.B" },
            new LogEntry { Level = "INFO", Message = "timeout after 30s", Logger = "A.B" },
            new LogEntry { Level = "ERROR", Message = "disk full", Logger = "A.B" },
        });
        buffer.Rebuild(new LiveDisplayFilter(
            Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>(), null, buffer.TextFilter));

        Assert.Equal(new[] { "timeout after 30s" }, buffer.Snapshot.Select(e => e.Message));
        Assert.Equal("ERROR", buffer.Snapshot[0].Level);
    }

    [Fact]
    public void An_invalid_live_query_keeps_the_previous_filter_and_reports_itself()
    {
        var buffer = new LiveEntryBuffer { TextFilter = "timeout" };
        buffer.TextFilter = "level:ERROR AND (";

        Assert.NotNull(buffer.QueryError);

        buffer.Ingest(new[]
        {
            new LogEntry { Level = "INFO", Message = "a timeout happened", Logger = "A.B" },
            new LogEntry { Level = "ERROR", Message = "unrelated", Logger = "A.B" },
        });
        buffer.Rebuild(new LiveDisplayFilter(
            Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>(), null, buffer.TextFilter));

        // Still the plain-phrase filter from before the typo.
        Assert.Equal(new[] { "a timeout happened" }, buffer.Snapshot.Select(e => e.Message));
    }

    [Fact]
    public void Live_advanced_rules_need_every_include_and_no_exclude()
    {
        var buffer = new LiveEntryBuffer();
        buffer.Ingest(new[]
        {
            new LogEntry { Level = "INFO", Message = "timeout on db", Logger = "A" },
            new LogEntry { Level = "INFO", Message = "timeout on cache", Logger = "A" },
            new LogEntry { Level = "INFO", Message = "all fine", Logger = "A" },
        });
        var rules = new[]
        {
            new MessageRule { Text = "timeout" },
            new MessageRule { Text = "^.*cache$", UseRegex = true, Mode = MessageFilterMode.Exclude },
            new MessageRule { Text = "" },
        };
        buffer.Rebuild(new LiveDisplayFilter(
            Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>(), null, null, MessageRules: rules));

        Assert.Equal(new[] { "timeout on db" }, buffer.Snapshot.Select(e => e.Message));
    }
}
