using System.Text;
using LogAnalyzer.Services;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace LogAnalyzer.Tests;

/// <summary>
/// The size guardrail: pure estimate math, options parsing, and the store refusing or asking
/// before a load that could exhaust RAM. Thresholds are driven through tiny fractions (or a
/// tiny injected "available RAM") so the tests never depend on the machine they run on.
/// </summary>
public class LoadEstimateTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"alyce-guardrail-{Guid.NewGuid():N}");

    public LoadEstimateTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { /* best effort */ }
    }

    private string WriteLog(string name, int lines)
    {
        var path = Path.Combine(_dir, name);
        var sb = new StringBuilder();
        for (var i = 0; i < lines; i++)
            sb.AppendLine($$"""{ "time": "2026-07-08T10:00:{{i % 60:00}}", "level": "INFO", "message": "line {{i}} with some padding text to reach a realistic size", "logger": "A.B" }""");
        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
        return path;
    }

    // ------------------------------------------------------------- estimator

    [Fact]
    public void Small_load_is_no_risk()
    {
        var estimate = LoadEstimator.Estimate(1_000_000, 0, availableRamBytes: 16L << 30);
        Assert.Equal(LoadRisk.None, estimate.Risk);
        Assert.Equal(4_000, estimate.EstimatedEntries);
    }

    [Theory]
    [InlineData(0.20, LoadRisk.None)]
    [InlineData(0.30, LoadRisk.Warn)]
    [InlineData(0.50, LoadRisk.Confirm)]
    [InlineData(0.90, LoadRisk.Block)]
    public void Risk_follows_the_peak_fraction_of_available_ram(double fraction, LoadRisk expected)
    {
        // Peak for 1M source bytes: 4000 entries * 512 B * 1.5. Size "available" so the peak
        // is exactly the wanted fraction of it.
        var peak = 4_000L * LoadEstimator.RamBytesPerEntry * 3 / 2;
        var available = (long)(peak / fraction);
        var estimate = LoadEstimator.Estimate(1_000_000, 0, availableRamBytes: available);
        Assert.Equal(expected, estimate.Risk);
    }

    [Fact]
    public void Append_counts_the_entries_already_in_ram()
    {
        var fresh = LoadEstimator.Estimate(250_000, 0, availableRamBytes: 16L << 30);
        var append = LoadEstimator.Estimate(250_000, 100_000, availableRamBytes: 16L << 30);
        Assert.True(append.EstimatedRamBytes > fresh.EstimatedRamBytes);
        Assert.Equal(100_000, append.AlreadyLoadedEntries);
        // The already-loaded part is not peak-multiplied: it is already resident.
        Assert.Equal(
            100_000L * LoadEstimator.RamBytesPerEntry +
            (long)(append.EstimatedEntries * LoadEstimator.RamBytesPerEntry * LoadEstimator.PeakFactor),
            append.PeakRamBytes);
    }

    [Fact]
    public void Entry_count_alone_can_warn()
    {
        var options = new LoadGuardrailOptions { WarnEntries = 1_000 };
        var estimate = LoadEstimator.Estimate(1_000_000, 0, options, availableRamBytes: 64L << 30);
        Assert.Equal(LoadRisk.Warn, estimate.Risk);
    }

    [Fact]
    public void Unknown_available_ram_never_blocks()
    {
        var estimate = LoadEstimator.Estimate(10L << 30, 0, availableRamBytes: 0);
        Assert.NotEqual(LoadRisk.Block, estimate.Risk);
        Assert.NotEqual(LoadRisk.Confirm, estimate.Risk);
    }

    [Theory]
    [InlineData(0, "0 B")]
    [InlineData(512, "512 B")]
    [InlineData(1536, "1.5 KB")]
    [InlineData(1_073_741_824, "1.0 GB")]
    public void FormatBytes_is_human_readable(long bytes, string expected) =>
        Assert.Equal(expected, LoadEstimate.FormatBytes(bytes));

    // ------------------------------------------------------------- options

    [Fact]
    public void Options_default_when_absent()
    {
        var options = LoadGuardrailOptions.FromConfiguration(null);
        Assert.Equal(0.25, options.WarnFraction);
        Assert.Equal(0.40, options.ConfirmFraction);
        Assert.Equal(0.80, options.BlockFraction);
        Assert.False(options.AllowOverrideBlock);
    }

    [Fact]
    public void Options_are_clamped_and_ordered()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["LogAnalyzer:Load:WarnFraction"] = "0.9",
            ["LogAnalyzer:Load:ConfirmFraction"] = "0.1",   // below warn: raised to warn
            ["LogAnalyzer:Load:BlockFraction"] = "7",       // clamped to 1
            ["LogAnalyzer:Load:AllowOverrideBlock"] = "true",
            ["LogAnalyzer:Load:WarnEntries"] = "not-a-number",
        }).Build();

        var options = LoadGuardrailOptions.FromConfiguration(config);
        Assert.Equal(0.9, options.WarnFraction);
        Assert.Equal(0.9, options.ConfirmFraction);
        Assert.Equal(1.0, options.BlockFraction);
        Assert.True(options.AllowOverrideBlock);
        Assert.Equal(2_000_000, options.WarnEntries);
    }

    // ------------------------------------------------------------- store behaviour

    private static LoadGuardrailOptions TinyThresholds(bool allowOverride = false) => new()
    {
        // Fractions so small that even a handful of lines crosses them: the estimate is
        // judged against the real available RAM, whatever this machine has.
        WarnFraction = 0,
        ConfirmFraction = 0,
        BlockFraction = 0,
        AllowOverrideBlock = allowOverride,
        WarnEntries = 0,
    };

    [Fact]
    public async Task Blocked_load_is_refused_and_keeps_the_previous_dataset()
    {
        var store = new LogStore(guardrail: TinyThresholds());
        var path = WriteLog("a.log", 10);

        await store.LoadFromPathsAsync([path], includeDebug: true, CancellationToken.None);

        Assert.False(store.IsLoaded);
        Assert.Contains("refused by the size guardrail", store.LoadError);
        Assert.Equal(LoadRisk.Block, store.LastLoadEstimate!.Risk);
    }

    [Fact]
    public async Task Confirm_callback_can_refuse_and_the_error_says_so()
    {
        var options = TinyThresholds() with { BlockFraction = 1 };
        var store = new LogStore(guardrail: options);
        LoadEstimate? asked = null;
        store.ConfirmLargeLoad = estimate =>
        {
            asked = estimate;
            return Task.FromResult(false);
        };

        await store.LoadFromPathsAsync([WriteLog("a.log", 10)], includeDebug: true, CancellationToken.None);

        Assert.NotNull(asked);
        Assert.Equal(LoadRisk.Confirm, asked!.Risk);
        Assert.False(store.IsLoaded);
        Assert.Contains("cancelled by user (size guardrail)", store.LoadError);
    }

    [Fact]
    public async Task Confirm_callback_can_approve()
    {
        var options = TinyThresholds() with { BlockFraction = 1 };
        var store = new LogStore(guardrail: options)
        {
            ConfirmLargeLoad = _ => Task.FromResult(true),
        };

        await store.LoadFromPathsAsync([WriteLog("a.log", 10)], includeDebug: true, CancellationToken.None);

        Assert.True(store.IsLoaded);
        Assert.Equal(10, store.Entries.Count);
        Assert.Null(store.LoadError);
    }

    [Fact]
    public async Task Overridable_block_still_needs_a_yes()
    {
        var store = new LogStore(guardrail: TinyThresholds(allowOverride: true));
        await store.LoadFromPathsAsync([WriteLog("a.log", 10)], includeDebug: true, CancellationToken.None);
        Assert.False(store.IsLoaded);   // nobody to ask: refusing is the safe default

        store.ConfirmLargeLoad = _ => Task.FromResult(true);
        await store.LoadFromPathsAsync([WriteLog("b.log", 10)], includeDebug: true, CancellationToken.None);
        Assert.True(store.IsLoaded);
    }

    private string WriteHourlyLog(string name, int hours, int startDay = 1)
    {
        var path = Path.Combine(_dir, name);
        var sb = new StringBuilder();
        var start = new DateTime(2026, 7, startDay, 0, 0, 0, DateTimeKind.Utc);
        for (var i = 0; i < hours; i++)
            sb.AppendLine($$"""{ "time": "{{start.AddHours(i):yyyy-MM-ddTHH:mm:ss}}", "level": "INFO", "message": "hour {{i}} with some padding text to reach a realistic size", "logger": "A.B" }""");
        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
        return path;
    }

    [Fact]
    public async Task Blocked_load_can_be_restricted_to_the_last_days_and_is_asked_again()
    {
        // 10 days of hourly lines. Blocked outright, so "load anyway" must not be on offer.
        var store = new LogStore(guardrail: TinyThresholds());
        var contexts = new List<LoadChoiceContext>();
        var estimates = new List<LoadEstimate>();
        store.ChooseLargeLoad = (estimate, context) =>
        {
            estimates.Add(estimate);
            contexts.Add(context);
            // First round: pick a window. Second round (estimate of what is left): the thresholds
            // are absurd so it is blocked again; ending the dialog loop needs an answer.
            return Task.FromResult(estimates.Count == 1
                ? LoadChoice.Restrict(new LoadRestriction(TimeSpan.FromDays(2), SkipDebug: false))
                : LoadChoice.Restrict(new LoadRestriction(TimeSpan.FromDays(2), SkipDebug: true)));
        };

        await store.LoadFromPathsAsync([WriteHourlyLog("h.log", 240)], includeDebug: true, CancellationToken.None);

        Assert.All(contexts, c => Assert.False(c.CanLoadAnyway));
        Assert.All(contexts, c => Assert.True(c.CanRestrict));
        Assert.True(estimates[1].EstimatedEntries < estimates[0].EstimatedEntries);
        Assert.True(store.IsLoaded);
        // Newest is 2026-07-10 23:00, so the window starts at 2026-07-08 23:00.
        Assert.Equal(49, store.Entries.Count);
        Assert.All(store.Entries, e => Assert.True(e.Time >= new DateTime(2026, 7, 8, 23, 0, 0)));
        Assert.Contains("last 2 day(s)", store.LoadRestrictionNote);
    }

    [Fact]
    public async Task Restricted_load_skips_sources_that_end_before_the_window()
    {
        var options = TinyThresholds() with { BlockFraction = 1 };   // Confirm: loading everything is allowed
        var store = new LogStore(guardrail: options);
        LoadChoiceContext? seen = null;
        store.ChooseLargeLoad = (_, context) =>
        {
            if (seen is not null) return Task.FromResult(LoadChoice.Proceed);
            seen = context;
            return Task.FromResult(LoadChoice.Restrict(new LoadRestriction(TimeSpan.FromHours(10), SkipDebug: false)));
        };

        var old = WriteHourlyLog("old.log", 48, startDay: 1);
        var recent = WriteHourlyLog("recent.log", 48, startDay: 20);
        await store.LoadFromPathsAsync([old, recent], includeDebug: true, CancellationToken.None);

        Assert.True(seen!.CanLoadAnyway);
        Assert.True(store.IsLoaded);
        Assert.Equal(11, store.Entries.Count);
        Assert.All(store.Entries, e => Assert.Equal("recent.log", e.SourceFile));
    }

    [Fact]
    public async Task Cancelling_the_restriction_dialog_refuses_the_load()
    {
        var store = new LogStore(guardrail: TinyThresholds())
        {
            ChooseLargeLoad = (_, _) => Task.FromResult(LoadChoice.Cancel),
        };

        await store.LoadFromPathsAsync([WriteHourlyLog("h.log", 24)], includeDebug: true, CancellationToken.None);

        Assert.False(store.IsLoaded);
        Assert.Contains("cancelled by user", store.LoadError);
        Assert.Null(store.LoadRestrictionNote);
    }

    [Fact]
    public async Task Warn_loads_anyway_and_reports_the_warning()
    {
        var options = new LoadGuardrailOptions
        {
            WarnFraction = 0, ConfirmFraction = 1, BlockFraction = 1, WarnEntries = 0,
        };
        var store = new LogStore(guardrail: options);

        await store.LoadFromPathsAsync([WriteLog("a.log", 10)], includeDebug: true, CancellationToken.None);

        Assert.True(store.IsLoaded);
        Assert.NotNull(store.LoadWarning);
        Assert.Equal(LoadRisk.Warn, store.LastLoadEstimate!.Risk);
    }

    [Fact]
    public void Hard_entry_cap_fits_the_block_share_of_ram()
    {
        // 16 GB available, block at 80%: cap * 512 B * 1.5 peak stays within that share,
        // and confirming past Block raises it to the whole available RAM.
        var available = 16L << 30;
        var cap = LoadEstimator.HardEntryCap(0, availableRamBytes: available);
        Assert.True(cap * LoadEstimator.RamBytesPerEntry * LoadEstimator.PeakFactor <= 0.80 * available);
        Assert.True(LoadEstimator.HardEntryCap(0, availableRamBytes: available, confirmedPastBlock: true) > cap);
        // Already-loaded entries eat into the same budget.
        Assert.True(LoadEstimator.HardEntryCap(1_000_000, availableRamBytes: available) < cap);
        // Unknown RAM still caps, generously, rather than not at all.
        Assert.True(LoadEstimator.HardEntryCap(0, availableRamBytes: 0) > 0);
    }

    [Fact]
    public async Task Minimal_lines_hit_the_hard_cap_instead_of_ooming()
    {
        // {} is a valid entry in 3 bytes: the byte-based estimate sees a tiny load, the
        // hard cap sees the real entry count. A minuscule block fraction keeps the cap at
        // its floor so the test needs only tens of thousands of lines.
        var path = Path.Combine(_dir, "minimal.log");
        File.WriteAllText(path, string.Concat(Enumerable.Repeat("{}\n", 100_000)), new UTF8Encoding(false));
        var options = new LoadGuardrailOptions
        {
            WarnFraction = 0, ConfirmFraction = 0.0005, BlockFraction = 0.001, WarnEntries = 0,
        };
        var store = new LogStore(guardrail: options);

        await store.LoadFromPathsAsync([path], includeDebug: true, CancellationToken.None);

        Assert.NotNull(store.LoadError);
        Assert.Contains("size guardrail", store.LoadError);
        Assert.False(store.IsLoaded);
    }

    [Fact]
    public async Task Normal_load_records_the_estimate()
    {
        var store = new LogStore();
        await store.LoadFromPathsAsync([WriteLog("a.log", 10)], includeDebug: true, CancellationToken.None);

        Assert.True(store.IsLoaded);
        Assert.NotNull(store.LastLoadEstimate);
        Assert.Equal(LoadRisk.None, store.LastLoadEstimate!.Risk);
        Assert.Null(store.LoadWarning);
    }
}
