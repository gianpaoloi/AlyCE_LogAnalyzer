using System.Text.Json;
using LogAnalyzer.Services;
using Microsoft.Data.Sqlite;

namespace LogAnalyzer.Services.Storage;

/// <summary>The remembered Grafana sign-in as the database keeps it. <see cref="ProtectedToken"/> is already encrypted.</summary>
public sealed record GrafanaSignInRow(string BaseUrl, string DatasourceUid, bool UseToken, string? ProtectedToken);

/// <summary>
/// Grafana import presets, the remembered sign-in (its token encrypted, its session cookie kept in the browser), the
/// last link pasted and the open sections of the import dialog, in the app database.
/// </summary>
public sealed class GrafanaRepository
{
    /// <summary>The <c>app_meta</c> flag that says the browser storage of earlier versions was already moved here.</summary>
    public const string LegacyImportedFlag = "grafana.legacyImported";

    private const string LastLinkKey = "grafana.lastLink";
    private const string SectionsKey = "grafana.sections";

    private readonly AppDatabase _db;

    public GrafanaRepository(AppDatabase db)
    {
        _db = db;
    }

    /// <summary>The stored presets, in no particular order. The store sorts them.</summary>
    public List<GrafanaPreset> LoadPresets()
    {
        using var connection = _db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT name, team, service_name, environment, window_minutes FROM grafana_preset";
        using var reader = command.ExecuteReader();
        var result = new List<GrafanaPreset>();
        while (reader.Read())
        {
            result.Add(new GrafanaPreset(reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetString(3), reader.GetInt32(4)));
        }

        return result;
    }

    /// <summary>Adds the preset, or replaces the one with the same name (compared without regard to case).</summary>
    public void UpsertPreset(GrafanaPreset preset)
    {
        using var connection = _db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT OR REPLACE INTO grafana_preset (name, team, service_name, environment, window_minutes)
            VALUES ($name, $team, $service, $environment, $window)
            """;
        AddPreset(command, preset);
        command.ExecuteNonQuery();
    }

    public void DeletePreset(string name)
    {
        using var connection = _db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM grafana_preset WHERE name = $name";
        command.Parameters.AddWithValue("$name", name);
        command.ExecuteNonQuery();
    }

    /// <summary>The remembered sign-in, or null when none was saved.</summary>
    public GrafanaSignInRow? LoadSignIn()
    {
        using var connection = _db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT base_url, datasource_uid, use_token, protected_token FROM grafana_sign_in WHERE id = 1";
        using var reader = command.ExecuteReader();
        if (!reader.Read()) return null;

        return new GrafanaSignInRow(
            reader.GetString(0),
            reader.GetString(1),
            reader.GetInt64(2) != 0,
            reader.IsDBNull(3) ? null : reader.GetString(3));
    }

    /// <summary>Replaces the remembered sign-in. There is only ever one.</summary>
    public void SaveSignIn(GrafanaSignInRow row)
    {
        using var connection = _db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT OR REPLACE INTO grafana_sign_in (id, base_url, datasource_uid, use_token, protected_token)
            VALUES (1, $baseUrl, $datasource, $useToken, $token)
            """;
        command.Parameters.AddWithValue("$baseUrl", row.BaseUrl);
        command.Parameters.AddWithValue("$datasource", row.DatasourceUid);
        command.Parameters.AddWithValue("$useToken", row.UseToken ? 1 : 0);
        command.Parameters.AddWithValue("$token", (object?)row.ProtectedToken ?? DBNull.Value);
        command.ExecuteNonQuery();
    }

    public void DeleteSignIn()
    {
        using var connection = _db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM grafana_sign_in WHERE id = 1";
        command.ExecuteNonQuery();
    }

    /// <summary>The Grafana link pasted last, or null. A link holds no secret.</summary>
    public string? GetLastLink() => _db.GetMeta(LastLinkKey);

    public void SetLastLink(string link) => _db.SetMeta(LastLinkKey, link);

    /// <summary>Which sections of the import dialog were open. Sections never saved are absent.</summary>
    public Dictionary<string, bool> GetSections()
    {
        var stored = _db.GetMeta(SectionsKey);
        if (string.IsNullOrEmpty(stored)) return new Dictionary<string, bool>();
        try
        {
            return JsonSerializer.Deserialize<Dictionary<string, bool>>(stored) ?? new Dictionary<string, bool>();
        }
        catch (JsonException)
        {
            return new Dictionary<string, bool>();
        }
    }

    public void SetSections(IReadOnlyDictionary<string, bool> sections) =>
        _db.SetMeta(SectionsKey, JsonSerializer.Serialize(sections));

    public bool IsLegacyImported() => _db.GetMeta(LegacyImportedFlag) == "1";

    /// <summary>
    /// Writes what earlier versions kept in the browser's storage, in one transaction, and sets the flag. Nothing that is
    /// already in the database is overwritten: a preset with the same name, an existing sign-in, a link or sections that
    /// were saved since. Returns true when the sign-in was written, so the caller knows to store its cookie too.
    /// </summary>
    public bool ImportLegacy(
        IReadOnlyList<GrafanaPreset> presets,
        string? lastLink,
        IReadOnlyDictionary<string, bool>? sections,
        GrafanaSignInRow? signIn)
    {
        using var connection = _db.Open();
        using var tx = connection.BeginTransaction();

        if (ReadMeta(connection, tx, LegacyImportedFlag) == "1") return false;

        foreach (var preset in presets)
        {
            using var insert = connection.CreateCommand();
            insert.Transaction = tx;
            insert.CommandText = """
                INSERT OR IGNORE INTO grafana_preset (name, team, service_name, environment, window_minutes)
                VALUES ($name, $team, $service, $environment, $window)
                """;
            AddPreset(insert, preset);
            insert.ExecuteNonQuery();
        }

        var signInWritten = false;
        if (signIn is not null && !HasSignIn(connection, tx))
        {
            using var insert = connection.CreateCommand();
            insert.Transaction = tx;
            insert.CommandText = """
                INSERT INTO grafana_sign_in (id, base_url, datasource_uid, use_token, protected_token)
                VALUES (1, $baseUrl, $datasource, $useToken, $token)
                """;
            insert.Parameters.AddWithValue("$baseUrl", signIn.BaseUrl);
            insert.Parameters.AddWithValue("$datasource", signIn.DatasourceUid);
            insert.Parameters.AddWithValue("$useToken", signIn.UseToken ? 1 : 0);
            insert.Parameters.AddWithValue("$token", (object?)signIn.ProtectedToken ?? DBNull.Value);
            insert.ExecuteNonQuery();
            signInWritten = true;
        }

        if (!string.IsNullOrWhiteSpace(lastLink) && ReadMeta(connection, tx, LastLinkKey) is null)
        {
            SetMetaIn(connection, tx, LastLinkKey, lastLink.Trim());
        }

        if (sections is { Count: > 0 } && ReadMeta(connection, tx, SectionsKey) is null)
        {
            SetMetaIn(connection, tx, SectionsKey, JsonSerializer.Serialize(sections));
        }

        SetMetaIn(connection, tx, LegacyImportedFlag, "1");
        tx.Commit();
        return signInWritten;
    }

    private static void AddPreset(SqliteCommand command, GrafanaPreset preset)
    {
        command.Parameters.AddWithValue("$name", preset.Name);
        command.Parameters.AddWithValue("$team", preset.Team ?? "");
        command.Parameters.AddWithValue("$service", preset.ServiceName ?? "");
        command.Parameters.AddWithValue("$environment", preset.Environment ?? "");
        command.Parameters.AddWithValue("$window", preset.WindowMinutes);
    }

    private static bool HasSignIn(SqliteConnection connection, SqliteTransaction tx)
    {
        using var check = connection.CreateCommand();
        check.Transaction = tx;
        check.CommandText = "SELECT COUNT(*) FROM grafana_sign_in WHERE id = 1";
        return Convert.ToInt64(check.ExecuteScalar()) > 0;
    }

    private static string? ReadMeta(SqliteConnection connection, SqliteTransaction tx, string key)
    {
        using var read = connection.CreateCommand();
        read.Transaction = tx;
        read.CommandText = "SELECT value FROM app_meta WHERE key = $key";
        read.Parameters.AddWithValue("$key", key);
        return read.ExecuteScalar() as string;
    }

    private static void SetMetaIn(SqliteConnection connection, SqliteTransaction tx, string key, string value)
    {
        using var write = connection.CreateCommand();
        write.Transaction = tx;
        write.CommandText = "INSERT OR REPLACE INTO app_meta (key, value) VALUES ($key, $value)";
        write.Parameters.AddWithValue("$key", key);
        write.Parameters.AddWithValue("$value", value);
        write.ExecuteNonQuery();
    }
}
