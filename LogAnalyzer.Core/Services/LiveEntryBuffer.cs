using LogAnalyzer.Models;
using LogAnalyzer.Models.Query;

namespace LogAnalyzer.Services;

/// <summary>The display filters a live page applies to its buffer. See <see cref="LiveEntryBuffer.Rebuild"/>.</summary>
public readonly record struct LiveDisplayFilter(
    IEnumerable<string> Levels,
    IEnumerable<string> Environments,
    IEnumerable<string> Companies,
    IReadOnlyCollection<string>? ExcludedLoggers,
    string? Text,
    string? Message = null,
    TimeRange? Range = null,
    IEnumerable<MessageRule>? MessageRules = null);

/// <summary>
/// The buffer behind a live page: it takes batches of entries from a background producer — the file
/// tail (<see cref="LogWatcher"/>) or the network listener (<see cref="NetworkLogListener"/>) — keeps
/// the newest <see cref="MaxKept"/> that match the text filter, and hands the renderer a filtered
/// snapshot of them.
/// <para>
/// Extracted from the page so both live pages share one implementation of the four limits that keep
/// a long watch flat, and so those limits can be tested without a renderer.
/// </para>
/// <para>
/// Thread model: <see cref="Ingest"/> runs on the producer's thread and everything else on the
/// renderer. <see cref="_gate"/> guards nothing but the ring, and is only ever held for a bounded
/// run of array writes — no LINQ, no allocation and no per-batch loop under it. That is the whole
/// point: touching a header filter runs <see cref="Rebuild"/> on the renderer, and the renderer is
/// the single thread that serializes every click, every redraw and the nav menu for the circuit.
/// When it could block behind an ingest batch (which the watcher hands over in chunks of up to
/// 4 MB, sixteen per poll) the entire app froze until that batch finished.
/// </para>
/// </summary>
public sealed class LiveEntryBuffer
{
    /// <summary>Newest entries kept. Older ones are evicted as new ones arrive.</summary>
    public const int MaxKept = 1000;

    /// <summary>
    /// Levels the filter offers before anything has been received. Anything else the log turns out
    /// to contain — FATAL, TRACE, a custom level — is added as it is seen: the list used to be this
    /// array and nothing else, so a FATAL line was displayed but could not be filtered for.
    /// </summary>
    private static readonly string[] KnownLevels = { "ERROR", "WARN", "INFO", "DEBUG" };

    // Caps on the values collected for the header combos and the logger tree. Without them a long
    // watch on a busy multi-tenant log keeps growing the Environment / Company dropdowns and the
    // tree, and the cost of every single refresh grows with it until the page stops keeping up.
    private const int MaxLoggers = 2000;
    private const int MaxDistinctValues = 500;

    // The buffer, as a fixed ring of the newest MaxKept matching entries.
    private readonly object _gate = new();
    private readonly LogEntry[] _ring;
    private readonly int _maxKept;
    private int _ringEnd;      // next slot to write
    private int _ringCount;

    // Everything seen this session (regardless of filter), to populate the tree and the filters.
    // Written only by Ingest, i.e. only by the producer's single thread, and never read by the
    // renderer — it reads the published copies below instead. So no lock on either side.
    private readonly Dictionary<string, int> _loggerCounts = new(StringComparer.Ordinal);
    private readonly SortedSet<string> _envSeen = new(StringComparer.OrdinalIgnoreCase);
    private readonly SortedSet<string> _companySeen = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _levelsSeen = new(KnownLevels, StringComparer.OrdinalIgnoreCase);

    // Reused by the ingest pre-trim; producer thread only.
    private readonly List<LogEntry> _keep;

    /// <param name="maxKept">How many of the newest entries to keep; <see cref="MaxKept"/> when omitted. Clamped to 100–100 000.</param>
    public LiveEntryBuffer(int maxKept = MaxKept)
    {
        _maxKept = Math.Clamp(maxKept, MinKeptLimit, MaxKeptLimit);
        _ring = new LogEntry[_maxKept];
        _keep = new List<LogEntry>(_maxKept);
    }

    /// <summary>Bounds of the configurable size: below the lower one a live view is useless, above the upper one the grid cannot keep up.</summary>
    public const int MinKeptLimit = 100;
    public const int MaxKeptLimit = 100_000;

    /// <summary>
    /// Classic-engine regex timeouts tolerated in the live text query and message rules combined
    /// before the regex filter is suspended (see <see cref="RegexFilterSuspended"/>). Smaller than
    /// the Explorer scan's budget: a live producer/renderer meets the pattern on every batch, so
    /// the same enforcement with a tighter cap keeps one pathological pattern from stalling the
    /// tail or the grid again and again. Editing the query or a rule starts a fresh budget.
    /// </summary>
    public const long MaxLiveRegexTimeouts = 20;

    // Stable snapshots for the header combos and the logger tree, published as whole immutable
    // objects. Only rebuilt when a new value appears, so a dropdown's selection isn't disturbed on
    // every refresh.
    private volatile List<string> _envList = new();
    private volatile List<string> _companyList = new();
    private volatile List<string> _levelList = OrderBySeverity(KnownLevels);
    private volatile IReadOnlyDictionary<string, int> _loggerSnapshot =
        new Dictionary<string, int>(StringComparer.Ordinal);

    // The text filter as the producer thread sees it. Read there, written on the renderer.
    // Parsed once when set — the same query grammar as the Explorer search box, so plain text
    // stays a phrase and AND/OR/NOT, field:value and /regex/ work on the tail too.
    private volatile string? _text;
    private volatile QueryNode? _query;
    private volatile string? _queryError;

    // The regex timeout budget shared by the text query (producer ingest and renderer rebuild)
    // and the message rules (renderer rebuild). Replaced, with the suspension cleared, whenever
    // the query or the rules change: a new pattern gets a fresh budget, the old one stays
    // suspended instead of timing out on every incoming entry forever.
    private volatile QueryEvaluationStats _regexStats = new(MaxLiveRegexTimeouts);
    private int _regexSuspended;
    private string? _rulesFingerprint;   // renderer only, like Rebuild itself

    private int _dirty;         // a redraw is due
    private int _bufferDirty;   // the snapshot no longer matches the ring

    // While frozen the grid renders this copy of the ring instead of the ring itself, so the row
    // being read doesn't move. Column filters still apply to it; the producer keeps buffering
    // behind. Renderer only — _paused is what the producer thread looks at.
    private LogEntry[]? _frozen;
    private volatile bool _paused;
    private int _pending;       // matching entries buffered since the view was frozen

    /// <summary>Distinct levels seen, most severe first. Safe to hand straight to a dropdown.</summary>
    public List<string> Levels => _levelList;

    /// <summary>Distinct environments seen, alphabetical.</summary>
    public List<string> Environments => _envList;

    /// <summary>Distinct companies seen, alphabetical.</summary>
    public List<string> Companies => _companyList;

    /// <summary>Logger names seen with their counts, for the logger tree.</summary>
    public IReadOnlyDictionary<string, int> Loggers => _loggerSnapshot;

    /// <summary>
    /// What the grid renders: the buffer (or the frozen copy) with the display filters applied.
    /// Replaced wholesale by <see cref="Rebuild"/>; never mutated in place, so the reference the
    /// grid holds stays valid.
    /// </summary>
    public List<LogEntry> Snapshot { get; private set; } = new();

    /// <summary>
    /// The free-text filter. The only filter applied at ingest as well as at display time, so the
    /// buffer itself holds nothing that does not match it. Parsed with the Explorer query
    /// grammar; an invalid query keeps the previous one in force and reports itself in
    /// <see cref="QueryError"/> instead of silently filtering on something else.
    /// </summary>
    public string? TextFilter
    {
        get => _text;
        set
        {
            var changed = !string.Equals(_text, value, StringComparison.Ordinal);
            _text = value;
            var parsed = LogQueryParser.Parse(value);
            if (parsed.IsValid)
            {
                _query = parsed.Root;
                _queryError = null;
                // A new query is a new pattern: it gets a fresh regex timeout budget and any
                // suspension of the previous pattern is lifted. An invalid edit keeps the
                // previous query in force, budget and suspension included.
                if (changed) ResetRegexBudget();
            }
            else
            {
                _queryError = $"{parsed.Error} (character {parsed.ErrorPosition + 1})";
            }
        }
    }

    /// <summary>Why the current <see cref="TextFilter"/> did not parse, or null when it did.</summary>
    public string? QueryError => _queryError;

    /// <summary>
    /// True when the text query / message rules timed out so often that regex filtering was
    /// suspended: entries then pass unfiltered (nothing is dropped) until the user edits the
    /// query or a rule. Declared here and shown on the live pages, never silent.
    /// </summary>
    public bool RegexFilterSuspended => Volatile.Read(ref _regexSuspended) == 1;

    /// <summary>Classic-engine regex timeouts counted against the current budget.</summary>
    public long RegexTimeouts => _regexStats.RegexTimeouts;

    private void ResetRegexBudget()
    {
        _regexStats = new QueryEvaluationStats(MaxLiveRegexTimeouts);
        Interlocked.Exchange(ref _regexSuspended, 0);
    }

    private void SuspendRegexFilter(QueryEvaluationStats stats)
    {
        // Only the current budget can suspend: a producer still evaluating with the previous
        // pattern must not re-suspend the fresh budget the renderer just installed.
        if (!ReferenceEquals(stats, _regexStats)) return;
        if (Interlocked.Exchange(ref _regexSuspended, 1) == 0)
            MarkDirty();   // the pages show the suspension; make sure they redraw
    }

    /// <summary>True when <paramref name="entry"/> passes the text query (or there is none, or it is suspended).</summary>
    private bool MatchesText(LogEntry entry)
    {
        var query = _query;
        if (query is null || RegexFilterSuspended) return true;
        var stats = _regexStats;
        var hit = QueryEvaluator.Matches(query, entry, stats);
        if (stats.IsTooSlow) SuspendRegexFilter(stats);
        return hit;
    }

    /// <summary>Entries currently in the ring. Approximate by nature — the producer keeps appending.</summary>
    public int BufferedCount => Volatile.Read(ref _ringCount);

    /// <summary>Matching entries buffered since the view was frozen.</summary>
    public int PendingCount => Volatile.Read(ref _pending);

    /// <summary>True while the grid is showing a frozen copy rather than following the producer.</summary>
    public bool IsFrozen => _frozen is not null;

    /// <summary>
    /// Ingest. Runs on the producer's thread, and the batch it is handed is unbounded — a catch-up
    /// poll on a big file can carry hundreds of thousands of entries. Everything expensive here
    /// happens outside <see cref="_gate"/>; only the ring push takes it.
    /// </summary>
    public void Ingest(IReadOnlyList<LogEntry> entries)
    {
        var envChanged = false;
        var companyChanged = false;
        var levelChanged = false;
        var loggerAdded = false;

        foreach (var e in entries)
        {
            // Known values keep counting; new ones stop being collected once a cap is reached.
            if (!string.IsNullOrEmpty(e.Logger))
            {
                if (_loggerCounts.TryGetValue(e.Logger, out var n)) _loggerCounts[e.Logger] = n + 1;
                else if (_loggerCounts.Count < MaxLoggers)
                {
                    _loggerCounts[e.Logger] = 1;
                    loggerAdded = true;
                }
            }
            if (!string.IsNullOrEmpty(e.Environment) && _envSeen.Count < MaxDistinctValues)
                envChanged |= _envSeen.Add(e.Environment);
            if (!string.IsNullOrEmpty(e.Company) && _companySeen.Count < MaxDistinctValues)
                companyChanged |= _companySeen.Add(e.Company);
            if (!string.IsNullOrEmpty(e.Level) && _levelsSeen.Count < MaxDistinctValues)
                levelChanged |= _levelsSeen.Add(e.Level);
        }

        if (envChanged) _envList = _envSeen.ToList();
        if (companyChanged) _companyList = _companySeen.ToList();
        if (levelChanged) _levelList = OrderBySeverity(_levelsSeen);
        // Only republished when a logger is new to us: the tree is rebuilt off the key count, so
        // copying up to MaxLoggers entries for a batch that merely bumped some counters is work
        // nothing would ever look at.
        if (loggerAdded) _loggerSnapshot = new Dictionary<string, int>(_loggerCounts, StringComparer.Ordinal);

        // Only the free-text filter gates the buffer; Level/Environment/logger are applied at
        // display time (Rebuild) so changing a column filter re-filters buffered rows. Collected
        // newest-first and cut off at MaxKept, because only the newest MaxKept can survive the ring
        // anyway: pushing the rest just to have each one evict its predecessor is work thrown away
        // by definition, and it used to be done holding the lock the renderer needs.
        var filtering = _query is not null;
        var matched = 0;
        _keep.Clear();
        for (var i = entries.Count - 1; i >= 0; i--)
        {
            var e = entries[i];
            if (filtering && !MatchesText(e)) continue;
            matched++;
            if (_keep.Count < _maxKept) _keep.Add(e);
        }

        if (matched > 0)
        {
            lock (_gate)
            {
                for (var i = _keep.Count - 1; i >= 0; i--) Push(_keep[i]);
            }
            _keep.Clear();  // so the scratch list doesn't keep a page of entries alive

            // Counted, not shown: the frozen view stays as it is until it is released.
            if (_paused) Interlocked.Add(ref _pending, matched);
            Interlocked.Exchange(ref _bufferDirty, 1);
        }

        // A batch where the text filter matched nothing still moves the header combos and the
        // logger tree, so it is worth a redraw even though the grid's rows are unchanged.
        if (matched > 0 || envChanged || companyChanged || levelChanged || loggerAdded)
            MarkDirty();
    }

    /// <summary>Notes that something the page shows has changed (a status, an error, a counter).</summary>
    public void MarkDirty() => Interlocked.Exchange(ref _dirty, 1);

    /// <summary>True once per change: whether a redraw is due. Clears the flag.</summary>
    public bool TakeDirty() => Interlocked.Exchange(ref _dirty, 0) == 1;

    /// <summary>
    /// True once per change: whether the ring moved, i.e. whether the redraw also needs a
    /// <see cref="Rebuild"/>. Clears the flag.
    /// </summary>
    public bool TakeBufferDirty() => Interlocked.Exchange(ref _bufferDirty, 0) == 1;

    /// <summary>
    /// Rebuilds <see cref="Snapshot"/>: the buffer (or the frozen copy) narrowed by the text box,
    /// the level, environment and company combos, the message and time headers and the logger tree. Always called on the renderer,
    /// and never while holding <see cref="_gate"/> — the copy is taken first, the filtering runs on
    /// it.
    /// </summary>
    public void Rebuild(LiveDisplayFilter filter)
    {
        // The page normally sets TextFilter first, but Rebuild honours the text it is handed:
        // a different value re-parses (and an invalid one keeps the previous query, as in the setter).
        if (!string.Equals(filter.Text, _text, StringComparison.Ordinal)) TextFilter = filter.Text;

        var levels = AsCollection(filter.Levels);
        var envs = AsCollection(filter.Environments);
        var companies = AsCollection(filter.Companies);

        IEnumerable<LogEntry> q = _frozen ?? SnapshotBuffer();
        if (levels.Count > 0) q = q.Where(e => levels.Contains(e.Level));
        if (envs.Count > 0) q = q.Where(e => e.Environment != null && envs.Contains(e.Environment));
        if (companies.Count > 0) q = q.Where(e => e.Company != null && companies.Contains(e.Company));
        // Hidden subtrees: a logger is dropped when it equals or sits under any excluded prefix.
        var excluded = filter.ExcludedLoggers;
        if (excluded is { Count: > 0 })
            q = q.Where(e => !excluded.Any(p => LogFilter.IsExcluded(e.Logger, p)));
        // Also applied here, not just at ingest, so narrowing the box drops the entries already
        // buffered under the previous one instead of leaving them on screen. The parsed query
        // comes from TextFilter, which the page sets before rebuilding.
        if (_query is not null)
            q = q.Where(MatchesText);
        // The Message and Time column headers. Display-only: unlike the text box they do not gate
        // the tail, so widening them brings back what is still buffered.
        var message = filter.Message;
        if (!string.IsNullOrWhiteSpace(message))
            q = q.Where(e => e.Message.IndexOf(message, StringComparison.OrdinalIgnoreCase) >= 0);
        // Advanced rules, as in the Explorer: every include must match, no exclude may. Compiled
        // snapshots, so editing a rule on the renderer cannot change a filter already running.
        if (filter.MessageRules is { } ruleSource)
        {
            var rules = ruleSource.Select(r => r.Compile()).Where(r => r.IsActive).ToArray();
            // Editing a rule is a new pattern: fresh timeout budget, suspension lifted — the
            // same reset a text-query edit gets. An unchanged rule set keeps its budget, so a
            // suspended rule is not retried (and re-timed-out) on every rebuild.
            var fingerprint = string.Join("\n",
                rules.Select(r => $"{r.Mode}|{r.UseRegex}|{r.CaseSensitive}|{r.Text}"));
            if (!string.Equals(fingerprint, _rulesFingerprint, StringComparison.Ordinal))
            {
                var firstRules = _rulesFingerprint is null;
                _rulesFingerprint = fingerprint;
                if (!firstRules) ResetRegexBudget();
            }
            if (rules.Length > 0)
            {
                q = q.Where(e =>
                {
                    if (RegexFilterSuspended) return true;
                    var stats = _regexStats;
                    var hit = rules.All(r =>
                        r.Matches(e.Message, stats) == (r.Mode == MessageFilterMode.Include));
                    if (stats.IsTooSlow) SuspendRegexFilter(stats);
                    return hit;
                });
            }
        }
        if (filter.Range is { } range)
            q = q.Where(e => range.Contains(e.Time));
        Snapshot = q.ToList();
    }

    /// <summary>
    /// Freezes the buffer as it is now, or releases it so the grid catches up with the producer.
    /// The caller rebuilds afterwards.
    /// </summary>
    public void Freeze(bool frozen)
    {
        _paused = frozen;
        _frozen = frozen ? SnapshotBuffer() : null;
        Interlocked.Exchange(ref _pending, 0);
    }

    /// <summary>Empties the buffer. The caller rebuilds afterwards.</summary>
    public void Clear()
    {
        lock (_gate)
        {
            Array.Clear(_ring);
            _ringEnd = 0;
            _ringCount = 0;
        }
        // Still frozen if it was frozen — the user asked for a still view, now an empty one.
        if (_frozen is not null) _frozen = [];
        Interlocked.Exchange(ref _pending, 0);
    }

    /// <summary>Appends one entry to the ring, evicting the oldest. Caller holds <see cref="_gate"/>.</summary>
    private void Push(LogEntry e)
    {
        _ring[_ringEnd] = e;
        _ringEnd = _ringEnd + 1 == _ring.Length ? 0 : _ringEnd + 1;
        if (_ringCount < _ring.Length) _ringCount++;
    }

    /// <summary>Copies the ring out newest-first. The lock covers the copy and nothing else.</summary>
    private LogEntry[] SnapshotBuffer()
    {
        lock (_gate)
        {
            if (_ringCount == 0) return [];
            var result = new LogEntry[_ringCount];
            var i = _ringEnd;
            for (var n = 0; n < _ringCount; n++)
            {
                i = i == 0 ? _ring.Length - 1 : i - 1;
                result[n] = _ring[i];
            }
            return result;
        }
    }

    private static ICollection<string> AsCollection(IEnumerable<string>? values) => values switch
    {
        null => Array.Empty<string>(),
        ICollection<string> collection => collection,
        _ => values.ToList(),
    };

    /// <summary>ERROR first, then WARN / INFO / DEBUG, then anything unrecognised.</summary>
    private static List<string> OrderBySeverity(IEnumerable<string> levels) =>
        levels.OrderBy(Rank).ThenBy(l => l, StringComparer.OrdinalIgnoreCase).ToList();

    private static int Rank(string level) => LogLevels.Series(level) switch
    {
        LogLevels.Error => 0,
        LogLevels.Warn => 1,
        LogLevels.Info => 2,
        LogLevels.Debug => 3,
        _ => 4,
    };
}
