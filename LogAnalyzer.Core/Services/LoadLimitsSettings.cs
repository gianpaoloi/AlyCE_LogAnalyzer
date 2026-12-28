using System.Text.Json;
using LogAnalyzer.Services.Storage;

namespace LogAnalyzer.Services;

/// <summary>
/// The load size limits the user edited on the configuration page, kept in the app database on top of the
/// <c>appsettings.json</c> values (which stay the defaults and what "reset" returns to). Read by <see cref="LogStore"/>
/// at the start of each load, so a change applies to the next load without a restart.
/// </summary>
public sealed class LoadLimitsSettings
{
    private const string Key = "load.limits";

    private readonly AppDatabase? _db;
    private readonly object _lock = new();
    private LoadGuardrailOptions? _current;

    /// <param name="defaults">The limits from configuration; the built-in ones when null.</param>
    /// <param name="db">Where the edited limits are kept. Null keeps them in memory only.</param>
    public LoadLimitsSettings(LoadGuardrailOptions? defaults = null, AppDatabase? db = null)
    {
        Defaults = defaults ?? new LoadGuardrailOptions();
        _db = db;
        if (db is not null)
            db.Replaced += () =>
            {
                lock (_lock) _current = null;
                Changed?.Invoke();
            };
    }

    /// <summary>The limits that apply when nothing was edited.</summary>
    public LoadGuardrailOptions Defaults { get; }

    /// <summary>Raised after <see cref="Save"/> or <see cref="Reset"/>.</summary>
    public event Action? Changed;

    public LoadGuardrailOptions Current
    {
        get { lock (_lock) return _current ??= Load(); }
    }

    /// <summary>Stores the limits, keeping them ordered (warn ≤ confirm ≤ block, all within 0–1).</summary>
    public LoadGuardrailOptions Save(LoadGuardrailOptions options)
    {
        var warn = Math.Clamp(options.WarnFraction, 0, 1);
        var confirm = Math.Clamp(options.ConfirmFraction, warn, 1);
        var block = Math.Clamp(options.BlockFraction, confirm, 1);
        var clean = options with
        {
            WarnFraction = warn,
            ConfirmFraction = confirm,
            BlockFraction = block,
            WarnEntries = Math.Max(0, options.WarnEntries),
        };

        lock (_lock)
        {
            _db?.SetMeta(Key, JsonSerializer.Serialize(clean));
            _current = clean;
        }

        Changed?.Invoke();
        return clean;
    }

    /// <summary>Goes back to the configured defaults.</summary>
    public LoadGuardrailOptions Reset() => Save(Defaults);

    private LoadGuardrailOptions Load()
    {
        try
        {
            if (_db?.GetMeta(Key) is { Length: > 0 } json
                && JsonSerializer.Deserialize<LoadGuardrailOptions>(json) is { } stored)
                return stored;
        }
        catch (Exception ex) when (ex is JsonException or Microsoft.Data.Sqlite.SqliteException)
        {
            // An unreadable stored value must not break every load: fall back to the defaults.
        }

        return Defaults;
    }
}
