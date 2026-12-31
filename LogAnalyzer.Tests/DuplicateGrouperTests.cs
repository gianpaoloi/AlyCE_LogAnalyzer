using LogAnalyzer.Models;
using LogAnalyzer.Services;
using Xunit;

namespace LogAnalyzer.Tests;

public class DuplicateGrouperTests
{
    private static LogEntry Entry(string message, string level = "INFO", string logger = "A.B",
        int second = 0) => new()
    {
        Time = new DateTime(2026, 7, 8, 10, 0, second),
        Level = level,
        Logger = logger,
        Message = message,
    };

    [Fact]
    public void Identical_signature_same_level_and_logger_form_one_group()
    {
        var rows = new[]
        {
            Entry("heartbeat ok", second: 5),
            Entry("heartbeat ok", second: 1),
            Entry("heartbeat ok", second: 9),
        };

        var groups = DuplicateGrouper.Group(rows);

        var group = Assert.Single(groups);
        Assert.Equal(3, group.Count);
        Assert.Same(rows[0], group.Representative);
        Assert.Equal(rows[1].Time, group.FirstSeen);
        Assert.Equal(rows[2].Time, group.LastSeen);
        Assert.Equal(rows, group.Occurrences);
    }

    [Fact]
    public void Different_logger_or_level_stay_separate()
    {
        var rows = new[]
        {
            Entry("heartbeat ok"),
            Entry("heartbeat ok", logger: "C.D"),
            Entry("heartbeat ok", level: "WARN"),
        };

        Assert.Equal(3, DuplicateGrouper.Group(rows).Count);
    }

    [Fact]
    public void Masked_value_variants_group_together()
    {
        var rows = new[]
        {
            Entry("timeout after 30 ms for 'tenant-a'"),
            Entry("timeout after 30000 ms for 'tenant-b'"),
            Entry("request 3f2504e0-4f89-41d3-9a0c-0305e82c3301 done"),
            Entry("request 9b2f207c-1a4d-4c8e-bf01-77aa55cc1100 done"),
        };

        var groups = DuplicateGrouper.Group(rows);

        Assert.Equal(2, groups.Count);
        Assert.All(groups, g => Assert.Equal(2, g.Count));
    }

    [Fact]
    public void Singletons_and_first_occurrence_order_are_preserved()
    {
        var rows = new[]
        {
            Entry("alpha"),
            Entry("beta"),
            Entry("alpha", second: 2),
            Entry("gamma"),
        };

        var groups = DuplicateGrouper.Group(rows);

        Assert.Equal(3, groups.Count);
        Assert.Equal(new[] { 2, 1, 1 }, groups.Select(g => g.Count));
        Assert.Same(rows[0], groups[0].Representative);
        Assert.Same(rows[1], groups[1].Representative);
        Assert.Same(rows[3], groups[2].Representative);
    }

    [Fact]
    public void Empty_input_returns_empty()
    {
        Assert.Empty(DuplicateGrouper.Group(Array.Empty<LogEntry>()));
    }

    [Fact]
    public void Empty_logger_and_message_do_not_throw()
    {
        var rows = new[] { Entry("", logger: ""), Entry("", logger: "") };

        var group = Assert.Single(DuplicateGrouper.Group(rows));
        Assert.Equal(2, group.Count);
    }

    [Fact]
    public void Null_logger_and_level_group_with_empty_strings()
    {
        var rows = new[]
        {
            new LogEntry { Time = new DateTime(2026, 7, 8, 10, 0, 0), Level = null!, Logger = null!, Message = "ping" },
            Entry("ping", level: "", logger: ""),
        };

        var group = Assert.Single(DuplicateGrouper.Group(rows));
        Assert.Equal(2, group.Count);
    }

    [Fact]
    public void Exact_message_key_keeps_masked_variants_apart()
    {
        var rows = new[]
        {
            Entry("timeout after 30 ms"),
            Entry("timeout after 30000 ms"),
            Entry("timeout after 30 ms", second: 3),
        };

        var groups = DuplicateGrouper.Group(rows, DuplicateKey.LevelLoggerExactMessage);

        Assert.Equal(2, groups.Count);
        Assert.Equal(new[] { 2, 1 }, groups.Select(g => g.Count));
    }

    [Fact]
    public void Level_signature_key_merges_across_loggers_but_not_levels()
    {
        var rows = new[]
        {
            Entry("heartbeat ok"),
            Entry("heartbeat ok", logger: "C.D"),
            Entry("heartbeat ok", level: "WARN"),
        };

        var groups = DuplicateGrouper.Group(rows, DuplicateKey.LevelSignature);

        Assert.Equal(2, groups.Count);
        Assert.Equal(new[] { 2, 1 }, groups.Select(g => g.Count));
    }

    [Fact]
    public void Large_input_counts_sum_to_input_size()
    {
        var rows = new List<LogEntry>(200_000);
        for (var i = 0; i < 200_000; i++)
            rows.Add(Entry($"poll cycle {i % 7} done", second: i % 60));

        var groups = DuplicateGrouper.Group(rows);

        Assert.Equal(200_000, groups.Sum(g => g.Count));
        Assert.True(groups.Count < 20);
    }
}
