using Microsoft.Data.Sqlite;

namespace LogAnalyzer.Services.Storage;

/// <summary>
/// The AI system prompts in the app database, table <c>ai_prompt</c>: one row per prompt and language. Each row keeps
/// a fingerprint of the built-in text it was seeded with, so a prompt changed by hand is told apart from one that
/// still holds the built-in text.
/// </summary>
public sealed class AiPromptRepository
{
    private readonly AppDatabase _db;

    public AiPromptRepository(AppDatabase db)
    {
        _db = db;
    }

    /// <summary>Every stored prompt, ordered by name and language.</summary>
    public IReadOnlyList<TextRow> Load()
    {
        using var connection = _db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT name, lang, text FROM ai_prompt ORDER BY name, lang";
        using var reader = command.ExecuteReader();
        var result = new List<TextRow>();
        while (reader.Read()) result.Add(new TextRow(reader.GetString(0), reader.GetString(1), reader.GetString(2)));
        return result;
    }

    /// <summary>
    /// Brings the prompts up to the built-in text of this version, in one transaction:
    /// <list type="bullet">
    /// <item>a prompt that is missing is added (the first start inserts all the built-in prompts);</item>
    /// <item>a prompt still holding the text it was seeded with takes the new built-in text, if that changed;</item>
    /// <item>a prompt the user has edited is kept as it is;</item>
    /// <item>a prompt whose built-in text no longer exists is removed, unless it was edited.</item>
    /// </list>
    /// </summary>
    public void Sync(IReadOnlyList<TextRow> builtIn)
    {
        using var connection = _db.Open();
        using var tx = connection.BeginTransaction();

        var stored = new Dictionary<(string Name, string Lang), (string Text, string SeededHash)>();
        using (var read = connection.CreateCommand())
        {
            read.Transaction = tx;
            read.CommandText = "SELECT name, lang, text, seeded_hash FROM ai_prompt";
            using var reader = read.ExecuteReader();
            while (reader.Read())
                stored[(reader.GetString(0), reader.GetString(1))] = (reader.GetString(2), reader.GetString(3));
        }

        var shipped = new HashSet<(string Name, string Lang)>();
        foreach (var row in builtIn)
        {
            shipped.Add((row.Key, row.Lang));
            var hash = TextResourceRepository.Fingerprint(row.Text);
            if (stored.TryGetValue((row.Key, row.Lang), out var existing))
            {
                var unedited = existing.SeededHash == TextResourceRepository.Fingerprint(existing.Text);
                if (unedited && existing.SeededHash != hash) Write(connection, tx, row, hash);
            }
            else
            {
                Write(connection, tx, row, hash);
            }
        }

        foreach (var (key, value) in stored)
        {
            if (shipped.Contains(key) || value.SeededHash != TextResourceRepository.Fingerprint(value.Text)) continue;
            using var delete = connection.CreateCommand();
            delete.Transaction = tx;
            delete.CommandText = "DELETE FROM ai_prompt WHERE name = $name AND lang = $lang";
            delete.Parameters.AddWithValue("$name", key.Name);
            delete.Parameters.AddWithValue("$lang", key.Lang);
            delete.ExecuteNonQuery();
        }

        tx.Commit();
    }

    private static void Write(SqliteConnection connection, SqliteTransaction tx, TextRow row, string hash)
    {
        using var command = connection.CreateCommand();
        command.Transaction = tx;
        command.CommandText = "INSERT OR REPLACE INTO ai_prompt (name, lang, text, seeded_hash) " +
                              "VALUES ($name, $lang, $text, $hash)";
        command.Parameters.AddWithValue("$name", row.Key);
        command.Parameters.AddWithValue("$lang", row.Lang);
        command.Parameters.AddWithValue("$text", row.Text);
        command.Parameters.AddWithValue("$hash", hash);
        command.ExecuteNonQuery();
    }
}
