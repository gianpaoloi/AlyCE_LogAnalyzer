using LogAnalyzer.Models;

namespace LogAnalyzer.Services;

/// <summary>
/// Per-session UI state. Registered as a scoped service, so in Blazor Server it lives
/// for the duration of the user's SignalR circuit — filters set on one page survive
/// navigating to another page and back (reset only on a full reload / reconnect).
/// </summary>
public sealed class SessionState
{
    /// <param name="preferences">What a new session starts with (columns, paging, live and network defaults). Built-in values when null.</param>
    public SessionState(PreferencesSettings? preferences = null)
    {
        var p = preferences?.Current ?? new Preferences();
        ExplorerPageSize = p.ExplorerPageSize;
        LiveBufferSize = p.LiveBufferSize;
        _explorerColumns = _liveColumns = _networkColumns = p.DefaultColumns.ToList();
        LiveFromStart = p.LiveFromStart;
        NetworkPort = p.NetworkPort;
        NetworkAllInterfaces = p.NetworkAllInterfaces;
        LiveAutoScrollOnOpen = p.LiveAutoScroll;
        NetworkAutoScrollOnOpen = p.NetworkAutoScroll;
        LiveAutoScroll = LiveAutoScrollOnOpen;
        NetworkAutoScroll = NetworkAutoScrollOnOpen;
    }

    /// <summary>Value of <see cref="LiveAutoScroll"/> each time the Live page opens.</summary>
    public bool LiveAutoScrollOnOpen { get; set; }

    /// <summary>Value of <see cref="NetworkAutoScroll"/> each time the Network page opens.</summary>
    public bool NetworkAutoScrollOnOpen { get; set; }

    /// <summary>Rows per page of the Explorer grid.</summary>
    public int ExplorerPageSize { get; set; }

    /// <summary>How many of the newest entries the Live pages keep; read when a page opens.</summary>
    public int LiveBufferSize { get; set; }

    // ---- Shared ----
    /// <summary>Collapsed state of the load-files panel, on the pages that allow collapsing it.</summary>
    public bool LoadPanelCollapsed { get; set; }

    /// <summary>
    /// Whether the first <c>LoadPanel</c> mounted this session has already synced <see
    /// cref="LoadPanelCollapsed"/> with whatever <c>LogStore</c> reports. Needed because a load
    /// started before any page exists to observe it — the MAUI host loading a file passed on the
    /// command line, from Explorer's right-click "Open with" — can finish before the panel
    /// subscribes to <c>DatasetChanged</c>, so the event that would normally collapse it never
    /// reaches a listener. Checked once so a later manual expand/collapse survives navigating
    /// between pages instead of being overridden back to whatever the store currently says.
    /// </summary>
    public bool LoadPanelSyncedOnce { get; set; }

    /// <summary>
    /// The user ticked "don't ask again this session" on the size-guardrail dialog. Only the
    /// confirmation is skipped: a load past the block threshold is still refused.
    /// </summary>
    public bool LoadGuardrailDismissed { get; set; }

    /// <summary>
    /// Backing store for the multi-select filters below, which are never null.
    /// <para>
    /// Clicking a Radzen dropdown's clear (×) writes <c>default(TValue)</c> back through
    /// <c>@bind-Value</c> — and for <c>IEnumerable&lt;string&gt;</c> that is null, not an empty set
    /// (<c>DropDownBase&lt;T&gt;.ClearAll</c>). The pages then enumerate the value or call
    /// <c>Contains</c> on it, so removing a filter threw a <see cref="NullReferenceException"/> on
    /// the renderer. In Blazor Server an unhandled exception there ends the circuit, which takes
    /// every later click with it — the app looks frozen rather than broken, and the same click in
    /// the MAUI build kills the WebView's circuit just as dead.
    /// </para>
    /// <para>
    /// Coalescing on the way in keeps "no filter" as one representation — an empty set — for every
    /// reader, instead of asking each of the eight call sites to remember that null is possible.
    /// </para>
    /// </summary>
    private static IEnumerable<string> NoneIfNull(IEnumerable<string>? values) =>
        values ?? Array.Empty<string>();

    // ---- Explorer ----
    private IEnumerable<string> _explorerLevels = Array.Empty<string>();
    private IEnumerable<string> _explorerEnvironments = Array.Empty<string>();
    private IEnumerable<string> _explorerCompanies = Array.Empty<string>();
    private IEnumerable<string> _explorerColumns = LogColumns.DefaultKeys;

    public IEnumerable<string> ExplorerLevels
    {
        get => _explorerLevels;
        set => _explorerLevels = NoneIfNull(value);
    }

    public IEnumerable<string> ExplorerEnvironments
    {
        get => _explorerEnvironments;
        set => _explorerEnvironments = NoneIfNull(value);
    }

    public IEnumerable<string> ExplorerCompanies
    {
        get => _explorerCompanies;
        set => _explorerCompanies = NoneIfNull(value);
    }

    public string? ExplorerText { get; set; }

    /// <summary>The Message column header's own "contains" filter, applied on top of <see cref="ExplorerText"/>.</summary>
    public string? ExplorerMessage { get; set; }

    /// <summary>
    /// Extra include / exclude line filters from the Advanced panel, on top of the Message box.
    /// Never null; the panel edits these objects in place.
    /// </summary>
    public List<MessageRule> ExplorerMessageRules { get; set; } = new();

    /// <summary>Whether the Advanced message-filter panel is open on the Explorer.</summary>
    public bool ExplorerAdvancedOpen { get; set; }

    /// <summary>Folded state of the Advanced panel's rule list, and of its search / options toolbar.</summary>
    public bool ExplorerRulesCollapsed { get; set; }
    public bool ExplorerToolbarCollapsed { get; set; }

    public string? ExplorerLogger { get; set; }
    /// <summary>Logger-tree selection on the Explorer: rows under any of these prefixes. Never null.</summary>
    public List<string> ExplorerExcludedLoggers { get; set; } = new();

    public IEnumerable<string> ExplorerColumns
    {
        get => _explorerColumns;
        set => _explorerColumns = NoneIfNull(value);
    }

    /// <summary>
    /// One flag for the floating Loggers window of every section: it floats over the page, so a window
    /// closed in one section must not reappear when moving to another. Closed until the user opens it.
    /// </summary>
    public bool ExplorerShowLoggers { get; set; }
    public bool ExplorerVolumeCollapsed { get; set; }

    /// <summary>Time window picked on the volume chart. Null means "the whole span".</summary>
    public TimeRange? ExplorerRange { get; set; }

    /// <summary>A pending request to open Log analysis from another page. The analysis page takes it and clears it.</summary>
    public AnalysisHandoff? PendingAnalysis { get; set; }

    // ---- AI ----

    /// <summary>
    /// When on, the text of an AI request is shown and can be edited before it is sent. On by default:
    /// the redactor is a safety net, not a guarantee, so the user sees the exact text leaving the
    /// machine unless they deliberately switch the preview off for the session. Kept for the
    /// session, shared by every AI control.
    /// </summary>
    public bool AiReview { get; set; } = true;

    /// <summary>The GitHub repository (owner/name) the last AI issue draft was sent to. Kept for the session only.</summary>
    public string? IssueRepository { get; set; }

    // ---- Live ----
    private IEnumerable<string> _liveLevels = Array.Empty<string>();
    private IEnumerable<string> _liveEnvironments = Array.Empty<string>();
    private IEnumerable<string> _liveCompanies = Array.Empty<string>();
    private IEnumerable<string> _liveColumns = LogColumns.DefaultKeys;

    public IEnumerable<string> LiveLevels
    {
        get => _liveLevels;
        set => _liveLevels = NoneIfNull(value);
    }

    public IEnumerable<string> LiveEnvironments
    {
        get => _liveEnvironments;
        set => _liveEnvironments = NoneIfNull(value);
    }

    public IEnumerable<string> LiveCompanies
    {
        get => _liveCompanies;
        set => _liveCompanies = NoneIfNull(value);
    }

    public string? LiveText { get; set; }
    public List<string> LiveExcludedLoggers { get; set; } = new();

    /// <summary>Message and Time column header filters. Display-only, unlike <see cref="LiveText"/>.</summary>
    public string? LiveMessage { get; set; }

    /// <summary>Folded state of the AI card on Live Watch. Folded by default: the feature is off unless asked for.</summary>
    public bool LiveAiCollapsed { get; set; } = true;

    /// <summary>Advanced include / exclude message rules of Live Watch, and whether their panel is open.</summary>
    public List<MessageRule> LiveMessageRules { get; set; } = new();
    public bool LiveAdvancedOpen { get; set; }
    public TimeRange? LiveRange { get; set; }

    public IEnumerable<string> LiveColumns
    {
        get => _liveColumns;
        set => _liveColumns = NoneIfNull(value);
    }

    public bool LiveShowLoggers { get => ExplorerShowLoggers; set => ExplorerShowLoggers = value; }
    public string? LivePath { get; set; }
    public bool LiveFromStart { get; set; }
    public bool LiveSettingsCollapsed { get; set; }

    /// <summary>
    /// Whether File Live Watch keeps pulling new lines into the grid. Turning it off freezes what is on
    /// screen so a row can be read or clicked while the tail keeps buffering behind it.
    /// </summary>
    public bool LiveAutoScroll { get; set; } = true;

    // ---- Network Live Watch ----
    // Its own set rather than a share of the Live ones: the two pages buffer different sources and
    // are meant to be usable side by side, so a level filter set on one must not narrow the other.
    private IEnumerable<string> _networkLevels = Array.Empty<string>();
    private IEnumerable<string> _networkEnvironments = Array.Empty<string>();
    private IEnumerable<string> _networkCompanies = Array.Empty<string>();
    private IEnumerable<string> _networkColumns = LogColumns.DefaultKeys;

    public IEnumerable<string> NetworkLevels
    {
        get => _networkLevels;
        set => _networkLevels = NoneIfNull(value);
    }

    /// <summary>The Environment column, which for a log4j event holds the sending machine.</summary>
    public IEnumerable<string> NetworkEnvironments
    {
        get => _networkEnvironments;
        set => _networkEnvironments = NoneIfNull(value);
    }

    public IEnumerable<string> NetworkCompanies
    {
        get => _networkCompanies;
        set => _networkCompanies = NoneIfNull(value);
    }

    public string? NetworkText { get; set; }
    public List<string> NetworkExcludedLoggers { get; set; } = new();
    public string? NetworkMessage { get; set; }
    public List<MessageRule> NetworkMessageRules { get; set; } = new();
    public bool NetworkAdvancedOpen { get; set; }
    public TimeRange? NetworkRange { get; set; }

    public IEnumerable<string> NetworkColumns
    {
        get => _networkColumns;
        set => _networkColumns = NoneIfNull(value);
    }

    public bool NetworkShowLoggers { get => ExplorerShowLoggers; set => ExplorerShowLoggers = value; }

    /// <summary>UDP port to listen on. Matches the sample NLog target in the docs.</summary>
    public int NetworkPort { get; set; } = NetworkLogListener.DefaultPort;

    /// <summary>
    /// False binds the loopback address only — enough for a sender configured with
    /// <c>udp://127.0.0.1:9999</c>, and it leaves no port open to the network.
    /// </summary>
    public bool NetworkAllInterfaces { get; set; }

    public bool NetworkSettingsCollapsed { get; set; }

    /// <summary>See <see cref="LiveAutoScroll"/>; same idea, for the received events.</summary>
    public bool NetworkAutoScroll { get; set; } = true;
}
