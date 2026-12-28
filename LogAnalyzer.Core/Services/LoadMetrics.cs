namespace LogAnalyzer.Services;

/// <summary>How the last load went: where it came from, how long it took and how much it read.</summary>
/// <param name="Bytes">Size of the source files; null when the source has no size (a Grafana download).</param>
/// <param name="EstimatedEntries">What the guardrail predicted for this load (0 when it made no estimate).</param>
/// <param name="EstimatedRamBytes">Steady-state RAM the guardrail predicted for the loaded dataset (0 when it made no estimate).</param>
/// <param name="HeapDeltaBytes">Managed heap growth across the load, a cheap RAM-per-entry calibration point (null when not measured).</param>
/// <param name="Anonymized">The load ran with the anonymizer on, which makes it slower and allocate more (see the Resources page).</param>
public sealed record LoadMetrics(string Source, DateTime StartedUtc, TimeSpan Duration, long Rows, long? Bytes, bool Succeeded,
                                 long EstimatedEntries = 0, long? HeapDeltaBytes = null, long EstimatedRamBytes = 0, bool Anonymized = false)
{
    /// <summary>Actual rows over estimated rows; null without an estimate. Near 1 means <see cref="LoadEstimator.SourceBytesPerEntry"/> is well calibrated.</summary>
    public double? EstimateAccuracy => EstimatedEntries > 0 ? (double)Rows / EstimatedEntries : null;

    /// <summary>Observed heap bytes per entry (includes garbage not yet collected, so an upper-ish bound).</summary>
    public double? HeapBytesPerEntry => HeapDeltaBytes is { } d && Rows > 0 ? (double)d / Rows : null;

    /// <summary>Rows per second over the whole load (0 for an instant load).</summary>
    public double RowsPerSecond => Duration.TotalSeconds > 0 ? Rows / Duration.TotalSeconds : 0;
}

/// <summary>
/// Progress of the most recent Grafana download. <see cref="EndedUtc"/> is null while it still runs.
/// <see cref="Bytes"/> is the response body received so far (the JSON from the proxy).
/// </summary>
public sealed record GrafanaDownloadMetrics(DateTime StartedUtc, DateTime? EndedUtc, int Pages, long Lines, long Bytes)
{
    /// <summary>Lines per second from the start until the end, or until now while the download runs.</summary>
    public double LinesPerSecond(DateTime nowUtc)
    {
        var elapsed = (EndedUtc ?? nowUtc) - StartedUtc;
        return elapsed.TotalSeconds > 0 ? Lines / elapsed.TotalSeconds : 0;
    }

    /// <summary>Bytes per second from the start until the end, or until now while the download runs.</summary>
    public double BytesPerSecond(DateTime nowUtc)
    {
        var elapsed = (EndedUtc ?? nowUtc) - StartedUtc;
        return elapsed.TotalSeconds > 0 ? Bytes / elapsed.TotalSeconds : 0;
    }
}
