using Microsoft.Extensions.Configuration;

namespace LogAnalyzer.Services;

/// <summary>How risky a load looks, judged by its estimated peak memory against the RAM available.</summary>
public enum LoadRisk
{
    /// <summary>Load without saying anything.</summary>
    None,

    /// <summary>Load, but tell the user it is big.</summary>
    Warn,

    /// <summary>Ask before loading.</summary>
    Confirm,

    /// <summary>Refuse: at this size an out-of-memory crash is the likely outcome.</summary>
    Block,
}

/// <summary>
/// What a load is expected to cost, estimated from the source sizes before anything is parsed.
/// The whole dataset lives in RAM, so this is the number that decides whether a load is a
/// good idea at all — and until now nothing computed it: a 1 GB file simply tried, and the
/// failure mode was the process dying with the previous dataset still on screen.
/// </summary>
/// <param name="SourceBytes">Total size of the sources, decompressed where that applies (ZIP entries).</param>
/// <param name="EstimatedEntries">Entries the sources are expected to yield.</param>
/// <param name="AlreadyLoadedEntries">Entries already in RAM that stay there during the load (append).</param>
/// <param name="EstimatedRamBytes">Steady-state RAM of the resulting dataset.</param>
/// <param name="PeakRamBytes">Estimated peak during the load, transient copies included.</param>
/// <param name="AvailableRamBytes">RAM the runtime reports as available to this process.</param>
/// <param name="Risk">The guardrail verdict for this load.</param>
public sealed record LoadEstimate(
    long SourceBytes,
    long EstimatedEntries,
    long AlreadyLoadedEntries,
    long EstimatedRamBytes,
    long PeakRamBytes,
    long AvailableRamBytes,
    LoadRisk Risk)
{
    /// <summary>Peak as a fraction of the available RAM; 0 when that is unknown.</summary>
    public double PeakFraction => AvailableRamBytes > 0 ? (double)PeakRamBytes / AvailableRamBytes : 0;

    /// <summary>Human-readable byte size ("1.2 GB"), invariant so logs and tests agree.</summary>
    public static string FormatBytes(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double value = bytes;
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        return unit == 0
            ? $"{bytes} B"
            : FormattableString.Invariant($"{value:0.0} {units[unit]}");
    }
}

/// <summary>
/// Guardrail thresholds, read from the <c>LogAnalyzer:Load</c> section of <c>appsettings.json</c>
/// with the same hand-rolled pattern as <see cref="LogSettings"/> — no binder, safe defaults,
/// clamped values, so a typo can loosen the guardrail but never break startup.
/// </summary>
public sealed record LoadGuardrailOptions
{
    /// <summary>Configuration section the hosts read these from.</summary>
    public const string Section = "LogAnalyzer:Load";

    /// <summary>Warn when the estimated peak passes this fraction of the available RAM.</summary>
    public double WarnFraction { get; init; } = 0.25;

    /// <summary>Ask for confirmation past this fraction.</summary>
    public double ConfirmFraction { get; init; } = 0.40;

    /// <summary>Refuse past this fraction, unless <see cref="AllowOverrideBlock"/> is set.</summary>
    public double BlockFraction { get; init; } = 0.80;

    /// <summary>Let the user confirm their way past a <see cref="LoadRisk.Block"/> verdict.</summary>
    public bool AllowOverrideBlock { get; init; }

    /// <summary>
    /// Also warn above this many estimated entries however much RAM there is: query and UI
    /// times degrade long before memory runs out. 0 disables the absolute threshold.
    /// </summary>
    public long WarnEntries { get; init; } = 2_000_000;

    /// <summary>Reads the <c>LogAnalyzer:Load</c> section; anything absent or unparseable keeps its default.</summary>
    public static LoadGuardrailOptions FromConfiguration(IConfiguration? configuration)
    {
        if (configuration is null) return new LoadGuardrailOptions();

        var defaults = new LoadGuardrailOptions();

        double Fraction(string key, double fallback) =>
            double.TryParse(configuration[$"{Section}:{key}"],
                            System.Globalization.NumberStyles.Float,
                            System.Globalization.CultureInfo.InvariantCulture, out var value)
                ? Math.Clamp(value, 0, 1)
                : fallback;

        var warn = Fraction(nameof(WarnFraction), defaults.WarnFraction);
        var confirm = Math.Max(warn, Fraction(nameof(ConfirmFraction), defaults.ConfirmFraction));
        var block = Math.Max(confirm, Fraction(nameof(BlockFraction), defaults.BlockFraction));

        return new LoadGuardrailOptions
        {
            WarnFraction = warn,
            ConfirmFraction = confirm,
            BlockFraction = block,
            AllowOverrideBlock =
                bool.TryParse(configuration[$"{Section}:{nameof(AllowOverrideBlock)}"], out var allow)
                    ? allow
                    : defaults.AllowOverrideBlock,
            WarnEntries = long.TryParse(configuration[$"{Section}:{nameof(WarnEntries)}"], out var entries)
                ? Math.Max(0, entries)
                : defaults.WarnEntries,
        };
    }
}

/// <summary>
/// Turns source sizes into a <see cref="LoadEstimate"/>. Pure and synchronous so it is trivially
/// testable; <see cref="LogStore"/> owns the asking.
/// </summary>
public static class LoadEstimator
{
    /// <summary>
    /// Average bytes of one source line, measured on the sample corpus. This is <em>not</em>
    /// RAM per entry — confusing the two is exactly the mistake the guardrail exists to avoid.
    /// </summary>
    public const int SourceBytesPerEntry = 250;

    /// <summary>
    /// Estimated steady-state RAM per entry. Derived from the <c>LogEntry</c> layout (object +
    /// nine string references + caches ≈ 120 B, the message in UTF-16, list slot, three facet
    /// indexes and the Explorer's materialised copies), which puts a typical entry at
    /// 350–600 B. Measured on 1M synthetic entries (ScaleMeasurementTests, 21 Dec 2026):
    /// 424 B/entry steady state, 458 B/entry heap growth including garbage at the end of the
    /// load. 512 stays the deliberately conservative choice: a false warning
    /// costs one click, a false "fine" costs a crash.
    /// </summary>
    public const int RamBytesPerEntry = 512;

    /// <summary>
    /// Peak over steady state while loading: per-source lists and the merged list coexist, and
    /// the previous dataset is still alive until the new one is published.
    /// </summary>
    public const double PeakFactor = 1.5;

    /// <summary>
    /// Estimates a load of <paramref name="sourceBytes"/> on top of
    /// <paramref name="alreadyLoadedEntries"/> entries that stay in RAM (append).
    /// <paramref name="availableRamBytes"/> is injectable for tests; by default the runtime's
    /// own figure is used, which respects container limits where the OS total would not.
    /// </summary>
    public static LoadEstimate Estimate(
        long sourceBytes,
        long alreadyLoadedEntries,
        LoadGuardrailOptions? options = null,
        long? availableRamBytes = null)
    {
        options ??= new LoadGuardrailOptions();
        sourceBytes = Math.Max(0, sourceBytes);
        alreadyLoadedEntries = Math.Max(0, alreadyLoadedEntries);

        var estimatedEntries = sourceBytes == 0
            ? 0
            : (sourceBytes + SourceBytesPerEntry - 1) / SourceBytesPerEntry;

        var alreadyRam = alreadyLoadedEntries * RamBytesPerEntry;
        var newRam = estimatedEntries * RamBytesPerEntry;
        var estimatedRam = alreadyRam + newRam;
        var peakRam = alreadyRam + (long)(newRam * PeakFactor);

        var available = availableRamBytes ?? GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;

        var risk = LoadRisk.None;
        if (available > 0)
        {
            var fraction = (double)peakRam / available;
            if (fraction > options.BlockFraction) risk = LoadRisk.Block;
            else if (fraction > options.ConfirmFraction) risk = LoadRisk.Confirm;
            else if (fraction > options.WarnFraction) risk = LoadRisk.Warn;
        }

        if (risk == LoadRisk.None && options.WarnEntries > 0 &&
            estimatedEntries + alreadyLoadedEntries > options.WarnEntries)
        {
            risk = LoadRisk.Warn;
        }

        return new LoadEstimate(
            sourceBytes, estimatedEntries, alreadyLoadedEntries,
            estimatedRam, peakRam, available, risk);
    }

    /// <summary>
    /// Hard cap on entries one load may actually keep, enforced while parsing whatever the
    /// estimate said. The estimate divides source bytes by a typical line length, but a line
    /// can be as short as <c>{}</c> (3 bytes) and still be a full entry, so a crafted log or
    /// ZIP can hold ~80x the estimated entries and OOM the process the guardrail just waved
    /// through. The cap is what fits the guardrail's block share of the available RAM at peak;
    /// when the user explicitly confirmed past a Block verdict it rises to the whole available
    /// RAM, which is the physical limit either way. Unknown RAM falls back to a generous
    /// absolute cap rather than none.
    /// </summary>
    public static long HardEntryCap(
        long alreadyLoadedEntries,
        LoadGuardrailOptions? options = null,
        long? availableRamBytes = null,
        bool confirmedPastBlock = false)
    {
        options ??= new LoadGuardrailOptions();
        var available = availableRamBytes ?? GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
        if (available <= 0) return 50_000_000;

        var fraction = confirmedPastBlock ? 1.0 : options.BlockFraction;
        var alreadyRam = Math.Max(0, alreadyLoadedEntries) * RamBytesPerEntry;
        var budgetRam = fraction * available - alreadyRam;
        var cap = (long)(budgetRam / (RamBytesPerEntry * PeakFactor));
        return Math.Max(cap, 10_000);
    }

    /// <summary>
    /// The same estimate when the entry count is what is known — the Grafana stream, whose
    /// total size is not known until it has downloaded.
    /// </summary>
    public static LoadEstimate EstimateEntries(
        long entries,
        LoadGuardrailOptions? options = null,
        long? availableRamBytes = null)
        => Estimate(Math.Max(0, entries) * SourceBytesPerEntry, 0, options, availableRamBytes);
}
