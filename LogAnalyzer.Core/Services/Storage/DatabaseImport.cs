using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LogAnalyzer.Services.Analysis;
using Microsoft.Data.Sqlite;

namespace LogAnalyzer.Services.Storage;

/// <summary>
/// One sensitive setting whose value an imported database would change. <see cref="Category"/> is a
/// stable key the interface localises (<c>aiProviders</c>, <c>grafana</c>, <c>updateRepository</c>,
/// <c>aiPrompts</c>, <c>translations</c>, <c>customLanguages</c>, <c>customSkins</c>,
/// <c>anonymizer</c>, <c>savedViews</c>); the values are summaries safe to show — endpoints and names, never a secret
/// itself, only whether one is present.
/// </summary>
public sealed record ImportChange(string Category, string? Current, string? Imported);

/// <summary>
/// What importing a database file would do, computed without applying it: the sensitive changes it
/// carries, and the rows the import will drop because they fail the same validation the language
/// and skin imports apply (unsafe markup in a stored translation, an invalid custom language or
/// skin). The interface shows this and only imports after an explicit confirmation, so a database
/// received from someone else cannot silently repoint the AI provider, Grafana or the update
/// repository, or plant markup in the interface text.
/// </summary>
public sealed record DatabaseImportPreview(
    IReadOnlyList<ImportChange> Changes,
    int UnsafeTranslationRows,
    int InvalidLanguages,
    int InvalidSkins)
{
    /// <summary>True when the file would change something sensitive or carries rows that will be dropped.</summary>
    public bool HasWarnings =>
        Changes.Count > 0 || UnsafeTranslationRows > 0 || InvalidLanguages > 0 || InvalidSkins > 0;
}

/// <summary>Reads and sanitises an imported database copy. Used by <see cref="AppDatabase"/>.</summary>
internal static class DatabaseImport
{
    /// <summary>The sensitive part of one database, as comparable summaries.</summary>
    internal sealed record Snapshot(
        string? AiProviders,
        string? Grafana,
        string? UpdateRepository,
        IReadOnlyDictionary<string, string> Prompts,
        IReadOnlyDictionary<string, string> Translations,
        string? CustomLanguages,
        string? CustomSkins,
        string? Anonymizer,
        string? SavedViews,
        string? ReportTemplates);

    public static Snapshot Read(SqliteConnection connection) => new(
        AiProviders: ReadAiProviders(connection),
        Grafana: ReadGrafana(connection),
        UpdateRepository: ReadUpdateRepository(connection),
        Prompts: ReadPairs(connection, "ai_prompt",
            "SELECT name || ' (' || lang || ')', text FROM ai_prompt"),
        Translations: ReadPairs(connection, "text_resource",
            "SELECT key || ' (' || lang || ')', text FROM text_resource WHERE scope = 'ui'"),
        CustomLanguages: ReadList(connection, "custom_language",
            "SELECT code FROM custom_language ORDER BY code"),
        CustomSkins: ReadList(connection, "custom_skin",
            "SELECT name FROM custom_skin ORDER BY name"),
        Anonymizer: ReadAnonymizer(connection),
        SavedViews: ReadSavedViews(connection),
        ReportTemplates: ReadReportTemplates(connection));

    public static DatabaseImportPreview Compare(Snapshot current, Snapshot imported, SqliteConnection importedDb)
    {
        var changes = new List<ImportChange>();
        void Add(string category, string? from, string? to)
        {
            if (!string.Equals(from, to, StringComparison.Ordinal))
                changes.Add(new ImportChange(category, from, to));
        }

        Add("aiProviders", current.AiProviders, imported.AiProviders);
        Add("grafana", current.Grafana, imported.Grafana);
        Add("updateRepository", current.UpdateRepository, imported.UpdateRepository);
        Add("customLanguages", current.CustomLanguages, imported.CustomLanguages);
        Add("customSkins", current.CustomSkins, imported.CustomSkins);
        Add("anonymizer", current.Anonymizer, imported.Anonymizer);
        Add("savedViews", current.SavedViews, imported.SavedViews);
        Add("reportTemplates", current.ReportTemplates, imported.ReportTemplates);

        var changedPrompts = DifferingKeys(current.Prompts, imported.Prompts);
        if (changedPrompts.Count > 0)
            changes.Add(new ImportChange("aiPrompts", null,
                $"{changedPrompts.Count}: {string.Join(", ", changedPrompts.Take(10))}" +
                (changedPrompts.Count > 10 ? ", …" : "")));

        var changedTexts = DifferingKeys(current.Translations, imported.Translations);
        if (changedTexts.Count > 0)
            changes.Add(new ImportChange("translations", null, changedTexts.Count.ToString()));

        return new DatabaseImportPreview(
            changes,
            UnsafeTranslationRows(importedDb).Count,
            InvalidLanguages(importedDb).Count,
            InvalidSkins(importedDb).Count);
    }

    /// <summary>
    /// Drops, from the imported copy, the rows that would bypass the validation their own import
    /// paths apply: stored translations with unsafe markup (rendered as markup in places, so a
    /// planted row is stored XSS; the built-in text is reseeded after the import), and custom
    /// languages or skins that do not parse or validate. Everything else is the user's to confirm.
    /// </summary>
    public static void Sanitize(SqliteConnection connection)
    {
        using var tx = connection.BeginTransaction();

        foreach (var (key, lang) in UnsafeTranslationRows(connection))
            Execute(connection, tx,
                "DELETE FROM text_resource WHERE scope = 'ui' AND key = $key AND lang = $lang",
                ("$key", key), ("$lang", lang));

        foreach (var code in InvalidLanguages(connection))
        {
            Execute(connection, tx, "DELETE FROM custom_language WHERE code = $code", ("$code", code));
            Execute(connection, tx, "DELETE FROM language_readme WHERE code = $code", ("$code", code));
        }

        foreach (var name in InvalidSkins(connection))
            Execute(connection, tx, "DELETE FROM custom_skin WHERE name = $name", ("$name", name));

        tx.Commit();
    }

    // ------------------------------------------------------------------ validation

    private static List<(string Key, string Lang)> UnsafeTranslationRows(SqliteConnection connection)
    {
        var rows = new List<(string, string)>();
        if (!HasTable(connection, "text_resource")) return rows;
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT key, lang, text FROM text_resource WHERE scope = 'ui'";
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            if (LanguageCatalog.ContainsUnsafeMarkup(reader.GetString(2)))
                rows.Add((reader.GetString(0), reader.GetString(1)));
        }
        return rows;
    }

    private static List<string> InvalidLanguages(SqliteConnection connection)
    {
        var invalid = new List<string>();
        if (!HasTable(connection, "custom_language")) return invalid;
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT code, data FROM custom_language";
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            var code = reader.GetString(0);
            try
            {
                var language = JsonSerializer.Deserialize<AppLanguage>(reader.GetString(1));
                if (language is null || LanguageCatalog.Validate(language) is not null) invalid.Add(code);
            }
            catch (JsonException)
            {
                invalid.Add(code);
            }
        }
        return invalid;
    }

    private static List<string> InvalidSkins(SqliteConnection connection)
    {
        var invalid = new List<string>();
        if (!HasTable(connection, "custom_skin")) return invalid;
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT name, data FROM custom_skin";
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            var name = reader.GetString(0);
            try
            {
                var skin = JsonSerializer.Deserialize<AppSkin>(reader.GetString(1));
                if (skin is null || SkinCatalog.Validate(skin) is not null) invalid.Add(name);
            }
            catch (JsonException)
            {
                invalid.Add(name);
            }
        }
        return invalid;
    }

    // ------------------------------------------------------------------ snapshot parts

    private static string? ReadAiProviders(SqliteConnection connection)
    {
        if (!HasTable(connection, "ai_provider")) return null;
        var parts = new List<string>();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT data FROM ai_provider ORDER BY position";
        using var reader = command.ExecuteReader();
        while (reader.Read()) parts.Add(SummarizeProvider(reader.GetString(0)));
        return parts.Count == 0 ? null : string.Join("; ", parts);
    }

    /// <summary>"Name (Kind) BaseUrl [Model], secret: yes/no" — the secret value is never read out.</summary>
    private static string SummarizeProvider(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            string? Get(string name) =>
                root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
                    ? value.GetString()
                    : null;
            var secret = Get("Secret");
            return $"{Get("Name") ?? "?"} ({Get("Kind") ?? "?"}) {Get("BaseUrl") ?? "?"} " +
                   $"[{Get("Model") ?? "?"}], secret: {(string.IsNullOrEmpty(secret) ? "no" : "yes")}";
        }
        catch (JsonException)
        {
            return "(unreadable provider entry)";
        }
    }

    private static string? ReadGrafana(SqliteConnection connection)
    {
        if (!HasTable(connection, "grafana_sign_in")) return null;
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT base_url, protected_token FROM grafana_sign_in WHERE id = 1";
        using var reader = command.ExecuteReader();
        if (!reader.Read()) return null;
        var token = reader.IsDBNull(1) ? null : reader.GetString(1);
        return $"{reader.GetString(0)}, token: {(string.IsNullOrEmpty(token) ? "no" : "yes")}";
    }

    private static string? ReadUpdateRepository(SqliteConnection connection)
    {
        var json = ReadMeta(connection, "updates.options");
        if (string.IsNullOrEmpty(json)) return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            var repository = root.TryGetProperty("Repository", out var value) &&
                             value.ValueKind == JsonValueKind.String
                ? value.GetString()
                : null;
            var enabled = !root.TryGetProperty("Enabled", out var flag) ||
                          flag.ValueKind != JsonValueKind.False;
            return repository is null ? null : $"{repository} (enabled: {(enabled ? "yes" : "no")})";
        }
        catch (JsonException)
        {
            return "(unreadable update settings)";
        }
    }

    /// <summary>A short fingerprint of the anonymizer rules: enough to show they change, without showing them.</summary>
    private static string? ReadAnonymizer(SqliteConnection connection)
    {
        var config = ReadMeta(connection, "anonymizer.config");
        var flags = ReadMeta(connection, "anonymizer.flags");
        if (config is null && flags is null) return null;
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes((config ?? "") + "\n" + (flags ?? "")));
        return Convert.ToHexString(hash)[..8].ToLowerInvariant();
    }

    /// <summary>
    /// Saved Explorer views as "count: name, name, …" — names only. A saved search can
    /// contain sensitive text, so the preview never shows what a view searches for.
    /// </summary>
    private static string? ReadSavedViews(SqliteConnection connection)
    {
        var json = ReadMeta(connection, SavedViewsSettings.Key);
        if (string.IsNullOrEmpty(json)) return null;
        var views = SavedViewsSettings.Parse(json);
        if (views.Count == 0) return null;
        var names = string.Join(", ", views.Take(10).Select(v => v.Name));
        return $"{views.Count}: {names}" + (views.Count > 10 ? ", …" : "");
    }

    /// <summary>
    /// Saved report templates as "count: name, name, …" — names only, like the saved views. A template holds no log
    /// content, but its title is free text, so the preview does not show it.
    /// </summary>
    private static string? ReadReportTemplates(SqliteConnection connection)
    {
        var json = ReadMeta(connection, ReportTemplateSettings.Key);
        if (string.IsNullOrEmpty(json)) return null;
        var templates = ReportTemplateSettings.Parse(json);
        if (templates.Count == 0) return null;
        var names = string.Join(", ", templates.Take(10).Select(t => t.Name));
        return $"{templates.Count}: {names}" + (templates.Count > 10 ? ", …" : "");
    }

    private static string? ReadMeta(SqliteConnection connection, string key)
    {
        if (!HasTable(connection, "app_meta")) return null;
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT value FROM app_meta WHERE key = $key";
        command.Parameters.AddWithValue("$key", key);
        return command.ExecuteScalar() as string;
    }

    private static IReadOnlyDictionary<string, string> ReadPairs(
        SqliteConnection connection, string table, string sql)
    {
        var pairs = new Dictionary<string, string>(StringComparer.Ordinal);
        if (!HasTable(connection, table)) return pairs;
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        using var reader = command.ExecuteReader();
        while (reader.Read()) pairs[reader.GetString(0)] = reader.GetString(1);
        return pairs;
    }

    private static string? ReadList(SqliteConnection connection, string table, string sql)
    {
        if (!HasTable(connection, table)) return null;
        var items = new List<string>();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        using var reader = command.ExecuteReader();
        while (reader.Read()) items.Add(reader.GetString(0));
        return items.Count == 0 ? null : string.Join(", ", items);
    }

    private static List<string> DifferingKeys(
        IReadOnlyDictionary<string, string> current, IReadOnlyDictionary<string, string> imported)
    {
        var keys = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var (key, text) in imported)
            if (!current.TryGetValue(key, out var existing) || existing != text) keys.Add(key);
        foreach (var key in current.Keys)
            if (!imported.ContainsKey(key)) keys.Add(key);
        return keys.ToList();
    }

    private static bool HasTable(SqliteConnection connection, string name)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = $name";
        command.Parameters.AddWithValue("$name", name);
        return Convert.ToInt32(command.ExecuteScalar()) > 0;
    }

    private static void Execute(
        SqliteConnection connection, SqliteTransaction tx, string sql,
        params (string Name, string Value)[] parameters)
    {
        using var command = connection.CreateCommand();
        command.Transaction = tx;
        command.CommandText = sql;
        foreach (var (name, value) in parameters) command.Parameters.AddWithValue(name, value);
        command.ExecuteNonQuery();
    }
}
