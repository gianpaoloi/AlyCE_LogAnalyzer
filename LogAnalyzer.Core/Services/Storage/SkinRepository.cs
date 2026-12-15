using System.Text.Json;

namespace LogAnalyzer.Services.Storage;

/// <summary>
/// The user's own colour skins in the app database: each skin as its JSON, and which skin is active. Names are
/// compared without regard to case, as the built-in ones are.
/// </summary>
public sealed class SkinRepository
{
    /// <summary>The <c>app_meta</c> flag that says the browser storage of earlier versions was already moved here.</summary>
    public const string LegacyImportedFlag = "skins.legacyImported";

    private const string ActiveKeyName = "skin.active";

    private readonly AppDatabase _db;

    public SkinRepository(AppDatabase db)
    {
        _db = db;
    }

    /// <summary>The stored skins, as their JSON. Order is not significant; the store sorts them.</summary>
    public IReadOnlyList<string> LoadCustomJson()
    {
        using var connection = _db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT data FROM custom_skin";
        using var reader = command.ExecuteReader();
        var result = new List<string>();
        while (reader.Read()) result.Add(reader.GetString(0));
        return result;
    }

    /// <summary>Adds the skin, or replaces the one with the same name.</summary>
    public void Upsert(string name, string json)
    {
        using var connection = _db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "INSERT OR REPLACE INTO custom_skin (name, data) VALUES ($name, $data)";
        command.Parameters.AddWithValue("$name", name);
        command.Parameters.AddWithValue("$data", json);
        command.ExecuteNonQuery();
    }

    public void Delete(string name)
    {
        using var connection = _db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM custom_skin WHERE name = $name";
        command.Parameters.AddWithValue("$name", name);
        command.ExecuteNonQuery();
    }

    /// <summary>The name of the skin last applied, or null when none was chosen.</summary>
    public string? GetActiveName() => _db.GetMeta(ActiveKeyName);

    public void SetActiveName(string name) => _db.SetMeta(ActiveKeyName, name);

    public bool IsLegacyImported() => _db.GetMeta(LegacyImportedFlag) == "1";

    /// <summary>
    /// Writes what earlier versions kept in the browser's storage, in one transaction, and sets the flag. A skin that
    /// does not parse is skipped rather than guessed at. Checked again inside the transaction, so two windows starting
    /// at once do not both import.
    /// </summary>
    public void ImportLegacy(IReadOnlyList<string> skinsJson, string? activeName)
    {
        var parsed = skinsJson
            .Select(json => (Json: json, Name: NameOf(json)))
            .Where(x => x.Name is not null)
            .ToList();

        using var connection = _db.Open();
        using var tx = connection.BeginTransaction();

        using (var check = connection.CreateCommand())
        {
            check.Transaction = tx;
            check.CommandText = "SELECT value FROM app_meta WHERE key = $key";
            check.Parameters.AddWithValue("$key", LegacyImportedFlag);
            if (check.ExecuteScalar() as string == "1") return;
        }

        foreach (var (json, name) in parsed)
        {
            using var insert = connection.CreateCommand();
            insert.Transaction = tx;
            insert.CommandText = "INSERT OR REPLACE INTO custom_skin (name, data) VALUES ($name, $data)";
            insert.Parameters.AddWithValue("$name", name!);
            insert.Parameters.AddWithValue("$data", json);
            insert.ExecuteNonQuery();
        }

        if (!string.IsNullOrEmpty(activeName))
        {
            using var active = connection.CreateCommand();
            active.Transaction = tx;
            active.CommandText = "INSERT OR REPLACE INTO app_meta (key, value) VALUES ($key, $value)";
            active.Parameters.AddWithValue("$key", ActiveKeyName);
            active.Parameters.AddWithValue("$value", activeName);
            active.ExecuteNonQuery();
        }

        using (var flag = connection.CreateCommand())
        {
            flag.Transaction = tx;
            flag.CommandText = "INSERT OR REPLACE INTO app_meta (key, value) VALUES ($key, '1')";
            flag.Parameters.AddWithValue("$key", LegacyImportedFlag);
            flag.ExecuteNonQuery();
        }

        tx.Commit();
    }

    /// <summary>The name inside a stored skin, or null when the text is not a skin.</summary>
    private static string? NameOf(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var name = document.RootElement.TryGetProperty("Name", out var element) ? element.GetString() : null;
            return string.IsNullOrWhiteSpace(name) ? null : name;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
