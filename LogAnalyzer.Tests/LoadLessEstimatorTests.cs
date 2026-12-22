using System.IO.Compression;
using System.Text;
using LogAnalyzer.Services;
using Xunit;

namespace LogAnalyzer.Tests;

/// <summary>
/// The "load less" estimate after sampling: a burst of recent entries must estimate as the
/// large kept share it is (the old uniform-over-the-span guess claimed the opposite), and
/// the parse-time cap must stop a restricted load that keeps far more than confirmed.
/// </summary>
public class LoadLessEstimatorTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"alyce-loadless-{Guid.NewGuid():N}");
    private static readonly DateTime Day0 = new(2026, 7, 1, 0, 0, 0, DateTimeKind.Utc);

    public LoadLessEstimatorTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { /* best effort */ }
    }

    // ------------------------------------------------------------- estimator

    [Fact]
    public void Evenly_spread_entries_keep_the_uniform_fraction()
    {
        // Samples on the diagonal: time advances in step with byte offset.
        var samples = new[]
        {
            new LoadSamplePoint(0.25, Day0.AddDays(2.5)),
            new LoadSamplePoint(0.50, Day0.AddDays(5)),
            new LoadSamplePoint(0.75, Day0.AddDays(7.5)),
        };

        var fraction = LoadLessEstimator.FractionWithin(
            Day0, Day0.AddDays(10), samples, Day0.AddDays(8));

        // Uniform would keep 20% of the bytes; the sampled margin adds a tenth.
        Assert.InRange(fraction, 0.20, 0.25);
    }

    [Fact]
    public void A_recent_burst_keeps_most_of_the_source()
    {
        // 90% of the entries land in the last day of ten: timestamps stay old for the
        // first tenth of the bytes, then jump. Uniform-over-the-span would claim a
        // 1-day window keeps ~10%; the samples say it keeps most of the file.
        var samples = new[]
        {
            new LoadSamplePoint(0.01, Day0.AddDays(0.9)),
            new LoadSamplePoint(0.25, Day0.AddDays(9.17)),
            new LoadSamplePoint(0.50, Day0.AddDays(9.44)),
            new LoadSamplePoint(0.75, Day0.AddDays(9.72)),
        };

        var fraction = LoadLessEstimator.FractionWithin(
            Day0, Day0.AddDays(10), samples, Day0.AddDays(9));

        Assert.True(fraction > 0.7, $"kept fraction {fraction:F2}");
    }

    [Fact]
    public void Without_samples_the_uniform_guess_gets_a_wider_margin()
    {
        var fraction = LoadLessEstimator.FractionWithin(
            Day0, Day0.AddDays(10), samples: null, Day0.AddDays(8));

        Assert.Equal(0.25, fraction, precision: 10);   // 20% uniform × 1.25
    }

    [Fact]
    public void A_window_before_the_span_keeps_nothing_and_after_it_keeps_all()
    {
        Assert.Equal(0, LoadLessEstimator.FractionWithin(
            Day0, Day0.AddDays(10), null, Day0.AddDays(11)));
        Assert.Equal(1, LoadLessEstimator.FractionWithin(
            Day0, Day0.AddDays(10), null, Day0.AddDays(-1)));
        Assert.Equal(1, LoadLessEstimator.FractionWithin(null, null, null, Day0));
    }

    // ------------------------------------------------------------- cap & capacity

    [Fact]
    public void Entry_cap_is_the_estimate_plus_a_material_margin()
    {
        var options = new LoadGuardrailOptions();
        Assert.Equal(20_000, LoadLessEstimator.EntryCap(10_000, 0, options, availableRamBytes: 0));
        Assert.Equal(11_000, LoadLessEstimator.EntryCap(1_000, 0, options, availableRamBytes: 0));
    }

    [Fact]
    public void Entry_cap_never_crosses_the_block_threshold()
    {
        // Available RAM sized so the block threshold sits at 12k new entries: above the
        // 10k estimate, below the 15k material margin.
        var options = new LoadGuardrailOptions { BlockFraction = 0.80 };
        var available = (long)(12_000L * LoadEstimator.RamBytesPerEntry *
                               LoadEstimator.PeakFactor / options.BlockFraction);

        var cap = LoadLessEstimator.EntryCap(10_000, 0, options, available);

        Assert.InRange(cap, 10_000, 12_001);
    }

    [Fact]
    public void Capacity_is_sized_by_the_kept_share_not_the_whole_source()
    {
        var whole = LoadLessEstimator.CapacityFor(250_000_000, keptFraction: 1, maxCapacity: 4_000_000);
        var tenth = LoadLessEstimator.CapacityFor(250_000_000, keptFraction: 0.1, maxCapacity: 4_000_000);

        Assert.Equal(1_000_000, whole);
        Assert.Equal(100_000, tenth);
    }

    [Fact]
    public void Budget_throws_once_the_cap_is_crossed_and_stays_thrown()
    {
        var budget = new KeptEntryBudget(limit: 1_500);
        budget.Add(1_000);
        Assert.Throws<LoadLessLimitExceededException>(() => budget.Add(1_000));
        Assert.Throws<LoadLessLimitExceededException>(() => budget.ThrowIfExceeded());
        Assert.Throws<LoadLessLimitExceededException>(() => budget.Add(0));
    }

    // ------------------------------------------------------------- store behaviour

    private static string Line(DateTime time, string message) =>
        $$"""{ "time": "{{time:yyyy-MM-ddTHH:mm:ss}}", "level": "INFO", "message": "{{message}}", "logger": "A.B" }""";

    private string WriteBurstLog(string name, int oldCount, int recentCount,
                                 int oldPadding = 160, int recentPadding = 160)
    {
        var path = Path.Combine(_dir, name);
        var sb = new StringBuilder();
        for (var i = 0; i < oldCount; i++)
        {
            var time = Day0.AddDays(8.0 * i / Math.Max(1, oldCount));
            sb.AppendLine(Line(time, $"old {i} " + new string('x', oldPadding)));
        }
        for (var i = 0; i < recentCount; i++)
        {
            var time = Day0.AddDays(9).AddHours(24.0 * i / Math.Max(1, recentCount));
            sb.AppendLine(Line(time, $"recent {i} " + new string('y', recentPadding)));
        }
        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
        return path;
    }

    private static LoadGuardrailOptions AlwaysConfirm() => new()
    {
        WarnFraction = 0, ConfirmFraction = 0, BlockFraction = 1, WarnEntries = 0,
    };

    [Fact]
    public async Task A_burst_restricted_to_the_last_day_estimates_the_burst()
    {
        // 1k old entries over 8 days, 9k in the last day. The old uniform estimate for a
        // 1-day window claimed ~10% kept; the sampled estimate must land near the 9k
        // that actually arrive, and the load must succeed under its cap.
        var store = new LogStore(guardrail: AlwaysConfirm());
        var estimates = new List<LoadEstimate>();
        store.ChooseLargeLoad = (estimate, _) =>
        {
            estimates.Add(estimate);
            return Task.FromResult(estimates.Count == 1
                ? LoadChoice.Restrict(new LoadRestriction(TimeSpan.FromDays(1), SkipDebug: false))
                : LoadChoice.Proceed);
        };

        await store.LoadFromPathsAsync([WriteBurstLog("burst.log", 1_000, 9_000)],
                                       includeDebug: true, CancellationToken.None);

        Assert.True(store.IsLoaded);
        Assert.Equal(9_000, store.Entries.Count);
        Assert.True(estimates[1].EstimatedEntries > 6_000,
                    $"restricted estimate {estimates[1].EstimatedEntries} entries");
    }

    [Fact]
    public async Task A_restricted_load_that_keeps_far_more_than_estimated_is_stopped()
    {
        // Recent lines are far shorter than old ones, so even a correct kept-byte share
        // understates the kept entry count several-fold. The cap must stop the load
        // instead of silently keeping 40k entries on a ~17k estimate.
        var store = new LogStore(guardrail: AlwaysConfirm());
        var asks = 0;
        store.ChooseLargeLoad = (_, _) =>
            Task.FromResult(++asks == 1
                ? LoadChoice.Restrict(new LoadRestriction(TimeSpan.FromDays(1), SkipDebug: false))
                : LoadChoice.Proceed);

        await store.LoadFromPathsAsync(
            [WriteBurstLog("skew.log", oldCount: 200, recentCount: 40_000,
                           oldPadding: 2_000, recentPadding: 0)],
            includeDebug: true, CancellationToken.None);

        Assert.False(store.IsLoaded);
        Assert.Contains("stopped by the size guardrail", store.LoadError);
        Assert.Contains("shorter window", store.LoadError);
    }

    [Fact]
    public async Task A_burst_inside_a_zip_is_sampled_during_the_single_inflate()
    {
        var logPath = WriteBurstLog("burst.log", 1_000, 9_000);
        var zipPath = Path.Combine(_dir, "burst.zip");
        using (var archive = ZipFile.Open(zipPath, ZipArchiveMode.Create))
            archive.CreateEntryFromFile(logPath, "burst.log");

        var store = new LogStore(guardrail: AlwaysConfirm());
        var estimates = new List<LoadEstimate>();
        store.ChooseLargeLoad = (estimate, _) =>
        {
            estimates.Add(estimate);
            return Task.FromResult(estimates.Count == 1
                ? LoadChoice.Restrict(new LoadRestriction(TimeSpan.FromDays(1), SkipDebug: false))
                : LoadChoice.Proceed);
        };

        await using var zip = File.OpenRead(zipPath);
        await store.LoadFromZipAsync(zip, "burst.zip", includeDebug: true, CancellationToken.None);

        Assert.True(store.IsLoaded);
        Assert.Equal(9_000, store.Entries.Count);
        Assert.True(estimates[1].EstimatedEntries > 6_000,
                    $"restricted estimate {estimates[1].EstimatedEntries} entries");
    }
}
