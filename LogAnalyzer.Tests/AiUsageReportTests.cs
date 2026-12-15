using LogAnalyzer.Services.Ai;
using Xunit;

namespace LogAnalyzer.Tests;

public class AiUsageReportTests
{
    private static readonly DateTime Now = new(2026, 12, 15, 12, 0, 0, DateTimeKind.Utc);

    // A fixed UTC+2 zone, so the day boundaries do not depend on the machine running the tests.
    private static readonly TimeZoneInfo UtcPlus2 = TimeZoneInfo.CreateCustomTimeZone("UTC+2", TimeSpan.FromHours(2), "UTC+2", "UTC+2");

    private static AiUsageEvent Ev(string provider, string model, DateTime at, long? input = null, long? output = null, long? ms = null) =>
        new(at, provider, model, input, output, ms);

    [Fact]
    public void Build_groups_by_model_and_day_and_sums_tokens_and_time()
    {
        var events = new[]
        {
            Ev("p1", "haiku", Now.AddHours(-1), 100, 10, 500),
            Ev("p1", "haiku", Now.AddHours(-2), 50, 5, 1500),
            Ev("p1", "sonnet", Now.AddHours(-3), 200, 20, 3000),
        };

        var summary = AiUsageReport.Build(events, null, null, Now, TimeZoneInfo.Utc);

        Assert.Equal(3, summary.Totals.Requests);
        Assert.Equal(350, summary.Totals.InputTokens);
        Assert.Equal(35, summary.Totals.OutputTokens);
        Assert.Equal(5000, summary.Totals.DurationMs);
        Assert.Equal(1666, summary.Totals.AverageMs);

        // The model used most recently comes first.
        Assert.Equal(new[] { "haiku", "sonnet" }, summary.ByModel.Select(m => m.Model));
        var haiku = summary.ByModel[0];
        Assert.Equal(2, haiku.Totals.Requests);
        Assert.Equal(150, haiku.Totals.InputTokens);
        Assert.Equal(1000, haiku.Totals.AverageMs);
        Assert.Equal(Now.AddHours(-1), haiku.LastUtc);

        Assert.Single(summary.ByDay);
        Assert.Equal(new[] { "haiku", "sonnet" }, summary.ByDay[0].Models);
        Assert.Equal(3, summary.ByDay[0].Totals.Requests);
        Assert.Equal(Now.AddHours(-1), summary.ByDay[0].LastUtc);
    }

    [Fact]
    public void Build_splits_days_by_the_given_zone()
    {
        // 23:30 UTC on the 14th is already the 15th in UTC+2.
        var events = new[]
        {
            Ev("p1", "m", new DateTime(2026, 12, 14, 23, 30, 0, DateTimeKind.Utc)),
            Ev("p1", "m", new DateTime(2026, 12, 15, 0, 30, 0, DateTimeKind.Utc)),
        };

        Assert.Equal(2, AiUsageReport.Build(events, null, null, Now, TimeZoneInfo.Utc).ByDay.Count);
        Assert.Single(AiUsageReport.Build(events, null, null, Now, UtcPlus2).ByDay);
    }

    [Fact]
    public void Build_filters_to_one_provider_and_an_empty_id_means_all()
    {
        var events = new[]
        {
            Ev("p1", "haiku", Now.AddHours(-1), 10, 1, 100),
            Ev("p2", "gpt", Now.AddHours(-2), 20, 2, 200),
        };

        Assert.Equal(1, AiUsageReport.Build(events, "p2", null, Now, TimeZoneInfo.Utc).Totals.Requests);
        Assert.Equal(2, AiUsageReport.Build(events, "", null, Now, TimeZoneInfo.Utc).Totals.Requests);
        Assert.Equal(2, AiUsageReport.Build(events, null, null, Now, TimeZoneInfo.Utc).Totals.Requests);
    }

    [Fact]
    public void Build_keeps_the_last_n_days_today_included()
    {
        // Seven days ends today: the 9th to the 15th. The 8th is outside it.
        var events = new[]
        {
            Ev("p1", "m", Now.AddDays(-6)),
            Ev("p1", "m", Now.AddDays(-7)),
            Ev("p1", "m", Now.AddDays(-30)),
        };

        Assert.Equal(1, AiUsageReport.Build(events, null, 7, Now, TimeZoneInfo.Utc).Totals.Requests);
        Assert.Equal(2, AiUsageReport.Build(events, null, 30, Now, TimeZoneInfo.Utc).Totals.Requests);
        Assert.Equal(3, AiUsageReport.Build(events, null, null, Now, TimeZoneInfo.Utc).Totals.Requests);
    }

    [Fact]
    public void An_untimed_answer_is_counted_but_does_not_pull_the_average_down()
    {
        var events = new[]
        {
            Ev("p1", "m", Now.AddHours(-1), 10, 1, 1000),
            Ev("p1", "m", Now.AddHours(-2)),
        };

        var totals = AiUsageReport.Build(events, null, null, Now, TimeZoneInfo.Utc).Totals;

        Assert.Equal(2, totals.Requests);
        Assert.Equal(1, totals.TimedRequests);
        Assert.Equal(1000, totals.AverageMs);
    }

    [Fact]
    public void Tokens_are_summed_only_from_answers_that_reported_them()
    {
        var events = new[]
        {
            Ev("p1", "m", Now.AddHours(-1), 10, 2, 100),
            Ev("p1", "m", Now.AddHours(-2), null, null, 100),
        };

        var totals = AiUsageReport.Build(events, null, null, Now, TimeZoneInfo.Utc).Totals;

        Assert.Equal(2, totals.Requests);
        Assert.Equal(1, totals.ReportedRequests);
        Assert.Equal(10, totals.InputTokens);
        Assert.Equal(2, totals.OutputTokens);
    }

    [Fact]
    public void Build_counts_answers_per_local_hour()
    {
        // 09:15 and 09:45 UTC are hour 9 in UTC and hour 11 in UTC+2.
        var events = new[]
        {
            Ev("p1", "m", new DateTime(2026, 12, 15, 9, 15, 0, DateTimeKind.Utc)),
            Ev("p1", "m", new DateTime(2026, 12, 15, 9, 45, 0, DateTimeKind.Utc)),
        };

        var utc = AiUsageReport.Build(events, null, null, Now, TimeZoneInfo.Utc).ByHour;
        var plus2 = AiUsageReport.Build(events, null, null, Now, UtcPlus2).ByHour;

        Assert.Equal(24, utc.Count);
        Assert.Equal(2, utc[9]);
        Assert.Equal(2, plus2[11]);
        Assert.Equal(0, plus2[9]);
    }

    [Fact]
    public void An_empty_log_gives_empty_totals_and_no_average()
    {
        var summary = AiUsageReport.Build(Array.Empty<AiUsageEvent>(), null, null, Now, TimeZoneInfo.Utc);

        Assert.Equal(0, summary.Totals.Requests);
        Assert.Null(summary.Totals.AverageMs);
        Assert.Empty(summary.ByModel);
        Assert.Empty(summary.ByDay);
        Assert.All(summary.ByHour, h => Assert.Equal(0, h));
    }

    [Fact]
    public void Retain_drops_answers_older_than_a_year()
    {
        var old = Ev("p1", "m", Now.AddDays(-400));
        var recent = Ev("p1", "m", Now.AddDays(-1));

        var kept = AiUsageReport.Retain(new[] { old, recent }, Now);

        Assert.Equal(new[] { recent }, kept);
    }

    [Fact]
    public void Retain_keeps_only_the_newest_answers_up_to_the_cap()
    {
        var events = Enumerable.Range(0, AiUsageReport.MaxEvents + 3)
                               .Select(i => Ev("p1", "m", Now.AddSeconds(-(AiUsageReport.MaxEvents + 3 - i))))
                               .ToList();

        var kept = AiUsageReport.Retain(events, Now);

        Assert.Equal(AiUsageReport.MaxEvents, kept.Count);
        Assert.Equal(events[^1], kept[^1]);
        Assert.Equal(events[3], kept[0]);
    }
}
