using System.Text.Json;
using LogAnalyzer.Services.Storage;

namespace LogAnalyzer.Services;

/// <summary>
/// The anonymizer configuration, kept in the app database and shared by the configuration page and the loader.
/// The built <see cref="LogAnonymizer"/> is cached until the configuration changes, so every load (and every worker
/// of one load) uses the same instance and therefore the same stand-ins.
/// </summary>
public sealed class AnonymizerSettings
{
    private const string ConfigKey = "anonymizer.config";
    private const string FlagsKey = "anonymizer.flags";

    private readonly AppDatabase? _db;
    private readonly object _lock = new();
    private AnonymizerConfig? _config;
    private LogAnonymizer? _anonymizer;

    /// <param name="db">Where the configuration is kept. Null keeps it in memory only.</param>
    public AnonymizerSettings(AppDatabase? db = null)
    {
        _db = db;
        if (db is not null)
            db.Replaced += () =>
            {
                lock (_lock) { _config = null; _anonymizer = null; }
                Changed?.Invoke();
            };
    }

    /// <summary>Raised after <see cref="Save"/>.</summary>
    public event Action? Changed;

    /// <summary>A copy of the current configuration, safe to edit.</summary>
    public AnonymizerConfig GetConfig()
    {
        lock (_lock) return EnsureLoaded().Clone();
    }

    /// <summary>The anonymizer for the current configuration.</summary>
    public LogAnonymizer GetAnonymizer()
    {
        lock (_lock) return _anonymizer ??= LogAnonymizer.Create(EnsureLoaded());
    }

    /// <summary>Validates, stores and applies the configuration.</summary>
    /// <exception cref="ArgumentException">A regex is not valid. Nothing is stored.</exception>
    public void Save(AnonymizerConfig config)
    {
        var copy = config.Clone();
        var anonymizer = LogAnonymizer.Create(copy);

        lock (_lock)
        {
            if (_db is not null)
            {
                _db.SetMeta(ConfigKey, copy.ToJson());
                _db.SetMeta(FlagsKey, JsonSerializer.Serialize(new Flags(copy.ReplaceAllLiterals, copy.ReplaceAllUsers, copy.ReplaceAllIps)));
            }

            _config = copy;
            _anonymizer = anonymizer;
        }

        Changed?.Invoke();
    }

    private AnonymizerConfig EnsureLoaded() => _config ??= Load();

    private AnonymizerConfig Load()
    {
        var config = AnonymizerConfig.Empty();
        if (_db is null) return config;

        try
        {
            // Nothing saved yet: start from the empty rules with the known literal categories.
            config = _db.GetMeta(ConfigKey) is { Length: > 0 } json ? AnonymizerConfig.Parse(json) : AnonymizerConfig.Empty();
            if (_db.GetMeta(FlagsKey) is { Length: > 0 } flagsJson
                && JsonSerializer.Deserialize<Flags>(flagsJson) is { } flags)
            {
                config.ReplaceAllLiterals = flags.LiteralCategories is null
                    ? new Dictionary<string, bool>(StringComparer.Ordinal)
                    : new Dictionary<string, bool>(flags.LiteralCategories, StringComparer.Ordinal);
                config.ReplaceAllUsers = flags.Users;
                config.ReplaceAllIps = flags.Ips;
            }

            // A stored configuration that no longer builds (hand-edited database) must not break every load.
            LogAnonymizer.Create(config);
            return config;
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException or InvalidOperationException or Microsoft.Data.Sqlite.SqliteException)
        {
            return AnonymizerConfig.Empty();
        }
    }

    // The first build stored a single "Literals" bool; that property is ignored now and categories default to on.
    private sealed record Flags(Dictionary<string, bool>? LiteralCategories, bool Users, bool Ips);
}
