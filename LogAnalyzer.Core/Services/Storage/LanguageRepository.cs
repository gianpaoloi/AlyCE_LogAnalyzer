using System.Text.Json;

namespace LogAnalyzer.Services.Storage;

/// <summary>
/// The user's own interface languages in the app database: each language as its JSON, the README it carries, and
/// which language is active. Codes are compared without regard to case, as the built-in ones are.
/// </summary>
public sealed class LanguageRepository
{
    /// <summary>The <c>app_meta</c> flag that says the browser storage of earlier versions was already moved here.</summary>
    public const string LegacyImportedFlag = "languages.legacyImported";

    private const string ActiveKeyName = "language.active";

    private readonly AppDatabase _db;

    public LanguageRepository(AppDatabase db)
    {
        _db = db;
    }

    /// <summary>The stored languages, as their JSON. Order is not significant; the store sorts them.</summary>
    public IReadOnlyList<string> LoadCustomJson()
    {
        using var connection = _db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT data FROM custom_language";
        using var reader = command.ExecuteReader();
        var result = new List<string>();
        while (reader.Read()) result.Add(reader.GetString(0));
        return result;
    }

    /// <summary>Adds the language, or replaces the one with the same code.</summary>
    public void Upsert(string code, string json)
    {
        using var connection = _db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "INSERT OR REPLACE INTO custom_language (code, data) VALUES ($code, $data)";
        command.Parameters.AddWithValue("$code", code);
        command.Parameters.AddWithValue("$data", json);
        command.ExecuteNonQuery();
    }

    /// <summary>Removes the language and its README in one transaction.</summary>
    public void Delete(string code)
    {
        using var connection = _db.Open();
        using var tx = connection.BeginTransaction();
        foreach (var sql in new[]
                 {
                     "DELETE FROM custom_language WHERE code = $code",
                     "DELETE FROM language_readme WHERE code = $code",
                 })
        {
            using var command = connection.CreateCommand();
            command.Transaction = tx;
            command.CommandText = sql;
            command.Parameters.AddWithValue("$code", code);
            command.ExecuteNonQuery();
        }
        tx.Commit();
    }

    public string? GetReadme(string code)
    {
        using var connection = _db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT text FROM language_readme WHERE code = $code";
        command.Parameters.AddWithValue("$code", code);
        return command.ExecuteScalar() as string;
    }

    public void SetReadme(string code, string text)
    {
        using var connection = _db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "INSERT OR REPLACE INTO language_readme (code, text) VALUES ($code, $text)";
        command.Parameters.AddWithValue("$code", code);
        command.Parameters.AddWithValue("$text", text);
        command.ExecuteNonQuery();
    }

    public void RemoveReadme(string code)
    {
        using var connection = _db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM language_readme WHERE code = $code";
        command.Parameters.AddWithValue("$code", code);
        command.ExecuteNonQuery();
    }

    /// <summary>The code of the language last chosen, or null when none was chosen.</summary>
    public string? GetActiveCode() => _db.GetMeta(ActiveKeyName);

    public void SetActiveCode(string code) => _db.SetMeta(ActiveKeyName, code);

    public bool IsLegacyImported() => _db.GetMeta(LegacyImportedFlag) == "1";

    /// <summary>
    /// Writes what earlier versions kept in the browser's storage, in one transaction, and sets the flag. A language
    /// that does not parse is skipped rather than guessed at. Checked again inside the transaction, so two windows
    /// starting at once do not both import.
    /// </summary>
    public void ImportLegacy(IReadOnlyList<string> languagesJson, string? activeCode, IReadOnlyDictionary<string, string> readmes)
    {
        var parsed = languagesJson
            .Select(json => (Json: json, Code: CodeOf(json)))
            .Where(x => x.Code is not null)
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

        foreach (var (json, code) in parsed)
        {
            using var insert = connection.CreateCommand();
            insert.Transaction = tx;
            insert.CommandText = "INSERT OR REPLACE INTO custom_language (code, data) VALUES ($code, $data)";
            insert.Parameters.AddWithValue("$code", code!);
            insert.Parameters.AddWithValue("$data", json);
            insert.ExecuteNonQuery();
        }

        foreach (var (code, text) in readmes)
        {
            if (parsed.All(p => !string.Equals(p.Code, code, StringComparison.OrdinalIgnoreCase))) continue;
            using var insert = connection.CreateCommand();
            insert.Transaction = tx;
            insert.CommandText = "INSERT OR REPLACE INTO language_readme (code, text) VALUES ($code, $text)";
            insert.Parameters.AddWithValue("$code", code);
            insert.Parameters.AddWithValue("$text", text);
            insert.ExecuteNonQuery();
        }

        if (!string.IsNullOrEmpty(activeCode))
        {
            using var active = connection.CreateCommand();
            active.Transaction = tx;
            active.CommandText = "INSERT OR REPLACE INTO app_meta (key, value) VALUES ($key, $value)";
            active.Parameters.AddWithValue("$key", ActiveKeyName);
            active.Parameters.AddWithValue("$value", activeCode);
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

    /// <summary>The code inside a stored language, or null when the text is not a language.</summary>
    private static string? CodeOf(string json)
    {
        try
        {
            var code = JsonDocument.Parse(json).RootElement.TryGetProperty("Code", out var element) ? element.GetString() : null;
            return string.IsNullOrWhiteSpace(code) ? null : code;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
