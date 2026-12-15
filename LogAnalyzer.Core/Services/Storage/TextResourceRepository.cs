using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;

namespace LogAnalyzer.Services.Storage;

/// <summary>One text as the database keeps it: a key (a translation key or a prompt name), its language and its text.</summary>
public sealed record TextRow(string Key, string Lang, string Text);

/// <summary>
/// The built-in interface translations in the app database (table <c>text_resource</c>, scope <see cref="UiScope"/>).
/// Each row also keeps a fingerprint of the text it was seeded with, which is how the database tells a row the user
/// changed by hand from one that still holds the built-in text. The AI prompts have their own table, see
/// <see cref="AiPromptRepository"/>.
/// </summary>
public sealed class TextResourceRepository
{
    public const string UiScope = "ui";

    private readonly AppDatabase _db;

    public TextResourceRepository(AppDatabase db)
    {
        _db = db;
    }

    /// <summary>Every row of a scope, ordered by key and language.</summary>
    public IReadOnlyList<TextRow> Load(string scope)
    {
        using var connection = _db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT key, lang, text FROM text_resource WHERE scope = $scope ORDER BY key, lang";
        command.Parameters.AddWithValue("$scope", scope);
        using var reader = command.ExecuteReader();
        var result = new List<TextRow>();
        while (reader.Read()) result.Add(new TextRow(reader.GetString(0), reader.GetString(1), reader.GetString(2)));
        return result;
    }

    /// <summary>
    /// Brings a scope up to the built-in text of this version, in one transaction:
    /// <list type="bullet">
    /// <item>a row that is missing is added;</item>
    /// <item>a row still holding the text it was seeded with takes the new built-in text, if that changed;</item>
    /// <item>a row the user has edited is kept as it is;</item>
    /// <item>a row whose built-in text no longer exists is removed, unless the user has edited it.</item>
    /// </list>
    /// </summary>
    public void Sync(string scope, IReadOnlyList<TextRow> builtIn)
    {
        using var connection = _db.Open();
        using var tx = connection.BeginTransaction();

        var stored = new Dictionary<(string Key, string Lang), (string Text, string SeededHash)>();
        using (var read = connection.CreateCommand())
        {
            read.Transaction = tx;
            read.CommandText = "SELECT key, lang, text, seeded_hash FROM text_resource WHERE scope = $scope";
            read.Parameters.AddWithValue("$scope", scope);
            using var reader = read.ExecuteReader();
            while (reader.Read())
                stored[(reader.GetString(0), reader.GetString(1))] = (reader.GetString(2), reader.GetString(3));
        }

        var shipped = new HashSet<(string Key, string Lang)>();
        foreach (var row in builtIn)
        {
            shipped.Add((row.Key, row.Lang));
            var hash = Fingerprint(row.Text);
            if (stored.TryGetValue((row.Key, row.Lang), out var existing))
            {
                var unedited = existing.SeededHash == Fingerprint(existing.Text);
                if (unedited && existing.SeededHash != hash) Write(connection, tx, scope, row, hash);
            }
            else
            {
                Write(connection, tx, scope, row, hash);
            }
        }

        foreach (var (key, value) in stored)
        {
            if (shipped.Contains(key) || value.SeededHash != Fingerprint(value.Text)) continue;
            using var delete = connection.CreateCommand();
            delete.Transaction = tx;
            delete.CommandText = "DELETE FROM text_resource WHERE scope = $scope AND key = $key AND lang = $lang";
            delete.Parameters.AddWithValue("$scope", scope);
            delete.Parameters.AddWithValue("$key", key.Key);
            delete.Parameters.AddWithValue("$lang", key.Lang);
            delete.ExecuteNonQuery();
        }

        tx.Commit();
    }

    /// <summary>Adds or replaces one row, with the fingerprint of the text it now holds as its seed.</summary>
    private static void Write(SqliteConnection connection, SqliteTransaction tx, string scope, TextRow row, string hash)
    {
        using var command = connection.CreateCommand();
        command.Transaction = tx;
        command.CommandText = "INSERT OR REPLACE INTO text_resource (scope, key, lang, text, seeded_hash) " +
                              "VALUES ($scope, $key, $lang, $text, $hash)";
        command.Parameters.AddWithValue("$scope", scope);
        command.Parameters.AddWithValue("$key", row.Key);
        command.Parameters.AddWithValue("$lang", row.Lang);
        command.Parameters.AddWithValue("$text", row.Text);
        command.Parameters.AddWithValue("$hash", hash);
        command.ExecuteNonQuery();
    }

    /// <summary>The SHA-256 of a text, as hex: equal texts give equal fingerprints.</summary>
    public static string Fingerprint(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
}
