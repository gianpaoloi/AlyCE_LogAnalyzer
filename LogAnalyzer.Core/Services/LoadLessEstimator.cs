namespace LogAnalyzer.Services;

/// <summary>
/// One sampled point of a source's time distribution: at <paramref name="OffsetFraction"/>
/// of its bytes, entries carry timestamps around <paramref name="Time"/> (the median of a
/// sampled block). A handful of these describes whether entries are spread evenly over the
/// source's span or burst at one end — the difference the old uniform assumption got wrong.
/// </summary>
public readonly record struct LoadSamplePoint(double OffsetFraction, DateTime Time);

/// <summary>
/// Estimates what a "load less" restriction actually keeps, and the hard cap that backs the
/// estimate up while parsing. Pure functions, so the burst cases are unit-testable without
/// touching the filesystem; <see cref="LogStore"/> owns the sampling and the asking.
/// </summary>
internal static class LoadLessEstimator
{
    /// <summary>
    /// Safety margin on a sampled kept-fraction: samples describe the distribution, they do
    /// not measure it, and under-estimating is the failure that costs RAM.
    /// </summary>
    private const double SampledMargin = 1.10;

    /// <summary>
    /// Wider margin when no samples exist and the fraction is the old uniform-over-the-span
    /// guess: a recent burst makes that guess optimistic by an order of magnitude, so it is
    /// trusted less. The parse-time cap (<see cref="EntryCap"/>) is the real backstop.
    /// </summary>
    private const double UnsampledMargin = 1.25;

    /// <summary>
    /// Share of a source's bytes expected to fall at or after <paramref name="since"/>.
    /// With sample points, the byte offset where timestamps cross <paramref name="since"/>
    /// is interpolated between the neighbouring samples: evenly spread entries reproduce
    /// the uniform fraction, while a burst of recent entries — timestamps staying old for
    /// most of the file, then jumping — correctly keeps most of the source.
    /// </summary>
    public static double FractionWithin(
        DateTime? first, DateTime? last, IReadOnlyList<LoadSamplePoint>? samples, DateTime since)
    {
        if (first is not { } firstTime || last is not { } lastTime) return 1;   // unknown: keep it, parse decides
        if (lastTime < since) return 0;
        if (firstTime >= since || lastTime <= firstTime) return 1;

        if (samples is null || samples.Count == 0)
        {
            var uniform = (lastTime - since).TotalSeconds / (lastTime - firstTime).TotalSeconds;
            return Math.Min(1, uniform * UnsampledMargin);
        }

        // Walk the (offset, time) curve from (0, first) to (1, last), keeping times
        // monotonic — a multi-threaded writer can interleave lines, samples included —
        // and find the segment where it crosses the cutoff.
        var prevOffset = 0.0;
        var prevTime = firstTime;
        foreach (var point in samples.OrderBy(p => p.OffsetFraction))
        {
            var offset = Math.Clamp(point.OffsetFraction, prevOffset, 1);
            var time = point.Time > prevTime ? point.Time : prevTime;
            if (time >= since)
                return Math.Min(1, (1 - Crossing(prevOffset, prevTime, offset, time, since)) * SampledMargin);
            prevOffset = offset;
            prevTime = time;
        }

        return Math.Min(1, (1 - Crossing(prevOffset, prevTime, 1, lastTime, since)) * SampledMargin);
    }

    /// <summary>Byte offset where the segment (offsetA,timeA)-(offsetB,timeB) reaches <paramref name="since"/>.</summary>
    private static double Crossing(double offsetA, DateTime timeA, double offsetB, DateTime timeB, DateTime since)
    {
        if (timeB <= timeA) return offsetA;
        var share = (since - timeA).TotalSeconds / (timeB - timeA).TotalSeconds;
        return offsetA + (offsetB - offsetA) * Math.Clamp(share, 0, 1);
    }

    /// <summary>
    /// Hard cap on entries a restricted load may actually keep, enforced while parsing.
    /// The user picked "load less" because the whole input did not fit, so silently keeping
    /// far more than the confirmed estimate — a burst the samples missed, recent lines much
    /// shorter than old ones — must stop the load instead of blowing the RAM budget the
    /// guardrail just negotiated. The cap is the estimate plus a material margin
    /// (half again, or ten thousand entries, whichever is larger), tightened to the
    /// guardrail's block threshold when that sits above the estimate: crossing into
    /// "refuse" territory is never what was confirmed.
    /// </summary>
    public static long EntryCap(
        long estimatedEntries, long alreadyLoadedEntries,
        LoadGuardrailOptions options, long availableRamBytes)
    {
        var material = Math.Max(estimatedEntries * 3 / 2, estimatedEntries + 10_000);
        if (availableRamBytes <= 0) return material;

        var alreadyRam = alreadyLoadedEntries * LoadEstimator.RamBytesPerEntry;
        var blockBudgetRam = options.BlockFraction * availableRamBytes - alreadyRam;
        var blockCap = (long)(blockBudgetRam / (LoadEstimator.RamBytesPerEntry * LoadEstimator.PeakFactor));
        return blockCap > estimatedEntries ? Math.Min(material, blockCap) : material;
    }

    /// <summary>
    /// List capacity for one source under a restriction: sized by the bytes expected to be
    /// kept, not the whole source, so a window that keeps a tenth of a huge file does not
    /// preallocate for all of it.
    /// </summary>
    public static int CapacityFor(long sizeHint, double keptFraction, int maxCapacity)
    {
        var keptBytes = (long)(Math.Max(0, sizeHint) * Math.Clamp(keptFraction, 0, 1));
        return keptBytes <= 0
            ? 1024
            : (int)Math.Clamp(keptBytes / LoadEstimator.SourceBytesPerEntry, 1024, maxCapacity);
    }
}

/// <summary>
/// Shared counter enforcing <see cref="LoadLessEstimator.EntryCap"/> across the parallel
/// parse workers. Workers report kept entries in batches, so the overshoot past the cap is
/// bounded by one batch per worker — a few thousand entries, not a second dataset.
/// </summary>
internal sealed class KeptEntryBudget(long limit, bool isHardCap = false)
{
    private long _kept;
    private volatile bool _exceeded;

    public long Limit { get; } = limit;
    public long Kept => Interlocked.Read(ref _kept);

    /// <exception cref="LoadLessLimitExceededException">The cap was crossed.</exception>
    public void Add(long count)
    {
        if (count <= 0)
        {
            if (_exceeded) throw new LoadLessLimitExceededException(Limit, Kept, isHardCap);
            return;
        }

        var kept = Interlocked.Add(ref _kept, count);
        if (kept > Limit)
        {
            _exceeded = true;
            throw new LoadLessLimitExceededException(Limit, kept, isHardCap);
        }
    }

    /// <summary>Throws if another worker already crossed the cap.</summary>
    public void ThrowIfExceeded()
    {
        if (_exceeded) throw new LoadLessLimitExceededException(Limit, Kept, isHardCap);
    }
}

/// <summary>
/// A restricted load kept materially more entries than its confirmed estimate, so it was
/// stopped rather than allowed to outgrow the RAM budget the guardrail negotiated.
/// </summary>
internal sealed class LoadLessLimitExceededException(long limit, long kept, bool isHardCap = false)
    : Exception($"kept {kept:N0} entries, over the {limit:N0} cap")
{
    public long Limit { get; } = limit;
    public long Kept { get; } = kept;

    /// <summary>True for the RAM hard cap on an unrestricted load, false for a load-less cap.</summary>
    public bool IsHardCap { get; } = isHardCap;
}
