using System.Text.Json;
using LogAnalyzer.Models;
using LogAnalyzer.Services.Storage;

namespace LogAnalyzer.Services;

/// <summary>What a new session starts with. Edited on the configuration pages and kept in the app database.</summary>
public sealed record Preferences
{
    /// <summary>Rows per page of the Explorer grid.</summary>
    public int ExplorerPageSize { get; init; } = 50;

    /// <summary>Optional columns (keys of <see cref="LogColumns.Optional"/>) shown in the Explorer, Live and Network grids.</summary>
    public List<string> DefaultColumns { get; init; } = new();

    /// <summary>File Live Watch: start from the beginning of the file instead of the end.</summary>
    public bool LiveFromStart { get; init; }

    /// <summary>How many of the newest entries File and Network Live Watch keep.</summary>
    public int LiveBufferSize { get; init; } = LiveEntryBuffer.MaxKept;

    /// <summary>Each time the File Live Watch page opens, follow the newest entries (auto-scroll on).</summary>
    public bool LiveAutoScroll { get; init; } = true;

    /// <summary>Each time the Network page opens, follow the newest entries (auto-scroll on).</summary>
    public bool NetworkAutoScroll { get; init; } = true;

    public int NetworkPort { get; init; } = NetworkLogListener.DefaultPort;

    /// <summary>False listens on the loopback address only.</summary>
    public bool NetworkAllInterfaces { get; init; }
}

/// <summary>
/// The <see cref="Preferences"/> of the app, in the app database. They are the starting values of each new session
/// (<see cref="SessionState"/>), so a change applies to pages opened afterwards, and to the Live pages at their next start.
/// </summary>
public sealed class PreferencesSettings
{
    public static readonly int[] PageSizes = [25, 50, 100, 200];

    private const string Key = "preferences";

    private readonly AppDatabase? _db;
    private readonly object _lock = new();
    private Preferences? _current;

    public PreferencesSettings(AppDatabase? db = null)
    {
        _db = db;
        if (db is not null)
            db.Replaced += () =>
            {
                lock (_lock) _current = null;
                Changed?.Invoke();
            };
    }

    public event Action? Changed;

    public Preferences Current
    {
        get { lock (_lock) return _current ??= Load(); }
    }

    /// <summary>Stores the preferences after bringing every value into its valid range.</summary>
    public Preferences Save(Preferences value)
    {
        var known = LogColumns.Optional.Select(c => c.Key).ToHashSet(StringComparer.Ordinal);
        var clean = value with
        {
            ExplorerPageSize = PageSizes.Contains(value.ExplorerPageSize) ? value.ExplorerPageSize : 50,
            DefaultColumns = value.DefaultColumns.Where(known.Contains).Distinct().ToList(),
            LiveBufferSize = Math.Clamp(value.LiveBufferSize, LiveEntryBuffer.MinKeptLimit, LiveEntryBuffer.MaxKeptLimit),
            NetworkPort = Math.Clamp(value.NetworkPort, 1, 65535),
        };

        lock (_lock)
        {
            _db?.SetMeta(Key, JsonSerializer.Serialize(clean));
            _current = clean;
        }

        Changed?.Invoke();
        return clean;
    }

    public Preferences Reset() => Save(new Preferences());

    private Preferences Load()
    {
        try
        {
            if (_db?.GetMeta(Key) is { Length: > 0 } json && JsonSerializer.Deserialize<Preferences>(json) is { } stored)
                return stored;
        }
        catch (Exception ex) when (ex is JsonException or Microsoft.Data.Sqlite.SqliteException)
        {
            // An unreadable stored value must not stop the pages from opening: use the defaults.
        }

        return new Preferences();
    }
}
