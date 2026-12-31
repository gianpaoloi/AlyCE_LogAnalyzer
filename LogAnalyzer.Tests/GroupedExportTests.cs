using System.Text;
using LogAnalyzer.Models;
using LogAnalyzer.Services;
using Xunit;

namespace LogAnalyzer.Tests;

public class GroupedExportTests
{
    private static LogEntry Entry(string message, int second = 0, string level = "INFO") => new()
    {
        Time = new DateTime(2026, 7, 8, 10, 0, second),
        Level = level,
        Logger = "A.B",
        Message = message,
        Environment = "env",
        Company = "co",
    };

    private static string[] CsvLines(LogEntry[] rows, DuplicateKey key)
    {
        using var ms = new MemoryStream();
        LogExport.WriteGroupsCsv(ms, DuplicateGrouper.Group(rows, key), key);
        var text = Encoding.UTF8.GetString(ms.ToArray()).TrimStart('\uFEFF');
        return text.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
    }

    [Fact]
    public void Grouped_csv_has_one_row_per_group_and_names_the_key_on_each_row()
    {
        var lines = CsvLines(new[] { Entry("ping", 1), Entry("ping", 2), Entry("other", 3) },
                             DuplicateKey.LevelLoggerSignature);

        Assert.Equal(3, lines.Length);
        Assert.StartsWith("grouping,rows_in_group,first_seen,last_seen,", lines[0]);
        Assert.StartsWith("LevelLoggerSignature,2,", lines[1]);
        Assert.StartsWith("LevelLoggerSignature,1,", lines[2]);
    }

    [Fact]
    public void Grouped_csv_carries_first_and_last_seen_of_the_group()
    {
        var lines = CsvLines(new[] { Entry("ping", 5), Entry("ping", 1), Entry("ping", 9) },
                             DuplicateKey.LevelLoggerSignature);

        Assert.Contains("2026-07-08 10:00:01.0000,2026-07-08 10:00:09.0000", lines[1]);
    }

    [Fact]
    public void Grouped_csv_quotes_messages_with_commas_and_quotes()
    {
        var lines = CsvLines(new[] { Entry("a, \"b\"") }, DuplicateKey.LevelLoggerExactMessage);

        Assert.EndsWith(",\"a, \"\"b\"\"\"", lines[1]);
    }

    [Fact]
    public void Sort_by_count_puts_the_most_frequent_group_first_and_first_seen_keeps_order()
    {
        var rows = new[] { Entry("a"), Entry("b"), Entry("b", 2), Entry("b", 3) };
        var groups = DuplicateGrouper.Group(rows);

        var byCount = DuplicateGrouper.Sort(groups, DuplicateGrouper.SortByCount);
        var firstSeen = DuplicateGrouper.Sort(groups, DuplicateGrouper.SortFirstSeen);

        Assert.Equal(new[] { 3, 1 }, byCount.Select(g => g.Count));
        Assert.Equal(new[] { 1, 3 }, firstSeen.Select(g => g.Count));
    }

    [Theory]
    [InlineData("similar", DuplicateKey.LevelLoggerSignature)]
    [InlineData("exact", DuplicateKey.LevelLoggerExactMessage)]
    [InlineData("anyLogger", DuplicateKey.LevelSignature)]
    public void Stored_codes_map_to_their_keys(string code, DuplicateKey expected)
    {
        Assert.Equal(expected, DuplicateGrouper.KeyForCode(code));
    }

    [Theory]
    [InlineData("off")]
    [InlineData("bogus")]
    [InlineData("")]
    public void Off_and_unknown_codes_mean_no_grouping(string code)
    {
        Assert.Null(DuplicateGrouper.KeyForCode(code));
    }

    [Fact]
    public void Saving_preferences_replaces_unknown_grouping_values_with_defaults()
    {
        var saved = new PreferencesSettings().Save(new Preferences
        {
            ExplorerGrouping = "bogus",
            ExplorerGroupSort = "bogus",
            LiveGrouping = "exact",
            LiveGroupSort = DuplicateGrouper.SortByCount,
        });

        Assert.Equal("off", saved.ExplorerGrouping);
        Assert.Equal(DuplicateGrouper.SortFirstSeen, saved.ExplorerGroupSort);
        Assert.Equal("exact", saved.LiveGrouping);
        Assert.Equal(DuplicateGrouper.SortByCount, saved.LiveGroupSort);
    }
}
