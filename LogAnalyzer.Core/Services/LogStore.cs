using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using LogAnalyzer.Models;
using LogAnalyzer.Models.Query;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace LogAnalyzer.Services;

/// <summary>
/// In-memory store of parsed log entries. Holds one <see cref="LogDataset"/> at a time and
/// replaces it wholesale — at the end of a load, and progressively while a long one runs, each
/// partial snapshot marked <see cref="LogDataset.IsPartial"/> — so a query always reads one
/// consistent snapshot, never a list being mutated under it.
/// <para>
/// Registered per user session in the web host and as a singleton in the desktop app — see the
/// service registrations for why.
/// </para>
/// </summary>
public sealed class LogStore
{
    /// <summary>Largest single uploaded <c>.log</c> (or Grafana export) accepted, spooled or not.</summary>
    public const long MaxUploadFileBytes = 500L * 1024 * 1024;

    /// <summary>Largest uploaded ZIP accepted. The entries inside have their own ceilings below.</summary>
    public const long MaxZipUploadBytes = 2L * 1024 * 1024 * 1024;

    /// <summary>
    /// Ceiling on the temp files one drop may spool before the guardrail ever sees the load.
    /// Without it, a hundred maximum-size files fill the temp disk first and ask questions later;
    /// 4 GB is already far past what the RAM guardrail would let through as a dataset.
    /// </summary>
    public const long MaxSpoolBytes = 4L * 1024 * 1024 * 1024;

    /// <summary>Most entries one uploaded ZIP may hold, log files or not.</summary>
    public const int MaxZipEntries = 10_000;

    /// <summary>
    /// Ceiling on the declared decompressed size of the <c>.log</c> entries in one ZIP. The RAM
    /// guardrail judges the same total before parsing; this refuses the absurd outright, before
    /// any estimate dialog.
    /// </summary>
    public const long MaxZipDecompressedBytes = 16L * 1024 * 1024 * 1024;

    private readonly ILogger<LogStore> _log;
    private readonly LoadGuardrailOptions _guardrailDefault;
    private readonly LoadLimitsSettings? _limits;
    private readonly AnonymizerSettings _anonymizerSettings;

    // The limits the user edited win over the configured ones; read per use so a change applies to the next load.
    private LoadGuardrailOptions _guardrail => _limits?.Current ?? _guardrailDefault;

    /// <summary>
    /// Writes to the app log through the standard logging pipeline. Null in tests, where nothing
    /// is written. <paramref name="guardrail"/> defaults to the built-in thresholds.
    /// <paramref name="anonymizer"/> supplies the rules used when <see cref="AnonymizeOnLoad"/> is on.
    /// <paramref name="limits"/> holds the thresholds edited in the app and overrides <paramref name="guardrail"/>.
    /// </summary>
    public LogStore(ILogger<LogStore>? logger = null, LoadGuardrailOptions? guardrail = null, AnonymizerSettings? anonymizer = null,
                    LoadLimitsSettings? limits = null)
    {
        _log = logger ?? NullLogger<LogStore>.Instance;
        _guardrailDefault = guardrail ?? new LoadGuardrailOptions();
        _limits = limits;
        _anonymizerSettings = anonymizer ?? new AnonymizerSettings();
    }

    /// <summary>
    /// Anonymizes the text of every line as it is loaded (see <see cref="AnonymizerSettings"/>). Off by default;
    /// read when a load starts, so a reload picks up the current choice.
    /// </summary>
    public bool AnonymizeOnLoad { get; set; }

    private LogAnonymizer? _loadAnonymizer;
    private long _incompleteAtLoadStart;

    private LogParser NewLoadParser()
    {
        DatasetAnonymized = AnonymizeOnLoad;
        _loadAnonymizer = AnonymizeOnLoad ? _anonymizerSettings.GetAnonymizer() : null;
        _incompleteAtLoadStart = _loadAnonymizer?.IncompleteCount ?? 0;
        return new() { Anonymizer = _loadAnonymizer };
    }

    /// <summary>
    /// A regex timeout during anonymization must never pass silently: the dataset is marked
    /// anonymized, so the user has to know some texts may still hold values a rule meant to hide.
    /// </summary>
    private void WarnIfAnonymizationIncomplete(LogAnonymizer? anonymizer, long incompleteBefore)
    {
        if (anonymizer is null) return;
        var incomplete = anonymizer.IncompleteCount - incompleteBefore;
        if (incomplete <= 0) return;
        var warning = $"Anonymization incomplete: {incomplete:N0} text(s) could not be fully anonymized " +
                      "(a regex rule timed out) and may still contain values the rules were meant to hide.";
        LoadWarning = string.IsNullOrEmpty(LoadWarning) ? warning : LoadWarning + " " + warning;
        _log.LogWarning("Anonymization incomplete: {Count} text(s) timed out", incomplete);
    }

    /// <summary>True when the loaded lines have been anonymized, at load time or afterwards by <see cref="AnonymizeLoadedAsync"/>.</summary>
    public bool DatasetAnonymized { get; private set; }

    /// <summary>
    /// Anonymizes the lines already loaded with the saved rules, replacing the dataset. Works for every
    /// kind of load, including uploads and pasted text that cannot be re-read.
    /// </summary>
    public async Task AnonymizeLoadedAsync()
    {
        var current = _data;
        if (IsLoading || current.Stats is null || DatasetAnonymized) return;

        var anonymizer = _anonymizerSettings.GetAnonymizer();
        var incompleteBefore = anonymizer.IncompleteCount;
        var dataset = await Task.Run(() =>
        {
            var sources = new System.Collections.Concurrent.ConcurrentDictionary<string, string>(StringComparer.Ordinal);
            var source = current.Entries;
            var result = new LogEntry[source.Count];
            Parallel.For(0, source.Count, i =>
            {
                var e = source[i];
                result[i] = new LogEntry
                {
                    Time = e.Time,
                    Level = e.Level,
                    ThreadId = anonymizer.Field(e.ThreadId) ?? "",
                    Environment = anonymizer.Environment(e.Environment),
                    Username = anonymizer.User(e.Username),
                    Company = anonymizer.Company(e.Company),
                    Cid = anonymizer.Field(e.Cid),
                    Message = anonymizer.Text(e.Message, e.Username) ?? "",
                    Logger = anonymizer.Field(e.Logger) ?? "",
                    SourceFile = sources.GetOrAdd(e.SourceFile, s => anonymizer.Text(s) ?? ""),
                };
            });

            return BuildDataset(result.ToList(), current.Stats.FileCount, current.LoadedPath ?? "",
                                current.IsPartial, current.ExpectedEntries);
        });

        _data = dataset;
        DatasetAnonymized = true;
        WarnIfAnonymizationIncomplete(anonymizer, incompleteBefore);
        RaiseDataset();
    }

    private const int MaxEstimatedCapacity = 4_000_000;

    /// <summary>
    /// Floor between progress notifications. A load raised one event per file, and each one made
    /// every open page redo its full query — the Explorer re-filtered the whole previous dataset
    /// once per file, and triage re-clustered it. Only the counters changed.
    /// </summary>
    private const int ProgressThrottleMs = 250;

    /// <summary>How often a Grafana download publishes the lines it has so far. Each publish rebuilds the stats and indexes.</summary>
    private const int StreamPublishIntervalMs = 1500;
    private volatile LogDataset _data = LogDataset.Empty;
    private int _loading;                        // 0/1 via Interlocked: only one load at a time
    private CancellationTokenSource? _loadCts;
    private long _lastProgressAt;

    // Not volatile: these are touched with Interlocked / Volatile helpers, and taking a ref to a
    // volatile field drops the volatility (CS0420) anyway.
    private int _filesProcessed;
    private volatile int _filesTotal;
    private long _entriesParsed;
    private long _bytesRead;
    private long _bytesTotal;   // via Volatile helpers, like _bytesRead
    private long _datasetVersion;

    /// <summary>
    /// Floor between progressive publishes of a local load. Each publish merges the finished
    /// sources and rebuilds stats and facet indexes, so publishing per file on a folder of
    /// small files would cost more than the parse. Internal and settable so tests can observe
    /// intermediate publishes without waiting out the real interval.
    /// </summary>
    internal TimeSpan PartialPublishInterval { get; set; } = TimeSpan.FromMilliseconds(StreamPublishIntervalMs);

    public IReadOnlyList<LogEntry> Entries => _data.Entries;
    public LogStats? Stats => _data.Stats;
    public string? LoadedPath => _data.LoadedPath;
    public bool IsLoaded => _data.Stats is not null;
    /// <summary>
    /// Whether DEBUG lines are loaded. On by default so a first load shows everything; the size
    /// guardrail offers "skip DEBUG" when that turns out to be too much.
    /// </summary>
    public bool IncludeDebug { get; set; } = true;

    // ---- progress state, observed by the UI while a load runs ----
    public bool IsLoading => Volatile.Read(ref _loading) == 1;
    public int FilesProcessed => Volatile.Read(ref _filesProcessed);
    public int FilesTotal => _filesTotal;
    public long EntriesParsed => Interlocked.Read(ref _entriesParsed);

    /// <summary>Source bytes consumed by the running (or last) load, for byte-based progress.</summary>
    public long BytesRead => Interlocked.Read(ref _bytesRead);

    /// <summary>Total source bytes of the running (or last) load; 0 when unknown (Grafana).</summary>
    public long BytesTotal => Volatile.Read(ref _bytesTotal);

    /// <summary>Version of the currently published snapshot; grows with every publish.</summary>
    public long DatasetVersion => _data.Version;

    /// <summary>True when the published snapshot is a partial load (still running, or cancelled).</summary>
    public bool IsPartial => _data.IsPartial;

    public string? LoadError { get; private set; }

    /// <summary>The most recent load, successful or not. Null until one has run.</summary>
    public LoadMetrics? LastLoad { get; private set; }

    /// <summary>
    /// The size estimate computed before the most recent load started. Null until one has run.
    /// Kept after the load so the UI can show what was expected next to what arrived, and so
    /// every real load is a free calibration point for <see cref="LoadEstimator.RamBytesPerEntry"/>.
    /// </summary>
    public LoadEstimate? LastLoadEstimate { get; private set; }

    /// <summary>
    /// Set when the most recent load was large enough to warn about but not to ask about
    /// (<see cref="LoadRisk.Warn"/>). Null otherwise.
    /// </summary>
    public string? LoadWarning { get; private set; }

    /// <summary>
    /// Asked before a load whose estimate reaches <see cref="LoadRisk.Confirm"/> (or
    /// <see cref="LoadRisk.Block"/> when the options allow overriding it). Return false to
    /// refuse the load; the dataset already in place is left untouched. The host injects this
    /// because only the UI can ask — <see cref="LogStore"/> owns <em>when</em> to ask, which
    /// keeps every entry point (folder, drop, ZIP, upload, paste, Grafana) behind the same
    /// guardrail. When null, Confirm loads proceed and Block loads are refused.
    /// </summary>
    public Func<LoadEstimate, Task<bool>>? ConfirmLargeLoad { get; set; }

    /// <summary>
    /// Richer form of <see cref="ConfirmLargeLoad"/>, and preferred over it when set: besides yes/no
    /// the user can pick a smaller part to load (only the last N days, no DEBUG lines). This is also
    /// the only way out of a load the guardrail blocks outright, which a plain yes/no can only refuse.
    /// </summary>
    public Func<LoadEstimate, LoadChoiceContext, Task<LoadChoice>>? ChooseLargeLoad { get; set; }

    /// <summary>
    /// What the user cut away when the guardrail was answered with a smaller part, e.g.
    /// "last 7 days" — shown next to the result so a partial window is never mistaken for the whole input.
    /// Null when everything was loaded.
    /// </summary>
    public string? LoadRestrictionNote { get; private set; }

    /// <summary>The most recent Grafana download, while it runs and after it ends. Null until one has run.</summary>
    public GrafanaDownloadMetrics? Grafana { get; private set; }

    /// <summary>True while a running load can still be cancelled.</summary>
    public bool CanCancel => _loadCts is not null;

    /// <summary>Status text for a step that has no file counts (the Grafana download). Null otherwise.</summary>
    public string? BusyText => _busyText;
    private volatile string? _busyText;

    /// <summary>Raised when the loaded dataset is replaced, or a load finishes or fails.</summary>
    public event Action? DatasetChanged;

    /// <summary>Raised while a load runs, throttled. Only the progress counters have changed.</summary>
    public event Action? ProgressChanged;

    private void RaiseDataset() => DatasetChanged?.Invoke();

    private void RaiseProgress(bool force = false)
    {
        if (!force)
        {
            var now = Environment.TickCount64;
            if (now - Interlocked.Read(ref _lastProgressAt) < ProgressThrottleMs) return;
            Interlocked.Exchange(ref _lastProgressAt, now);
        }

        ProgressChanged?.Invoke();
    }

    /// <summary>
    /// Asks a running load to stop. If a partial snapshot was already published it stays, marked
    /// partial — the user has seen those lines and cancelling must not take them away. Before
    /// the first publish, the dataset already in place is left alone.
    /// </summary>
    public void CancelLoad()
    {
        try { _loadCts?.Cancel(); } catch (ObjectDisposedException) { /* already finished */ }
    }

    /// <summary>
    /// Re-reads the files or folder of the current load from disk, after clearing it. Only available for
    /// loads that came from paths; a load from browser uploads, pasted text or Grafana has nothing on disk to re-read.
    /// </summary>
    public bool CanReload => _reloadSource is not null && !IsLoading;

    public async Task ReloadAsync(CancellationToken ct)
    {
        var reload = _reloadSource;
        if (reload is null || IsLoading) return;

        Clear();
        await reload(IncludeDebug, ct);
    }

    /// <summary>Re-runs the last load: a disk load (files or folder) or a Grafana query. Set after each such load.</summary>
    private Func<bool, CancellationToken, Task>? _reloadSource;

    /// <summary>Clears the currently loaded dataset and resets progress/error state.</summary>
    public void Clear()
    {
        if (IsLoading) return;

        _reloadSource = null;
        _data = LogDataset.Empty;
        DatasetAnonymized = false;
        LoadError = null;
        LoadWarning = null;
        LoadRestrictionNote = null;
        _filesProcessed = 0;
        _filesTotal = 0;
        Interlocked.Exchange(ref _entriesParsed, 0);
        Interlocked.Exchange(ref _bytesRead, 0);
        Volatile.Write(ref _bytesTotal, 0);
        RaiseDataset();
    }

    // ---------------------------------------------------------------- loading

    /// <summary>
    /// Loads dropped filesystem paths. Supports one .zip file or one/many .log files.
    /// </summary>
    public async Task LoadFromPathsAsync(IEnumerable<string> paths, bool includeDebug, CancellationToken ct)
    {
        var given = paths.ToList();
        await LoadPathsAsync(given, includeDebug, ct);
        // Remembered only after the load itself, which may pass through LoadFromZipAsync and clear it.
        _reloadSource = (debug, token) => LoadFromPathsAsync(given, debug, token);
    }

    private async Task LoadPathsAsync(IEnumerable<string> paths, bool includeDebug, CancellationToken ct)
    {
        var list = paths
            .Where(p => !string.IsNullOrWhiteSpace(p) && File.Exists(p))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var zipFiles = list.Where(p => p.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)).ToList();
        var logFiles = list.Where(p => p.EndsWith(".log", StringComparison.OrdinalIgnoreCase) ||
                                       GrafanaExport.IsExportName(p)).ToList();

        if (zipFiles.Count > 1 || (zipFiles.Count > 0 && logFiles.Count > 0))
        {
            LoadError = "Use one ZIP file or one/more LOG or JSON files, not both together.";
            RaiseDataset();
            return;
        }

        if (zipFiles.Count == 1)
        {
            await using var stream = File.OpenRead(zipFiles[0]);
            await LoadFromZipAsync(stream, zipFiles[0], includeDebug, ct);
            return;
        }

        if (logFiles.Count > 0)
        {
            // One load for the whole set, not one per file: appending each file separately re-sorted
            // everything already loaded, so dropping N files cost N sorts of a growing list.
            var label = logFiles.Count == 1
                ? logFiles[0]
                : $"{logFiles.Count} files";
            await LoadFilesAsync(logFiles, label, includeDebug, ct);
            return;
        }

        LoadError = "Only .zip, .log and .json files are supported.";
        RaiseDataset();
    }

    /// <summary>
    /// Parses <c>.log</c> files and Grafana <c>.json</c> exports as one load. An export is converted
    /// to a temporary JSON-lines file first, so it reads through the same path as a <c>.log</c>.
    /// </summary>
    private async Task LoadFilesAsync(IReadOnlyList<string> paths, string label, bool includeDebug, CancellationToken ct)
    {
        var temps = new List<string>();
        try
        {
            var sources = new List<LoadSource>(paths.Count);
            foreach (var path in paths)
            {
                if (!GrafanaExport.IsExportName(path))
                {
                    sources.Add(FileSource(path));
                    continue;
                }

                await using var json = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
                                                      bufferSize: 64 * 1024, useAsync: true);
                var temp = await ConvertExportToTempLogAsync(json, temps, MaxSpoolBytes, ct);
                sources.Add(FileSource(temp) with { Name = Path.GetFileName(path) });
            }

            await RunLoadAsync(sources, label, includeDebug, parallel: true, append: false, ct);
        }
        catch (OperationCanceledException)
        {
            LoadError = "Load cancelled.";
            RaiseDataset();
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "Load failed (files)");
            LoadError = ex.Message;
            RaiseDataset();
        }
        finally
        {
            foreach (var temp in temps)
            {
                try { File.Delete(temp); } catch { /* best effort */ }
            }
        }
    }

    /// <summary>
    /// Converts a Grafana export into a new temporary <c>.log</c> file and records its path in
    /// <paramref name="temps"/> before writing, so the caller deletes it even when the conversion fails.
    /// </summary>
    /// <exception cref="InvalidDataException">The JSON is not a Grafana export, or holds no log records.</exception>
    private static async Task<string> ConvertExportToTempLogAsync(
        Stream json, List<string> temps, long spoolBudgetBytes, CancellationToken ct)
    {
        var temp = Path.Combine(Path.GetTempPath(), $"alyce-grafana-{Guid.NewGuid():N}.log");
        temps.Add(temp);

        // Downloaded log content in a shared temp folder: owner-only from creation on Unix.
        await using (var target = PrivateFiles.Create(temp, useAsync: true))
        {
            // The converted log counts against the same spool ceiling as a plain upload: a small
            // export must not expand into an unbounded temp file.
            await using var capped = new CappedWriteStream(
                target, spoolBudgetBytes, "The converted Grafana export");
            var result = await GrafanaExport.ConvertAsync(
                new CappedReadStream(json, MaxUploadFileBytes, "The Grafana export"), capped, ct);
            if (result.Written == 0)
                throw new InvalidDataException("The Grafana export contains no log records.");
        }

        return temp;
    }

    /// <summary>
    /// Downloads the lines a Grafana Loki query matches into a temporary <c>.log</c> file, then loads
    /// that file as one source named after the query. Errors (bad token, unreachable Grafana, empty
    /// result) end up in <see cref="LoadError"/> like any other failed load.
    /// </summary>
    public async Task LoadFromGrafanaAsync(LokiQuery query, GrafanaCredential credential, bool includeDebug, CancellationToken ct)
    {
        _reloadSource = null;
        await LoadGrafanaAsync(query, credential, includeDebug, ct);
        // Reload re-runs the same Loki query. The credential is kept in memory for this session only.
        _reloadSource = (debug, token) => LoadFromGrafanaAsync(query, credential, debug, token);
    }

    private async Task LoadGrafanaAsync(LokiQuery query, GrafanaCredential credential, bool includeDebug, CancellationToken ct)
    {
        // Holds the same load flag as every other load, so the spinner, the Cancel button and the
        // "one load at a time" rule all apply to the download as well.
        if (Interlocked.CompareExchange(ref _loading, 1, 0) == 1) return;

        var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        _loadCts = cts;
        LoadError = null;
        LoadWarning = null;
        LoadRestrictionNote = null;
        _filesProcessed = 0;
        _filesTotal = 1;
        Interlocked.Exchange(ref _entriesParsed, 0);
        Interlocked.Exchange(ref _bytesRead, 0);
        Volatile.Write(ref _bytesTotal, 0);
        Interlocked.Exchange(ref _lastProgressAt, 0);
        _busyText = "Connecting to Grafana…";
        RaiseProgress(force: true);

        var startedUtc = DateTime.UtcNow;
        var stopwatch = Stopwatch.StartNew();
        Grafana = new GrafanaDownloadMetrics(startedUtc, null, 0, 0, 0);

        // Each page is parsed as it arrives and the lines so far are published now and then, so the
        // Overview, Explorer and Triage show them while the rest of the range is still downloading.
        var label = query.Label;
        var parser = NewLoadParser();
        var entries = new List<LogEntry>();
        DateTime? newest = null;
        long lastPublish = 0;
        // The highest risk level already put to the user. Confirming at Confirm does not
        // pre-approve Block: crossing into a higher level asks again.
        var guardrailAskedAt = LoadRisk.None;
        var confirmedPastBlock = false;

        using var loki = new GrafanaLokiClient();
        try
        {
            var result = await loki.DownloadAsync(query, credential, Stream.Null, DateTimeOffset.UtcNow, cts.Token,
                onPage: written =>
                {
                    _busyText = newest is DateTime reached
                        ? $"Downloading from Grafana… {written:N0} lines, up to {reached:yyyy-MM-dd HH:mm:ss}"
                        : $"Downloading from Grafana… {written:N0} lines";
                    Interlocked.Exchange(ref _entriesParsed, entries.Count);
                    Grafana = Grafana! with { Pages = Grafana.Pages + 1, Lines = written, Bytes = loki.BytesReceived };
                    RaiseProgress();
                },
                onLines: async lines =>
                {
                    foreach (var line in lines)
                    {
                        var entry = parser.TryParse(line, label);
                        if (entry is null) continue;
                        if (!includeDebug && LogLevels.IsDebug(entry.Level)) continue;
                        entries.Add(entry);
                    }

                    if (entries.Count > 0) newest = entries[^1].Time;

                    // A Grafana download has no size up front, so the guardrail watches the
                    // running count instead: ask when the estimate reaches Confirm, and ask
                    // again if it later reaches Block — a yes at Confirm was given for a
                    // smaller download than the one now arriving. Refusing stops the download
                    // and keeps what already arrived. Asked before the hard cap below, so a
                    // confirmed override can raise that cap first, as in a file load.
                    var estimate = LoadEstimator.EstimateEntries(entries.Count, _guardrail);
                    if (estimate.Risk >= LoadRisk.Confirm && estimate.Risk > guardrailAskedAt)
                    {
                        guardrailAskedAt = estimate.Risk;
                        LastLoadEstimate = estimate;
                        if ((await CheckGuardrailAsync(estimate, cts.Token)).Kind != LoadChoiceKind.Proceed)
                            cts.Cancel();
                        else if (estimate.Risk == LoadRisk.Block)
                            confirmedPastBlock = true;
                    }

                    // Hard RAM cap, like every other load: a stream has no size up front,
                    // so the running count is the only thing that can stop it in time.
                    if (entries.Count > LoadEstimator.HardEntryCap(
                            0, _guardrail, confirmedPastBlock: confirmedPastBlock))
                    {
                        LoadError = "Download stopped by the size guardrail: Grafana returned more " +
                                    "entries than fit the available memory. Narrow the query or the time range.";
                        cts.Cancel();
                    }

                    var now = Environment.TickCount64;
                    if (now - lastPublish >= StreamPublishIntervalMs)
                    {
                        lastPublish = now;
                        await PublishStreamedAsync(entries, label);
                    }
                });

            if (result.Written == 0)
                throw new InvalidDataException("Grafana returned no log lines for this query and time range.");
        }
        catch (OperationCanceledException)
        {
            // The hard-cap stop above cancels too; its explanation must survive.
            LoadError ??= "Load cancelled.";
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "Load failed (Grafana/Loki)");
            LoadError = ex.Message;
        }

        // Keeps every line that arrived, so a cancelled or failed load still shows what it had.
        // A cancelled download publishes as partial: the range was not covered to the end.
        _busyText = null;
        _filesProcessed = 1;
        await PublishStreamedAsync(entries, label, isPartial: LoadError is not null);

        var endedUtc = DateTime.UtcNow;
        Grafana = Grafana! with { EndedUtc = endedUtc, Bytes = loki.BytesReceived };
        WarnIfAnonymizationIncomplete(_loadAnonymizer, _incompleteAtLoadStart);
        LastLoad = new LoadMetrics($"Grafana: {label}", startedUtc, stopwatch.Elapsed, entries.Count, loki.BytesReceived, LoadError is null);
        ReleaseLoad(cts);
    }

    /// <summary>
    /// Applies the size guardrail to one estimate. A refusal sets <see cref="LoadError"/> to a
    /// message distinct from a user cancellation, so the UI and the metrics can tell "too big" apart
    /// from "stopped". <see cref="LoadChoiceKind.Restrict"/> is only returned when
    /// <paramref name="canRestrict"/> is true: the caller then loads a smaller part and asks again.
    /// </summary>
    private async Task<LoadChoice> CheckGuardrailAsync(
        LoadEstimate estimate, CancellationToken ct, bool canRestrict = false, bool debugIncluded = false)
    {
        if (estimate.Risk == LoadRisk.None) return LoadChoice.Proceed;

        var summary =
            $"~{estimate.EstimatedEntries:N0} entries, estimated RAM " +
            $"{LoadEstimate.FormatBytes(estimate.EstimatedRamBytes)} " +
            $"(peak {LoadEstimate.FormatBytes(estimate.PeakRamBytes)}) of " +
            $"{LoadEstimate.FormatBytes(estimate.AvailableRamBytes)} available";

        if (estimate.Risk == LoadRisk.Warn)
        {
            LoadWarning = $"Large load: {summary}.";
            _log.LogWarning($"Load guardrail warning: {summary}");
            return LoadChoice.Proceed;
        }

        var canLoadAnyway = estimate.Risk != LoadRisk.Block || _guardrail.AllowOverrideBlock;
        var canAsk = ChooseLargeLoad is not null && (canLoadAnyway || canRestrict);

        if (!canLoadAnyway && !canAsk)
        {
            LoadError = $"Load refused by the size guardrail: {summary}. " +
                        "Split the files, load a shorter range, or raise LogAnalyzer:Load:BlockFraction.";
            _log.LogWarning($"Load guardrail blocked a load: {summary}");
            return LoadChoice.Cancel;
        }

        if (ChooseLargeLoad is null && ConfirmLargeLoad is null)
        {
            // Nobody to ask (tests, headless host): Confirm proceeds, an overridable Block
            // still refuses — overriding is a decision, not a default.
            if (estimate.Risk == LoadRisk.Block)
            {
                LoadError = $"Load refused by the size guardrail: {summary}.";
                return LoadChoice.Cancel;
            }

            _log.LogWarning($"Load guardrail: proceeding without confirmation: {summary}");
            return LoadChoice.Proceed;
        }

        LoadChoice choice;
        try
        {
            choice = ChooseLargeLoad is not null
                ? await ChooseLargeLoad(estimate, new LoadChoiceContext(canRestrict, canLoadAnyway, debugIncluded))
                : await ConfirmLargeLoad!(estimate) ? LoadChoice.Proceed : LoadChoice.Cancel;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            // A broken confirmation dialog must not become a silent yes on a huge load.
            _log.LogError(ex, "Load guardrail confirmation failed");
            choice = LoadChoice.Cancel;
        }

        // A dialog that offers more than the load allows is answered as a refusal, not obeyed.
        if (choice.Kind == LoadChoiceKind.Restrict && (!canRestrict || choice.Restriction is not { IsEmpty: false }))
            choice = LoadChoice.Cancel;
        if (choice.Kind == LoadChoiceKind.Proceed && !canLoadAnyway)
            choice = LoadChoice.Cancel;

        if (choice.Kind == LoadChoiceKind.Cancel)
            LoadError = $"Load cancelled by user (size guardrail): {summary}.";

        return choice;
    }
    /// <summary>
    /// Publishes the lines streamed so far as the dataset. The list is copied first, because the pages
    /// read the dataset while more lines keep arriving. Lines are kept in time order, as in a file load.
    /// </summary>
    private async Task PublishStreamedAsync(List<LogEntry> entries, string label, bool isPartial = true)
    {
        if (entries.Count == 0) return;

        var snapshot = entries.ToList();
        var dataset = await Task.Run(() =>
            BuildDataset(InTimeOrder(snapshot) as List<LogEntry> ?? snapshot.ToList(), fileCount: 1, label,
                         isPartial: isPartial));

        _data = dataset;
        Interlocked.Exchange(ref _entriesParsed, dataset.Entries.Count);
        RaiseDataset();
    }

    /// <summary>Loads every *.log file in <paramref name="folder"/>. Optionally skips DEBUG entries.</summary>
    public async Task LoadAsync(string folder, bool includeDebug, CancellationToken ct)
    {
        await LoadFolderAsync(folder, includeDebug, ct);
        _reloadSource = (debug, token) => LoadAsync(folder, debug, token);
    }

    private async Task LoadFolderAsync(string folder, bool includeDebug, CancellationToken ct)
    {
        List<LoadSource> sources;
        try
        {
            if (!Directory.Exists(folder))
                throw new DirectoryNotFoundException($"Folder not found: {folder}");

            sources = Directory.GetFiles(folder, "*.log").OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
                               .Select(FileSource).ToList();
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "Load failed (folder)");
            LoadError = ex.Message;
            RaiseDataset();
            return;
        }

        await RunLoadAsync(sources, folder, includeDebug, parallel: true, append: false, ct);
    }

    /// <summary>
    /// Loads every *.log entry inside an uploaded ZIP. The stream is copied to a temp file first
    /// (ZipArchive needs a seekable source), then each entry is parsed like a folder load.
    /// </summary>
    public Task LoadFromZipAsync(Stream zipStream, string displayName, bool includeDebug, CancellationToken ct) =>
        LoadFromZipAsync(zipStream, displayName, includeDebug, ct,
                         MaxZipUploadBytes, MaxZipEntries, MaxZipDecompressedBytes);

    /// <summary>Test seam: the same ZIP load with ceilings small enough for a test to reach.</summary>
    internal async Task LoadFromZipAsync(Stream zipStream, string displayName, bool includeDebug,
                                         CancellationToken ct, long maxZipBytes, int maxEntries,
                                         long maxDecompressedBytes)
    {
        _reloadSource = null;
        if (IsLoading) return;
        // Not GetTempFileName: that one creates the file to reserve the name and gives up once
        // 65 535 stale .tmp files exist in the temp folder.
        var temp = Path.Combine(Path.GetTempPath(), $"alyce-{Guid.NewGuid():N}.zip");
        try
        {
            await using (var fs = PrivateFiles.Create(temp))
                await ByteCaps.CopyCappedAsync(zipStream, fs, maxZipBytes, "The uploaded ZIP", ct);

            List<LoadSource> sources;
            using (var archive = ZipFile.OpenRead(temp))
            {
                if (archive.Entries.Count > maxEntries)
                    throw new InvalidDataException(
                        $"The ZIP holds {archive.Entries.Count:N0} entries, over the {maxEntries:N0} " +
                        "this app loads. Split the archive.");

                var logs = archive.Entries
                    .Select((entry, index) => (Entry: entry, Index: index))
                    .Where(x => !string.IsNullOrEmpty(x.Entry.Name) &&
                                x.Entry.Name.EndsWith(".log", StringComparison.OrdinalIgnoreCase))
                    .ToList();

                // Two entries with one name are ambiguous — which copy is the log? — and reading
                // by name would silently parse the first copy twice. Refused, with the name.
                var duplicate = logs.GroupBy(x => x.Entry.FullName, StringComparer.OrdinalIgnoreCase)
                                    .FirstOrDefault(g => g.Count() > 1);
                if (duplicate is not null)
                    throw new InvalidDataException(
                        $"The ZIP holds more than one entry named '{duplicate.Key}', so it is not " +
                        "clear which copy to load. Rename or remove the duplicates.");

                var decompressed = logs.Sum(x => x.Entry.Length);
                if (decompressed > maxDecompressedBytes)
                    throw new InvalidDataException(
                        $"The .log entries in the ZIP expand to {LoadEstimate.FormatBytes(decompressed)}, " +
                        $"over the {LoadEstimate.FormatBytes(maxDecompressedBytes)} this app loads. " +
                        "Split the archive.");

                sources = logs
                    .OrderBy(x => x.Entry.FullName, StringComparer.OrdinalIgnoreCase)
                    .Select(x => ZipSource(temp, x.Index, x.Entry))
                    .ToList();
            }

            if (sources.Count == 0)
            {
                LoadError = "The ZIP contains no .log files.";
                RaiseDataset();
                return;
            }

            await RunLoadAsync(sources, displayName, includeDebug, parallel: true, append: false, ct);
        }
        catch (OperationCanceledException)
        {
            LoadError = "Load cancelled.";
            RaiseDataset();
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "Load failed (ZIP)");
            LoadError = ex.Message;
            RaiseDataset();
        }
        finally
        {
            try { File.Delete(temp); } catch { /* best effort */ }
        }
    }

    /// <summary>
    /// Appends entries from uploaded .log files and Grafana .json exports to the existing dataset. If nothing is loaded, this
    /// acts like a fresh load.
    /// <para>
    /// Each upload is copied to a temp file before anything is parsed, the same way a ZIP upload is.
    /// A browser upload stream supports <em>async reads only</em> — reading one synchronously throws
    /// "Synchronous reads are not supported." — and only one can be in flight at a time, whereas the
    /// parser reads synchronously and on all cores. Copying first also gets each upload off the wire
    /// promptly instead of holding it open for as long as parsing takes.
    /// </para>
    /// <para>
    /// The spool is bounded either way: per file and in total (<see cref="MaxSpoolBytes"/>), aborting
    /// with an error instead of filling the temp disk. When the caller knows the sizes up front —
    /// a browser file does — the size guardrail is also judged on them <em>before</em> anything is
    /// copied, so a load the user is going to refuse never reaches the disk at all.
    /// </para>
    /// </summary>
    /// <param name="files">Name, declared size in bytes (negative when unknown) and stream opener.</param>
    public Task EnqueueFromStreamsAsync(
        IReadOnlyList<(string Name, long Size, Func<Stream> Open)> files, bool includeDebug, CancellationToken ct) =>
        EnqueueFromStreamsAsync(files, includeDebug, ct, MaxSpoolBytes);

    /// <summary>The same upload with unknown sizes: the spool ceilings still apply while copying.</summary>
    public Task EnqueueFromStreamsAsync(
        IReadOnlyList<(string Name, Func<Stream> Open)> files, bool includeDebug, CancellationToken ct) =>
        EnqueueFromStreamsAsync(
            files.Select(f => (f.Name, -1L, f.Open)).ToList(), includeDebug, ct, MaxSpoolBytes);

    /// <summary>Test seam: the same upload with a spool ceiling small enough for a test to reach.</summary>
    internal async Task EnqueueFromStreamsAsync(
        IReadOnlyList<(string Name, long Size, Func<Stream> Open)> files, bool includeDebug,
        CancellationToken ct, long maxSpoolBytes)
    {
        _reloadSource = null;
        if (IsLoading) return;
        var spooled = new List<string>(files.Count);
        try
        {
            var sizesKnown = files.All(f => f.Size >= 0);
            long declaredTotal = 0;
            var guardrailPreChecked = false;
            if (sizesKnown)
            {
                foreach (var (name, size, _) in files)
                {
                    if (size > MaxUploadFileBytes)
                        throw new InvalidDataException(
                            $"'{name}' is {LoadEstimate.FormatBytes(size)}, over the " +
                            $"{LoadEstimate.FormatBytes(MaxUploadFileBytes)} per-file upload limit.");
                    declaredTotal += size;
                }

                if (declaredTotal > maxSpoolBytes)
                    throw new InvalidDataException(
                        $"The dropped files total {LoadEstimate.FormatBytes(declaredTotal)}, over the " +
                        $"{LoadEstimate.FormatBytes(maxSpoolBytes)} that may be spooled for one load. " +
                        "Drop fewer or smaller files.");

                // Judged before the spool, on the declared sizes. A refusal here costs no disk;
                // a yes is remembered so the load itself does not ask a second time — unless what
                // actually arrived is larger than declared, which is checked after the copy.
                var estimate = LoadEstimator.Estimate(declaredTotal, _data.Entries.Count, _guardrail);
                if (estimate.Risk >= LoadRisk.Confirm)
                {
                    LastLoadEstimate = estimate;
                    if ((await CheckGuardrailAsync(estimate, ct)).Kind != LoadChoiceKind.Proceed)
                    {
                        RaiseDataset();
                        return;
                    }

                    guardrailPreChecked = true;
                }
            }

            var sources = new List<LoadSource>(files.Count);
            long spooledBytes = 0;
            foreach (var (name, _, open) in files)
            {
                await using var source = open();
                var budget = maxSpoolBytes - spooledBytes;

                if (GrafanaExport.IsExportName(name))
                {
                    // A Grafana export is converted to a temp .log while it is copied off the wire.
                    var converted = await ConvertExportToTempLogAsync(source, spooled, budget, ct);
                    spooledBytes += new FileInfo(converted).Length;
                    sources.Add(FileSource(converted) with { Name = name });
                    continue;
                }

                var temp = Path.Combine(Path.GetTempPath(), $"alyce-upload-{Guid.NewGuid():N}.log");
                spooled.Add(temp);

                await using (var target = PrivateFiles.Create(temp, useAsync: true))
                {
                    spooledBytes += await ByteCaps.CopyCappedAsync(
                        source, target, Math.Min(MaxUploadFileBytes, budget), $"'{name}'", ct);
                }

                // Reads from the temp copy, but keeps the name the user recognises.
                sources.Add(FileSource(temp) with { Name = name });
            }

            // The pre-check only stands while reality stayed within what was declared. A converted
            // export can grow past its input size; then the load asks again with the real numbers.
            guardrailPreChecked &= sources.Sum(x => x.SizeHint) <= declaredTotal;

            var label = files.Count == 1 ? files[0].Name : $"{files.Count} files";
            await RunLoadAsync(sources, label, includeDebug, parallel: true, append: true, ct,
                               guardrailPreChecked);
        }
        catch (OperationCanceledException)
        {
            LoadError = "Load cancelled.";
            RaiseDataset();
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "Load failed (upload)");
            LoadError = ex.Message;
            RaiseDataset();
        }
        finally
        {
            foreach (var temp in spooled)
            {
                try { File.Delete(temp); } catch { /* best effort */ }
            }
        }
    }

    /// <summary>
    /// Appends log lines pasted from the clipboard, exactly as if they had been dropped as one .log
    /// file named <paramref name="name"/>. Text with no parseable line is refused with an error
    /// instead of publishing an empty dataset.
    /// </summary>
    public async Task LoadFromTextAsync(string text, string name, bool includeDebug, CancellationToken ct)
    {
        _reloadSource = null;
        if (IsLoading) return;

        var bytes = Encoding.UTF8.GetBytes(text ?? string.Empty);
        if (!ContainsLogLine(bytes, includeDebug))
        {
            LoadError = includeDebug || !ContainsLogLine(bytes, includeDebug: true)
                ? "The clipboard holds no recognizable log lines."
                : "The clipboard holds only DEBUG lines — tick \"include DEBUG\" to load them.";
            RaiseDataset();
            return;
        }

        var source = new LoadSource(name, bytes.Length, () => new MemoryStream(bytes, writable: false));
        await RunLoadAsync(new List<LoadSource> { source }, name, includeDebug, parallel: false, append: true, ct);
    }

    private static bool ContainsLogLine(byte[] bytes, bool includeDebug)
    {
        var parser = new LogParser();
        using var lines = new Utf8LineReader(new MemoryStream(bytes, writable: false));
        while (lines.TryReadLine(out var line))
        {
            var entry = parser.TryParse(line, string.Empty);
            if (entry is not null && (includeDebug || !LogLevels.IsDebug(entry.Level))) return true;
        }

        return false;
    }

    /// <summary>
    /// The one place a load actually happens: parse the sources, merge them into time order and
    /// publish a new dataset. Progress, cancellation and error reporting are shared by every entry
    /// point so they cannot drift apart.
    /// </summary>
    private async Task RunLoadAsync(
        List<LoadSource> sources, string label, bool includeDebug, bool parallel, bool append, CancellationToken ct,
        bool guardrailPreChecked = false)
    {
        if (Interlocked.CompareExchange(ref _loading, 1, 0) == 1) return;

        await PublishLoadAsync(sources, label, includeDebug, parallel, append,
                               CancellationTokenSource.CreateLinkedTokenSource(ct), guardrailPreChecked);
    }

    /// <summary>
    /// Parses and publishes the sources. The caller must already hold the load flag; this releases it.
    /// </summary>
    private async Task PublishLoadAsync(
        List<LoadSource> sources, string label, bool includeDebug, bool parallel, bool append,
        CancellationTokenSource cts, bool guardrailPreChecked = false)
    {
        _loadCts = cts;
        LoadError = null;
        LoadWarning = null;
        LoadRestrictionNote = null;
        _filesProcessed = 0;
        _filesTotal = sources.Count;
        var previous = _data;
        Interlocked.Exchange(ref _entriesParsed, append ? previous.Entries.Count : 0);
        Interlocked.Exchange(ref _bytesRead, 0);
        Volatile.Write(ref _bytesTotal, sources.Sum(s => s.SizeHint));
        Interlocked.Exchange(ref _lastProgressAt, 0);
        RaiseProgress(force: true);

        var startedUtc = DateTime.UtcNow;
        var stopwatch = Stopwatch.StartNew();
        var bytes = sources.Sum(s => s.SizeHint);
        long estimatedEntries = 0, estimatedRam = 0;
        var heapBefore = GC.GetTotalMemory(forceFullCollection: false);
        _log.LogDebug($"Loading {sources.Count} source(s), {bytes:N0} bytes, append={append}: {string.Join(", ", sources.Select(s => s.Name))}");

        try
        {
            // The guardrail runs before a single line is parsed: the sizes are already known
            // here for every source kind (ZIP entries report their decompressed length, uploads
            // have been spooled to temp files), and refusing now costs nothing.
            var estimate = LoadEstimator.Estimate(
                bytes, append ? previous.Entries.Count : 0, _guardrail);
            LastLoadEstimate = estimate;
            estimatedEntries = estimate.EstimatedEntries;
            estimatedRam = estimate.EstimatedRamBytes;
            var token = cts.Token;

            // Asked again after each "load less" answer, with the estimate of what is left: a
            // window that still does not fit must not slip through just because the user chose one.
            LoadRestriction? restriction = null;
            DateTime? since = null;
            SourceSpan[]? spans = null;
            double[]? keptFractions = null;   // per kept source, aligned with `sources`
            var candidates = sources;
            for (var round = 0; ; round++)
            {
                // Already asked on the declared sizes before the spool, and what arrived stayed
                // within them: asking again would be the same question twice.
                var choice = guardrailPreChecked
                    ? LoadChoice.Proceed
                    : await CheckGuardrailAsync(estimate, token, canRestrict: true, debugIncluded: includeDebug);
                if (choice.Kind == LoadChoiceKind.Cancel) return;
                if (choice.Kind == LoadChoiceKind.Proceed) break;

                restriction = restriction is null ? choice.Restriction! : restriction.Combine(choice.Restriction!);
                if (restriction.SkipDebug) includeDebug = false;
                if (round >= 4) break;

                // What is left is measured, not assumed: the scan samples each source's
                // time distribution (and its DEBUG share), so a burst of recent entries
                // estimates as the large kept share it is, instead of the small share a
                // uniform-over-the-span guess would claim. Skipping DEBUG is measured the
                // same way rather than taken on trust.
                _filesTotal = sources.Count;
                spans ??= await Task.Run(() => ScanSpans(candidates, token), token);

                if (restriction.Window is { } window)
                {
                    var newest = spans.Where(s => s.Last is not null).Select(s => s.Last!.Value).DefaultIfEmpty().Max();
                    if (newest == default)
                    {
                        LoadError = "Cannot restrict the load: no timestamps were found in the sources.";
                        return;
                    }

                    since = newest - window;
                }

                var kept = new List<LoadSource>();
                var fractions = new List<double>();
                double keptBytes = 0;
                for (var i = 0; i < candidates.Count; i++)
                {
                    var fraction = since is { } cutoff
                        ? LoadLessEstimator.FractionWithin(spans[i].First, spans[i].Last, spans[i].Samples, cutoff)
                        : 1;
                    if (restriction.SkipDebug)
                        fraction *= 1 - spans[i].DebugFraction;
                    if (fraction <= 0) continue;
                    kept.Add(candidates[i]);
                    fractions.Add(fraction);
                    keptBytes += candidates[i].SizeHint * fraction;
                }

                if (kept.Count == 0)
                {
                    LoadError = $"Nothing to load: no entries fall in the {restriction.Describe()}.";
                    return;
                }

                sources = kept;
                keptFractions = fractions.ToArray();
                estimate = LoadEstimator.Estimate((long)keptBytes, append ? previous.Entries.Count : 0, _guardrail);
                LastLoadEstimate = estimate;
            }

            if (restriction is not null)
            {
                LoadRestrictionNote = since is { } from
                    ? $"{restriction.Describe()} (from {from:yyyy-MM-dd HH:mm})"
                    : restriction.Describe();
                _log.LogInformation($"Load restricted by the user: {LoadRestrictionNote}; ~{estimate.EstimatedEntries:N0} entries expected");
                estimatedEntries = estimate.EstimatedEntries;
                estimatedRam = estimate.EstimatedRamBytes;
                _filesTotal = sources.Count;
                Volatile.Write(ref _bytesTotal, sources.Sum(s => s.SizeHint));
            }

            var fileCount = append ? (previous.Stats?.FileCount ?? 0) + sources.Count : sources.Count;
            var path = append && !string.IsNullOrEmpty(previous.LoadedPath)
                ? $"{previous.LoadedPath} + {label}"
                : label;
            var expected = (append ? previous.Entries.Count : 0) + estimate.EstimatedEntries;

            // Progressive publishing, per completed source: while the rest still parses, the
            // finished sources are merged (with the previous dataset, when appending) and
            // published as a partial snapshot, throttled so the merge + stats + index rebuild
            // cannot dominate the parse. A fast load never reaches the first interval and
            // publishes exactly once, as before.
            var publishGate = new object();
            var completed = new IReadOnlyList<LogEntry>?[sources.Count];
            var completedCount = 0;
            long publishedEntries = 0;
            var lastPublishAt = stopwatch.Elapsed;
            var publishedPartial = false;

            void OnSourceCompleted(int index, IReadOnlyList<LogEntry> entries)
            {
                lock (publishGate)
                {
                    completed[index] = entries;
                    completedCount++;
                    if (completedCount >= sources.Count) return;   // the final publish covers it

                    var soFar = completed.Sum(r => r?.Count ?? 0);
                    var grown = soFar - publishedEntries;
                    var due = stopwatch.Elapsed - lastPublishAt >= PartialPublishInterval;
                    // Publish only on a meaningful step: at least 5% of the estimate or 50k
                    // entries since the last publish, whichever comes first.
                    var meaningful = grown >= Math.Min(50_000, Math.Max(1, estimate.EstimatedEntries / 20));
                    if (!due || !meaningful) return;

                    var runs = new List<IReadOnlyList<LogEntry>>();
                    if (append && previous.Entries.Count > 0) runs.Add(previous.Entries);
                    runs.AddRange(completed.Where(r => r is not null).Cast<IReadOnlyList<LogEntry>>());
                    var partial = BuildDataset(MergeInTimeOrder(runs), fileCount, path,
                                               isPartial: true, expectedEntries: expected);
                    _data = partial;
                    publishedEntries = soFar;
                    lastPublishAt = stopwatch.Elapsed;
                    publishedPartial = true;
                }
                RaiseDataset();
            }

            // Single-file range parsing publishes completed prefix ranges the same way:
            // in file order, throttled, never a later range before an earlier one.
            void OnPrefixCompleted(IReadOnlyList<IReadOnlyList<LogEntry>> prefixRanges)
            {
                lock (publishGate)
                {
                    // The ranges arrive unmerged on purpose: most completions are
                    // throttled away here, and merging first would copy the whole
                    // prefix for a publish that never happens.
                    var prefixCount = prefixRanges.Sum(r => r.Count);
                    var grown = prefixCount - publishedEntries;
                    var due = stopwatch.Elapsed - lastPublishAt >= PartialPublishInterval;
                    var meaningful = grown >= Math.Min(50_000, Math.Max(1, estimate.EstimatedEntries / 20));
                    if (!due || !meaningful) return;

                    var runs = new List<IReadOnlyList<LogEntry>>();
                    if (append && previous.Entries.Count > 0) runs.Add(previous.Entries);
                    runs.AddRange(prefixRanges);
                    _data = BuildDataset(MergeInTimeOrder(runs), fileCount, path,
                                         isPartial: true, expectedEntries: expected);
                    publishedEntries = prefixCount;
                    lastPublishAt = stopwatch.Elapsed;
                    publishedPartial = true;
                }
                RaiseDataset();
            }

            // Every load carries a hard cap on what it may actually keep. A restricted load
            // is capped near its confirmed estimate; an unrestricted one is capped by RAM,
            // because the estimate assumes a typical line length and a crafted log of
            // minimal lines ({}) holds far more entries than its bytes suggest. Either way
            // reality exceeding the budget stops the load instead of OOMing the process.
            var budget = restriction is null
                ? new KeptEntryBudget(
                    LoadEstimator.HardEntryCap(
                        append ? previous.Entries.Count : 0, _guardrail,
                        estimate.AvailableRamBytes, confirmedPastBlock: estimate.Risk == LoadRisk.Block),
                    isHardCap: true)
                : new KeptEntryBudget(LoadLessEstimator.EntryCap(
                    estimate.EstimatedEntries, append ? previous.Entries.Count : 0,
                    _guardrail, estimate.AvailableRamBytes));

            try
            {
                var dataset = await Task.Run(() =>
                {
                    var parsed = ParseSources(sources, includeDebug, parallel,
                                              append ? previous.Entries.Count : 0, token, OnSourceCompleted, since,
                                              keptFractions, budget, OnPrefixCompleted);
                    token.ThrowIfCancellationRequested();

                    // Both sides are already in time order, so appending is a merge rather than a
                    // re-sort of everything loaded so far.
                    var all = append && previous.Entries.Count > 0
                        ? MergeInTimeOrder(new[] { previous.Entries, parsed })
                        : parsed;

                    return BuildDataset(all, fileCount, path, expectedEntries: expected);
                }, token);

                _data = dataset;
                Interlocked.Exchange(ref _entriesParsed, dataset.Entries.Count);
                Interlocked.Exchange(ref _bytesRead, BytesTotal);
                _log.LogInformation($"Loaded {dataset.Entries.Count:N0} entries from {sources.Count} source(s) in {stopwatch.ElapsedMilliseconds:N0} ms");
            }
            catch (LoadLessLimitExceededException ex)
            {
                // The restriction kept far more than its confirmed estimate. Like a cancel,
                // an already-published partial stays; otherwise the previous dataset is
                // untouched and the user can pick a shorter window with real numbers.
                _log.LogWarning(
                    $"Load-less cap exceeded: kept {ex.Kept:N0} entries over the {ex.Limit:N0} cap " +
                    $"(~{estimate.EstimatedEntries:N0} estimated)");
                LoadError = ex.IsHardCap
                    ? $"Load stopped by the size guardrail: the sources hold more than " +
                      $"{ex.Limit:N0} entries (~{estimate.EstimatedEntries:N0} were estimated from " +
                      "their size), more than fits the available memory. The lines are far " +
                      "shorter than a typical log line. Split the files or load a shorter window." +
                      (publishedPartial ? " Showing the partial result." : "")
                    : $"Load stopped by the size guardrail: the restricted load kept more than " +
                      $"{ex.Limit:N0} entries (~{estimate.EstimatedEntries:N0} were estimated) — " +
                      "the chosen window holds more than the sample suggested. " +
                      "Choose a shorter window or split the files." +
                      (publishedPartial ? " Showing the partial result." : "");
            }
            catch (OperationCanceledException)
            {
                // Cancel keeps the partial: what was already published stays on screen, marked
                // partial. Before the first publish nothing was shown, so the previous dataset
                // is still the one in place.
                LoadError = publishedPartial
                    ? "Load cancelled — showing the partial result."
                    : "Load cancelled.";
            }
        }
        catch (OperationCanceledException)
        {
            LoadError = "Load cancelled.";
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "Load failed (dataset build)");
            LoadError = ex.Message;
        }
        finally
        {
            var heapDelta = GC.GetTotalMemory(forceFullCollection: false) - heapBefore;
            LastLoad = new LoadMetrics(label, startedUtc, stopwatch.Elapsed, Entries.Count, bytes, LoadError is null,
                                       estimatedEntries, heapDelta, estimatedRam, DatasetAnonymized);
            WarnIfAnonymizationIncomplete(_loadAnonymizer, _incompleteAtLoadStart);
            if (LastLoad.EstimateAccuracy is { } accuracy && LastLoad.HeapBytesPerEntry is { } perEntry)
                _log.LogInformation($"Load calibration: {Entries.Count:N0} entries vs ~{estimatedEntries:N0} estimated (x{accuracy:F2}), heap delta {perEntry:N0} B/entry");
            ReleaseLoad(cts);
        }
    }

    /// <summary>
    /// Builds the dataset and its statistics from lines already in time order. Statistics and the facet
    /// indexes are independent passes over the list, so they run side by side.
    /// </summary>
    private LogDataset BuildDataset(List<LogEntry> all, int fileCount, string path,
                                    bool isPartial = false, long? expectedEntries = null)
    {
        LogStats? stats = null;
        LogDataset? built = null;
        var version = Interlocked.Increment(ref _datasetVersion);
        Parallel.Invoke(
            () => stats = ComputeStats(all, fileCount),
            () => built = new LogDataset(all, null, path, isPartial, expectedEntries, version));

        built!.AttachStats(stats!);
        return built;
    }

    /// <summary>Marks the load finished: clears the busy state, drops the cancel handle and notifies the UI.</summary>
    private void ReleaseLoad(CancellationTokenSource cts)
    {
        _loadCts = null;
        _busyText = null;
        cts.Dispose();
        Volatile.Write(ref _loading, 0);
        RaiseDataset();
    }

    /// <summary>
    /// Parses every source and returns one list in time order. Files are independent, so they are
    /// parsed on all cores; each worker keeps its own <see cref="LogParser"/> because the intern
    /// pool inside one is not thread-safe.
    /// </summary>
    private List<LogEntry> ParseSources(
        List<LoadSource> sources, bool includeDebug, bool parallel, long alreadyCounted, CancellationToken ct,
        Action<int, IReadOnlyList<LogEntry>>? onSourceCompleted = null, DateTime? since = null,
        double[]? keptFractions = null, KeptEntryBudget? budget = null,
        Action<IReadOnlyList<IReadOnlyList<LogEntry>>>? onPrefixCompleted = null)
    {
        var perSource = new IReadOnlyList<LogEntry>[sources.Count];
        var parsed = alreadyCounted;

        void ParseOne(int index, LogParser parser)
        {
            perSource[index] = ParseSource(sources[index], parser, includeDebug, ct,
                bytes => Interlocked.Add(ref _bytesRead, bytes), since,
                keptFractions is not null && index < keptFractions.Length ? keptFractions[index] : 1,
                budget);
            Interlocked.Increment(ref _filesProcessed);
            Interlocked.Exchange(ref _entriesParsed, Interlocked.Add(ref parsed, perSource[index].Count));
            RaiseProgress();
            onSourceCompleted?.Invoke(index, perSource[index]);
        }

        if (parallel && sources.Count == 1 &&
            TryParseSingleSourceInRanges(sources[0], includeDebug, ct, since,
                keptFractions is { Length: > 0 } ? keptFractions[0] : 1, budget,
                batch =>
                {
                    Interlocked.Exchange(ref _entriesParsed, Interlocked.Add(ref parsed, batch));
                    RaiseProgress();
                },
                onPrefixCompleted) is { } ranged)
        {
            perSource[0] = ranged;
            Interlocked.Increment(ref _filesProcessed);
            RaiseProgress();
            onSourceCompleted?.Invoke(0, ranged);
        }
        else if (parallel && sources.Count > 1)
        {
            var options = new ParallelOptions
            {
                CancellationToken = ct,
                MaxDegreeOfParallelism = Math.Max(1, Math.Min(Environment.ProcessorCount, sources.Count)),
            };

            try
            {
                Parallel.For(0, sources.Count, options,
                    () => NewLoadParser(),
                    (index, _, parser) => { ParseOne(index, parser); return parser; },
                    _ => { });
            }
            catch (AggregateException ex) when (
                ex.InnerExceptions.OfType<LoadLessLimitExceededException>().Any())
            {
                // The cap is one verdict, not one failure per worker.
                throw ex.InnerExceptions.OfType<LoadLessLimitExceededException>().First();
            }
        }
        else
        {
            var parser = NewLoadParser();
            for (var i = 0; i < sources.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                ParseOne(i, parser);
            }
        }

        return MergeInTimeOrder(perSource);
    }

    private static IReadOnlyList<LogEntry> ParseSource(
        LoadSource source, LogParser parser, bool includeDebug, CancellationToken ct,
        Action<long>? onBytesConsumed = null, DateTime? since = null,
        double keptFraction = 1, KeptEntryBudget? budget = null)
    {
        // Sized by what the restriction is expected to keep, not by the whole source:
        // a window keeping a tenth of a huge file must not preallocate for all of it.
        var capacity = LoadLessEstimator.CapacityFor(source.SizeHint, keptFraction, MaxEstimatedCapacity);
        using var stream = source.Open();
        return ParseStream(stream, source.Name, parser, includeDebug, ct, capacity,
                           onBytesConsumed, since, budget);
    }

    private static IReadOnlyList<LogEntry> ParseStream(
        Stream stream, string sourceName, LogParser parser, bool includeDebug, CancellationToken ct,
        int capacity, Action<long>? onBytesConsumed = null, DateTime? since = null,
        KeptEntryBudget? budget = null, Action<int>? onEntriesKept = null)
    {
        var list = new List<LogEntry>(capacity);
        using var lines = new Utf8LineReader(stream);

        var sinceCheck = 0;
        long reportedBytes = 0;
        var keptSinceReport = 0;
        while (lines.TryReadLine(out var line))
        {
            if (++sinceCheck >= 4096)
            {
                sinceCheck = 0;
                ct.ThrowIfCancellationRequested();
                budget?.ThrowIfExceeded();
                // Byte progress rides the same checkpoint: reporting per line would contend
                // on the shared counter from every worker.
                var consumed = lines.BytesConsumed;
                if (consumed > reportedBytes)
                {
                    onBytesConsumed?.Invoke(consumed - reportedBytes);
                    reportedBytes = consumed;
                }
            }

            var entry = parser.TryParse(line, sourceName);
            if (entry is null) continue;
            if (!includeDebug && LogLevels.IsDebug(entry.Level)) continue;
            if (since is { } cutoff && entry.Time < cutoff) continue;
            list.Add(entry);

            // Report kept entries to the shared cap in batches: contention stays negligible
            // and the overshoot past the cap is at most one batch per worker.
            if (++keptSinceReport >= 1024)
            {
                budget?.Add(keptSinceReport);
                onEntriesKept?.Invoke(keptSinceReport);
                keptSinceReport = 0;
            }
        }

        budget?.Add(keptSinceReport);
        if (keptSinceReport > 0) onEntriesKept?.Invoke(keptSinceReport);

        var totalConsumed = lines.BytesConsumed;
        if (totalConsumed > reportedBytes) onBytesConsumed?.Invoke(totalConsumed - reportedBytes);

        return InTimeOrder(list);
    }

    // Single-file parallel parsing (priority plan Phase 1). Files below 64 MB stay
    // sequential: before/after benchmarks (docs/parallel-parsing-benchmarks-2026-12.md)
    // showed files just above the original 8 MB threshold loading slower in parallel
    // (10 MB: +55-139%, 50 MB: +19% in the interleaved harness), while 100 MB and up
    // gained. Internal and settable so equivalence tests can force tiny ranges on
    // small corpora.
    internal static long ParallelParseMinBytes = 64L * 1024 * 1024;
    internal static long ParallelParseRangeBytes = 8L * 1024 * 1024;

    // Mirrors Utf8LineReader.MaxLineBytes: a line longer than this is discarded whole by
    // the sequential reader, so range alignment must never start inside one and parse
    // its tail as a fresh line.
    private const long MaxLineBytesForAlignment = 8L * 1024 * 1024;

    /// <summary>
    /// Parses one large seekable source as byte ranges aligned to line boundaries, one
    /// worker per range, then merges the ranges in file order. Returns null when the
    /// source is not eligible (small, non-seekable such as a ZIP entry, or one core),
    /// leaving the sequential parser in charge. The guardrail budget is the load-wide
    /// one shared by every worker, cancellation stops all of them, and completed
    /// prefix ranges are published in order through <paramref name="onPrefixCompleted"/>.
    /// </summary>
    private IReadOnlyList<LogEntry>? TryParseSingleSourceInRanges(
        LoadSource source, bool includeDebug, CancellationToken ct, DateTime? since,
        double keptFraction, KeptEntryBudget? budget, Action<int> onEntriesKept,
        Action<IReadOnlyList<IReadOnlyList<LogEntry>>>? onPrefixCompleted)
    {
        if (Environment.ProcessorCount <= 1) return null;

        long length;
        long[] starts;
        using (var probe = source.Open())
        {
            if (!probe.CanSeek) return null;
            length = probe.Length;
            if (length < ParallelParseMinBytes) return null;

            // More ranges than cores (up to four per core), scheduled by Parallel.For:
            // with exactly one range per core the slowest range is the load time, and
            // line cost varies enough (anonymizer hits, long exceptions) for that tail
            // to waste a visible share of the gain. Extra ranges only add small lists;
            // the merge copies the same references either way.
            var ranges = (int)Math.Clamp(length / Math.Max(1, ParallelParseRangeBytes),
                                         Environment.ProcessorCount, Environment.ProcessorCount * 4);
            starts = new long[ranges];
            for (var i = 1; i < ranges; i++)
            {
                ct.ThrowIfCancellationRequested();
                starts[i] = AlignToLineStart(probe, length * i / ranges, length);
            }
        }

        // Alignment can collapse neighbouring ranges (one enormous line); keep each
        // distinct start once so the ranges still cover the file exactly once.
        starts = starts.Distinct().OrderBy(x => x).ToArray();
        if (starts.Length < 2) return null;

        var perRange = new IReadOnlyList<LogEntry>?[starts.Length];
        var prefixGate = new object();
        var prefixDone = 0;

        void ParseRange(int index, LogParser parser)
        {
            var start = starts[index];
            var end = index + 1 < starts.Length ? starts[index + 1] : length;
            var capacity = LoadLessEstimator.CapacityFor(
                (long)((end - start) * keptFraction), 1, MaxEstimatedCapacity);
            using var stream = source.Open();
            stream.Seek(start, SeekOrigin.Begin);
            using var bounded = new BoundedReadStream(stream, end - start);
            perRange[index] = ParseStream(bounded, source.Name, parser, includeDebug, ct,
                capacity, bytes => Interlocked.Add(ref _bytesRead, bytes), since, budget,
                onEntriesKept);

            if (onPrefixCompleted is null) return;
            IReadOnlyList<LogEntry>[]? prefix = null;
            lock (prefixGate)
            {
                // Publish only a completed prefix, never a later range before an
                // earlier one, and only when the prefix actually grew. The ranges go
                // unmerged: the caller throttles publishes and merges only then.
                var done = 0;
                while (done < perRange.Length && perRange[done] is not null) done++;
                if (done > prefixDone && done < perRange.Length)
                {
                    prefixDone = done;
                    prefix = perRange.Take(done).Cast<IReadOnlyList<LogEntry>>().ToArray();
                }
            }
            if (prefix is not null) onPrefixCompleted(prefix);
        }

        var options = new ParallelOptions
        {
            CancellationToken = ct,
            MaxDegreeOfParallelism = Math.Min(Environment.ProcessorCount, starts.Length),
        };
        try
        {
            Parallel.For(0, starts.Length, options,
                () => NewLoadParser(),
                (index, _, parser) => { ParseRange(index, parser); return parser; },
                _ => { });
        }
        catch (AggregateException ex) when (
            ex.InnerExceptions.OfType<LoadLessLimitExceededException>().Any())
        {
            throw ex.InnerExceptions.OfType<LoadLessLimitExceededException>().First();
        }
        catch (AggregateException ex) when (
            ex.InnerExceptions.All(e => e is OperationCanceledException))
        {
            throw new OperationCanceledException(ct);
        }

        return MergeInTimeOrder(perRange.Cast<IReadOnlyList<LogEntry>>().ToArray());
    }

    /// <summary>
    /// First line start at or after <paramref name="nominal"/>: just past the next
    /// newline, or the end of the file. When the line crossing the nominal offset is
    /// longer than the reader's line ceiling, the sequential reader discards it whole,
    /// so alignment likewise jumps past its end instead of starting inside it.
    /// </summary>
    private static long AlignToLineStart(Stream stream, long nominal, long length)
    {
        if (nominal <= 0) return 0;
        if (nominal >= length) return length;

        // Already at a line start?
        stream.Seek(nominal - 1, SeekOrigin.Begin);
        if (stream.ReadByte() == '\n') return nominal;

        // Is the crossing line oversized? No newline in the ceiling-sized window
        // behind the offset means it started more than a ceiling ago.
        var windowStart = Math.Max(0, nominal - (MaxLineBytesForAlignment + 1));
        if (windowStart > 0 && !ContainsNewline(stream, windowStart, nominal))
            return SkipPastNextNewline(stream, nominal, length);

        return SkipPastNextNewline(stream, nominal, length);
    }

    private static bool ContainsNewline(Stream stream, long from, long to)
    {
        var buffer = new byte[64 * 1024];
        stream.Seek(from, SeekOrigin.Begin);
        var remaining = to - from;
        while (remaining > 0)
        {
            var read = stream.Read(buffer, 0, (int)Math.Min(buffer.Length, remaining));
            if (read <= 0) return false;
            if (buffer.AsSpan(0, read).IndexOf((byte)'\n') >= 0) return true;
            remaining -= read;
        }
        return false;
    }

    private static long SkipPastNextNewline(Stream stream, long from, long length)
    {
        var buffer = new byte[64 * 1024];
        stream.Seek(from, SeekOrigin.Begin);
        var position = from;
        while (position < length)
        {
            var read = stream.Read(buffer, 0,
                (int)Math.Min(buffer.Length, length - position));
            if (read <= 0) return length;
            var newline = buffer.AsSpan(0, read).IndexOf((byte)'\n');
            if (newline >= 0) return position + newline + 1;
            position += read;
        }
        return length;
    }

    /// <summary>Read-only view over the next <c>length</c> bytes of a seeked stream: one parse range.</summary>
    private sealed class BoundedReadStream(Stream inner, long total) : Stream
    {
        private readonly long _total = total;
        private long _remaining = total;
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => _total;
        public override long Position
        {
            get => _total - _remaining;
            set => throw new NotSupportedException();
        }
        public override int Read(byte[] buffer, int offset, int count)
        {
            if (_remaining <= 0) return 0;
            var read = inner.Read(buffer, offset, (int)Math.Min(count, _remaining));
            _remaining -= read;
            return read;
        }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) =>
            throw new NotSupportedException();
    }

    /// <summary>
    /// What a sampled scan of one source learned: oldest/newest timestamps near its ends,
    /// sample points describing how timestamps are distributed over its bytes, and the
    /// sampled DEBUG share. Enough to estimate a "load less" restriction without parsing
    /// the whole input.
    /// </summary>
    private sealed record SourceSpan(
        DateTime? First, DateTime? Last,
        IReadOnlyList<LoadSamplePoint> Samples, double DebugFraction);

    private static SourceSpan[] ScanSpans(List<LoadSource> sources, CancellationToken ct)
    {
        var spans = new SourceSpan[sources.Count];
        var options = new ParallelOptions { CancellationToken = ct, MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount) };
        Parallel.For(0, sources.Count, options, () => new LogParser(),
            (index, _, parser) => { spans[index] = ScanSpan(sources[index], parser, ct); return parser; },
            _ => { });
        return spans;
    }

    /// <summary>
    /// Samples a source's time distribution: the first and last 256 KB for the span, plus
    /// 64 KB blocks at the quarter points, whose median timestamps become the sample points
    /// <see cref="LoadLessEstimator"/> interpolates. A seekable file jumps between blocks.
    /// A ZIP entry cannot seek — deflate is sequential, so reaching its tail inflates the
    /// whole entry once; that pass is unavoidable, but it now also captures the quarter
    /// blocks on the way through (memory bounded by the windows plus the tail ring), so
    /// the estimate costs no second inflation. The parse itself inflates again, as before.
    /// </summary>
    private static SourceSpan ScanSpan(LoadSource source, LogParser parser, CancellationToken ct)
    {
        const int Edge = 256 * 1024;
        const int Block = 64 * 1024;
        using var stream = source.Open();

        // (byte offset of the block, buffer, valid length) for every sampled block.
        var blocks = new List<(long Offset, byte[] Buffer, int Length)>();

        if (stream.CanSeek)
        {
            var total = stream.Length;
            if (total <= Edge)
            {
                var whole = new byte[Math.Max(1, total)];
                blocks.Add((0, whole, ReadBlock(stream, whole)));
                return Summarize(blocks, total, parser, splitWhole: true);
            }

            foreach (var fraction in new[] { 0.0, 0.25, 0.5, 0.75 })
            {
                ct.ThrowIfCancellationRequested();
                var size = fraction == 0 ? Edge : Block;
                var offset = Math.Clamp((long)(total * fraction) - (fraction == 0 ? 0 : size / 2),
                                        0, total - size);
                stream.Seek(offset, SeekOrigin.Begin);
                var buffer = new byte[size];
                blocks.Add((offset, buffer, ReadBlock(stream, buffer)));
            }

            var tail = new byte[Edge];
            stream.Seek(total - Edge, SeekOrigin.Begin);
            blocks.Add((total - Edge, tail, ReadBlock(stream, tail)));
            return Summarize(blocks, total, parser, splitWhole: false);
        }

        // Non-seekable (ZIP entry): one streaming pass, capturing windows at the quarter
        // points of the known decompressed size and a ring of the tail.
        var hint = source.SizeHint;
        var windows = new List<(long Start, byte[] Buffer, int Filled)>();
        if (hint > Edge)
        {
            foreach (var fraction in new[] { 0.0, 0.25, 0.5, 0.75 })
            {
                var size = fraction == 0 ? Edge : Block;
                var start = Math.Clamp((long)(hint * fraction) - (fraction == 0 ? 0 : size / 2),
                                       0, Math.Max(0, hint - size));
                windows.Add((start, new byte[size], 0));
            }
        }

        var ring = new byte[Edge];
        var chunk = new byte[64 * 1024];
        long totalRead = 0;
        int read;
        while ((read = stream.Read(chunk, 0, chunk.Length)) > 0)
        {
            ct.ThrowIfCancellationRequested();

            for (var w = 0; w < windows.Count; w++)
            {
                var (start, buffer, filled) = windows[w];
                var overlapStart = Math.Max(start, totalRead);
                var overlapEnd = Math.Min(start + buffer.Length, totalRead + read);
                if (overlapEnd <= overlapStart) continue;
                Buffer.BlockCopy(chunk, (int)(overlapStart - totalRead),
                                 buffer, (int)(overlapStart - start),
                                 (int)(overlapEnd - overlapStart));
                windows[w] = (start, buffer, Math.Max(filled, (int)(overlapEnd - start)));
            }

            var position = (int)(totalRead % Edge);
            var first = Math.Min(read, Edge - position);
            Buffer.BlockCopy(chunk, 0, ring, position, first);
            if (read > first) Buffer.BlockCopy(chunk, first, ring, 0, read - first);
            totalRead += read;
        }

        if (totalRead <= Edge)
        {
            // The ring holds the whole source; sample it in quarters like a small file.
            blocks.Add((0, ring, (int)totalRead));
            return Summarize(blocks, totalRead, parser, splitWhole: true);
        }

        foreach (var (start, buffer, filled) in windows)
            if (filled > 0) blocks.Add((start, buffer, filled));

        var tailLength = Edge;
        var tailStart = (int)(totalRead % Edge);
        var tailBuffer = new byte[Edge];
        Buffer.BlockCopy(ring, tailStart, tailBuffer, 0, Edge - tailStart);
        Buffer.BlockCopy(ring, 0, tailBuffer, Edge - tailStart, tailStart);
        blocks.Add((totalRead - tailLength, tailBuffer, tailLength));
        return Summarize(blocks, totalRead, parser, splitWhole: false);
    }

    /// <summary>
    /// Turns sampled blocks into a <see cref="SourceSpan"/>. A source read whole
    /// (<paramref name="splitWhole"/>) is split into quarters so even a small file yields
    /// distribution samples; otherwise each block contributes one point at its centre.
    /// </summary>
    private static SourceSpan Summarize(
        List<(long Offset, byte[] Buffer, int Length)> blocks, long total,
        LogParser parser, bool splitWhole)
    {
        DateTime? first = null, last = null;
        var samples = new List<LoadSamplePoint>();
        long sampled = 0, debug = 0;

        void Absorb(long offset, byte[] buffer, int start, int length, bool asSample)
        {
            var block = SampleBlock(buffer, start, length, parser);
            if (block.Count == 0) return;
            sampled += block.Count;
            debug += block.Debug;
            if (first is null || block.Min < first) first = block.Min;
            if (last is null || block.Max > last) last = block.Max;
            if (asSample && total > 0 && block.Median is { } median)
                samples.Add(new LoadSamplePoint(
                    Math.Clamp((offset + start + length / 2.0) / total, 0, 1), median));
        }

        foreach (var (offset, buffer, length) in blocks)
        {
            if (splitWhole && length > 0)
            {
                for (var quarter = 0; quarter < 4; quarter++)
                {
                    var start = length * quarter / 4;
                    Absorb(offset, buffer, start, length * (quarter + 1) / 4 - start, asSample: true);
                }
            }
            else
            {
                Absorb(offset, buffer, 0, length, asSample: true);
            }
        }

        // No sampled entry at all: DEBUG share unknown. Assume half, so "skip DEBUG"
        // neither promises everything nor nothing; the parse-time cap is the backstop.
        var debugFraction = sampled > 0 ? (double)debug / sampled : 0.5;
        return new SourceSpan(first, last, samples, debugFraction);
    }

    private static int ReadBlock(Stream stream, byte[] buffer)
    {
        var filled = 0;
        int read;
        while (filled < buffer.Length && (read = stream.Read(buffer, filled, buffer.Length - filled)) > 0)
            filled += read;
        return filled;
    }

    /// <summary>Timestamps and DEBUG count found in one sampled block; median is the middle entry as read.</summary>
    private static (DateTime? Min, DateTime? Max, DateTime? Median, int Count, int Debug) SampleBlock(
        byte[] buffer, int start, int length, LogParser parser)
    {
        DateTime? min = null, max = null;
        var times = new List<DateTime>();
        var debug = 0;
        using var lines = new Utf8LineReader(new MemoryStream(buffer, start, length, writable: false));
        while (lines.TryReadLine(out var line))
        {
            // The edge of a window cuts a line in half; that fragment simply does not parse.
            var entry = parser.TryParse(line, string.Empty);
            if (entry is null) continue;
            times.Add(entry.Time);
            if (LogLevels.IsDebug(entry.Level)) debug++;
            if (min is null || entry.Time < min) min = entry.Time;
            if (max is null || entry.Time > max) max = entry.Time;
        }

        return (min, max, times.Count > 0 ? times[times.Count / 2] : null, times.Count, debug);
    }

    /// <summary>
    /// A log file is append-only, so it is nearly always already in time order — checking is O(n)
    /// and saves sorting it. A multi-threaded writer can still interleave two lines, hence the
    /// fallback, which is <see cref="Enumerable.OrderBy{T,TKey}(IEnumerable{T},Func{T,TKey})"/>
    /// rather than <c>List.Sort</c> because that one is unstable: lines sharing a timestamp — and
    /// the sample logs are full of them — came out in an arbitrary order that changed per load.
    /// </summary>
    private static IReadOnlyList<LogEntry> InTimeOrder(List<LogEntry> list)
    {
        for (var i = 1; i < list.Count; i++)
        {
            if (list[i].Time < list[i - 1].Time)
                return list.OrderBy(e => e.Time).ToList();
        }

        return list;
    }

    /// <summary>
    /// Merges already-sorted runs into one list. Ties break on the run's position, so two lines
    /// with the same timestamp always come out in file order — same input, same result, every time.
    /// </summary>
    private static List<LogEntry> MergeInTimeOrder(IReadOnlyList<IReadOnlyList<LogEntry>> runs)
    {
        var total = 0;
        var nonEmpty = 0;
        var last = -1;
        for (var i = 0; i < runs.Count; i++)
        {
            var run = runs[i];
            if (run is null || run.Count == 0) continue;
            total += run.Count;
            nonEmpty++;
            last = i;
        }

        if (nonEmpty == 0) return new List<LogEntry>();
        if (nonEmpty == 1) return runs[last] as List<LogEntry> ?? runs[last].ToList();

        var result = new List<LogEntry>(total);

        // Log files are usually named by date and cover successive periods, so the runs don't
        // overlap and "merging" is just appending them in order — worth checking, because the
        // heap below is otherwise the largest serial cost of a big load.
        if (AreDisjointAndOrdered(runs))
        {
            foreach (var run in runs)
            {
                if (run is null || run.Count == 0) continue;
                result.AddRange(run);
            }

            return result;
        }

        var queue = new PriorityQueue<(int Run, int Pos), (DateTime Time, int Run)>(nonEmpty);

        for (var i = 0; i < runs.Count; i++)
        {
            var run = runs[i];
            if (run is null || run.Count == 0) continue;
            queue.Enqueue((i, 0), (run[0].Time, i));
        }

        while (queue.TryDequeue(out var cur, out _))
        {
            var run = runs[cur.Run];
            result.Add(run[cur.Pos]);

            var next = cur.Pos + 1;
            if (next < run.Count) queue.Enqueue((cur.Run, next), (run[next].Time, cur.Run));
        }

        return result;
    }

    /// <summary>
    /// True when every non-empty run starts no earlier than the previous one ended, so
    /// concatenating them in order already yields a sorted, stable sequence.
    /// </summary>
    private static bool AreDisjointAndOrdered(IReadOnlyList<IReadOnlyList<LogEntry>> runs)
    {
        DateTime? previousEnd = null;
        foreach (var run in runs)
        {
            if (run is null || run.Count == 0) continue;
            if (previousEnd is { } end && run[0].Time < end) return false;
            previousEnd = run[^1].Time;
        }

        return true;
    }

    private static LoadSource FileSource(string path)
    {
        long size = 0;
        try { size = new FileInfo(path).Length; } catch { /* size is only a capacity hint */ }
        return new LoadSource(
            Path.GetFileName(path),
            size,
            () => new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite,
                                 bufferSize: 0, FileOptions.SequentialScan));
    }

    /// <summary>
    /// One <see cref="ZipArchive"/> per entry rather than a shared one: an archive cannot serve two
    /// entry streams at once, and re-reading the central directory is cheap next to parsing.
    /// </summary>
    private static LoadSource ZipSource(string archivePath, int index, ZipArchiveEntry entry)
    {
        var fullName = entry.FullName;
        var declaredLength = entry.Length;
        return new LoadSource(entry.Name, declaredLength, () =>
        {
            var archive = ZipFile.OpenRead(archivePath);
            // By position, not by name: GetEntry(name) returns the first of any duplicates, which
            // would parse one copy in place of another. Duplicates are refused before this, and
            // the position keeps the entry that was checked the entry that is read.
            var target = index < archive.Entries.Count ? archive.Entries[index] : null;
            if (target is null || target.FullName != fullName)
            {
                archive.Dispose();
                throw new InvalidOperationException($"ZIP entry disappeared: {fullName}");
            }

            // The decompressed bytes are capped at the declared length, so an archive whose
            // entries expand past what the guardrail was shown is refused while reading.
            return new ZipEntryStream(archive,
                new CappedReadStream(target.Open(), declaredLength, $"ZIP entry '{fullName}'"));
        });
    }

    /// <summary>One thing to parse: a file on disk, an entry in a ZIP, or an uploaded stream.</summary>
    private sealed record LoadSource(string Name, long SizeHint, Func<Stream> Open);

    /// <summary>Keeps the owning archive alive for as long as the entry stream is being read.</summary>
    private sealed class ZipEntryStream(ZipArchive archive, Stream inner) : DelegatingStream(inner)
    {
        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (disposing) archive.Dispose();
        }
    }

    private abstract class DelegatingStream(Stream inner) : Stream
    {
        protected readonly Stream Inner = inner;

        public override bool CanRead => Inner.CanRead;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => Inner.Length;
        public override long Position
        {
            get => Inner.Position;
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count) => Inner.Read(buffer, offset, count);
        public override void Flush() => Inner.Flush();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing) Inner.Dispose();
            base.Dispose(disposing);
        }
    }

    // ---------------------------------------------------------------- querying

    /// <summary>
    /// Filtered entries (chronological), narrowed by the dataset's facet indexes first. The
    /// filter is snapshotted up front, so editing it (or its message rules) while the result
    /// is being enumerated cannot change what matches mid-scan.
    /// </summary>
    /// <exception cref="QueryTooSlowException">A regex timed out too often; simplify the pattern.</exception>
    public IEnumerable<LogEntry> Query(LogFilter filter)
    {
        var data = _data;
        var snapshot = filter.Snapshot();
        var stats = new QueryEvaluationStats();
        foreach (var entry in data.Candidates(snapshot))
        {
            if (snapshot.Matches(entry, stats)) yield return entry;
            stats.ThrowIfTooSlow();
        }
    }

    /// <summary>Below this many candidates the serial scan wins; partitioning would cost more than it saves.</summary>
    private const int MinCandidatesForParallelQuery = 50_000;

    /// <summary>
    /// The Explorer query: candidates narrowed by the facet indexes, then tested in parallel
    /// chunks off the UI thread, cancellable, with the result tagged by the snapshot version it
    /// ran against. Chunk results concatenate in order, so the output is chronological and
    /// identical to the serial <see cref="Query"/>.
    /// </summary>
    /// <exception cref="QueryTooSlowException">The regex timed out too often; simplify the pattern.</exception>
    public async Task<QueryResult> QueryAsync(LogFilter filter, CancellationToken ct)
    {
        var data = _data;
        // Snapshot before leaving the caller's thread: the parallel chunks evaluate the
        // compiled message rules captured here, whatever the UI edits in the meantime.
        var snapshot = filter.Snapshot();
        var stats = new QueryEvaluationStats();
        var entries = await Task.Run(() => ScanCandidates(data.CandidateList(snapshot), snapshot, stats, ct), ct);
        return new QueryResult(entries, data.Version, data.IsPartial, stats.RegexTimeouts);
    }

    private static List<LogEntry> ScanCandidates(
        IReadOnlyList<LogEntry> candidates, LogFilter filter, QueryEvaluationStats stats, CancellationToken ct)
    {
        List<LogEntry> ScanRange(int from, int to)
        {
            var hits = new List<LogEntry>();
            for (var i = from; i < to; i++)
            {
                if ((i - from) % 4096 == 4095)
                    ct.ThrowIfCancellationRequested();
                // The regex budget is checked on every entry, not every few thousand: with a
                // classic-engine pattern timing out per entry, a coarse check burned thousands
                // of 100 ms timeouts per chunk before refusing the query. The check is one
                // volatile read, so it costs nothing next to the match itself.
                stats.ThrowIfTooSlow();
                if (filter.Matches(candidates[i], stats)) hits.Add(candidates[i]);
            }
            return hits;
        }

        if (candidates.Count < MinCandidatesForParallelQuery || Environment.ProcessorCount == 1)
        {
            var serial = ScanRange(0, candidates.Count);
            stats.ThrowIfTooSlow();
            return serial;
        }

        var chunks = Math.Min(Environment.ProcessorCount, candidates.Count);
        var perChunk = new List<LogEntry>[chunks];
        var options = new ParallelOptions { CancellationToken = ct, MaxDegreeOfParallelism = chunks };
        Parallel.For(0, chunks, options, chunk =>
        {
            var from = (int)((long)candidates.Count * chunk / chunks);
            var to = (int)((long)candidates.Count * (chunk + 1) / chunks);
            perChunk[chunk] = ScanRange(from, to);
        });
        stats.ThrowIfTooSlow();

        var total = perChunk.Sum(c => c.Count);
        var result = new List<LogEntry>(total);
        foreach (var chunk in perChunk) result.AddRange(chunk);
        return result;
    }

    public IReadOnlyList<string> DistinctLevels() =>
        _data.Entries.Select(e => e.Level).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x).ToList();

    public IReadOnlyList<string> DistinctEnvironments() =>
        _data.Entries.Where(e => e.Environment is not null).Select(e => e.Environment!)
             .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x).ToList();

    public IReadOnlyList<string> DistinctCompanies() =>
        _data.Entries.Where(e => e.Company is not null).Select(e => e.Company!)
             .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x).ToList();

    public IReadOnlyList<string> DistinctLoggers() =>
        _data.Entries.Select(e => e.Logger).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x).ToList();

    /// <summary>Clusters WARN/ERROR (or any requested levels) into signature groups, ordered by count.</summary>
    public IReadOnlyList<MessageGroup> Triage(IEnumerable<string> levels, string? environment) =>
        TriageOf(_data.Entries, levels, environment);

    /// <summary>
    /// <see cref="Triage"/> over a subset of the loaded entries, such as a time window chosen on a page. The entries
    /// must come from this store; nothing is copied.
    /// </summary>
    public IReadOnlyList<MessageGroup> TriageOf(IEnumerable<LogEntry> entries, IEnumerable<string> levels, string? environment)
    {
        var wanted = new HashSet<string>(levels, StringComparer.OrdinalIgnoreCase);
        var groups = new Dictionary<string, MessageGroup>();

        foreach (var e in entries)
        {
            if (!wanted.Contains(e.Level)) continue;
            if (!string.IsNullOrWhiteSpace(environment) &&
                !string.Equals(e.Environment, environment, StringComparison.OrdinalIgnoreCase))
                continue;

            // LogEntry.Signature is computed once and cached, so re-clustering on a filter change
            // no longer re-normalises every message.
            var sig = e.Level + "|" + e.Signature;
            if (!groups.TryGetValue(sig, out var g))
            {
                g = new MessageGroup
                {
                    Level = e.Level,
                    Signature = sig,
                    SampleMessage = e.ShortMessage,
                    FirstSeen = e.Time,
                    LastSeen = e.Time,
                    Sample = e,
                };
                groups[sig] = g;
            }

            g.Count++;
            if (e.Time < g.FirstSeen) g.FirstSeen = e.Time;
            if (e.Time > g.LastSeen) g.LastSeen = e.Time;
            if (e.Environment is not null) g.Environments.Add(e.Environment);
            if (!string.IsNullOrEmpty(e.Logger)) g.Loggers.Add(e.Logger);
            // Prefer a sample that carries a stack trace.
            if (e.HasStackTrace && g.Sample?.HasStackTrace != true) g.Sample = e;
        }

        return groups.Values
            .OrderByDescending(g => LogLevels.Series(g.Level) == LogLevels.Error)
            .ThenByDescending(g => g.Count)
            .ToList();
    }

    // ---------------------------------------------------------------- stats

    /// <summary>
    /// Aggregates for a subset of the loaded entries (a time window, for example). The file count is the loaded
    /// one: a window does not change which files it came from.
    /// </summary>
    public LogStats StatsFor(IReadOnlyList<LogEntry> entries) =>
        ComputeStats(entries, Stats?.FileCount ?? 1);

    private static LogStats ComputeStats(IReadOnlyList<LogEntry> entries, int fileCount)
    {
        var byLevel = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var byEnv = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var byLogger = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var buckets = new Dictionary<DateTime, TimeBucket>();

        DateTime? first = null, last = null;

        foreach (var e in entries)
        {
            Bump(byLevel, e.Level);
            if (e.Environment is not null) Bump(byEnv, e.Environment);
            if (!string.IsNullOrEmpty(e.Logger)) Bump(byLogger, e.Logger);

            if (e.Time != DateTime.MinValue)
            {
                if (first is null || e.Time < first) first = e.Time;
                if (last is null || e.Time > last) last = e.Time;

                var key = new DateTime(e.Time.Year, e.Time.Month, e.Time.Day, e.Time.Hour, 0, 0);
                if (!buckets.TryGetValue(key, out var b))
                {
                    b = new TimeBucket { Start = key };
                    buckets[key] = b;
                }

                switch (LogLevels.Series(e.Level))
                {
                    case LogLevels.Debug: b.Debug++; break;
                    case LogLevels.Info: b.Info++; break;
                    case LogLevels.Warn: b.Warn++; break;
                    case LogLevels.Error: b.Error++; break;
                    default: b.Other++; break;
                }
            }
        }

        return new LogStats
        {
            TotalEntries = entries.Count,
            FileCount = fileCount,
            FirstTime = first,
            LastTime = last,
            ByLevel = byLevel,
            ByEnvironment = byEnv,
            ByLogger = byLogger,
            Timeline = buckets.Values.OrderBy(b => b.Start).ToList(),
        };
    }

    private static void Bump(Dictionary<string, int> map, string key)
        => map[key] = map.TryGetValue(key, out var n) ? n + 1 : 1;
}
