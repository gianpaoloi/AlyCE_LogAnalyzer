using Microsoft.Data.Sqlite;

namespace LogAnalyzer.Services.Storage;

/// <summary>One step of the database schema. Steps are applied in order of <see cref="Version"/>, once each.</summary>
/// <param name="Version">The schema version this step brings the database to. Versions start at 1 and never repeat.</param>
/// <param name="Sql">The statements of the step. Run in one transaction together with the version change.</param>
/// <param name="Description">What the step adds, for whoever reads the list.</param>
public sealed record SchemaMigration(int Version, string Sql, string Description);

/// <summary>
/// The app's own database: one SQLite file for the records the app keeps for the user (AI providers and their
/// usage, and the flags that say what was already moved here). It sits in the user's local application data, next
/// to the install folder rather than inside it, so an update or an uninstall does not delete it.
/// </summary>
/// <remarks>
/// <para>
/// The schema version is SQLite's own <c>PRAGMA user_version</c>, stored in the file itself. Opening the database
/// applies every <see cref="Migrations"/> step newer than that version, each in its own transaction together with the
/// version change, so a step that fails leaves the file as it was and the next start tries again.
/// </para>
/// <para>
/// A database written by a newer version of the app is refused, with nothing changed: an older build cannot know
/// what a newer schema means, so it must not write to it. The steps are never edited once released; a change to
/// the tables is a new step at the end of the list.
/// </para>
/// <para>
/// Each call opens a short connection; SQLite handles the locking.
/// </para>
/// </remarks>
public sealed class AppDatabase
{
    /// <summary>
    /// The schema, in order. Version 1 is the tables as the app first released them, written with
    /// "IF NOT EXISTS" so a file made before versions existed (user_version 0) moves to 1 without losing data.
    /// </summary>
    public static readonly IReadOnlyList<SchemaMigration> Migrations =
    [
        new(1, """
            CREATE TABLE IF NOT EXISTS app_meta (
                key   TEXT PRIMARY KEY,
                value TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS ai_provider (
                id       TEXT PRIMARY KEY,
                position INTEGER NOT NULL,
                data     TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS ai_setting (
                key   TEXT PRIMARY KEY,
                value TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS ai_usage_total (
                provider_id        TEXT PRIMARY KEY,
                requests           INTEGER NOT NULL,
                reported_requests  INTEGER NOT NULL,
                input_tokens       INTEGER NOT NULL,
                output_tokens      INTEGER NOT NULL,
                last_used_utc      TEXT NULL
            );
            CREATE TABLE IF NOT EXISTS ai_usage_event (
                id            INTEGER PRIMARY KEY AUTOINCREMENT,
                at_utc        TEXT NOT NULL,
                provider_id   TEXT NOT NULL,
                model         TEXT NOT NULL,
                input_tokens  INTEGER NULL,
                output_tokens INTEGER NULL,
                duration_ms   INTEGER NULL
            );
            CREATE INDEX IF NOT EXISTS ix_ai_usage_event_at ON ai_usage_event (at_utc);
            """,
        "Initial tables: app metadata, AI providers and active choice, usage totals and the answer log."),
        new(2, """
            CREATE TABLE IF NOT EXISTS custom_language (
                code TEXT PRIMARY KEY COLLATE NOCASE,
                data TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS language_readme (
                code TEXT PRIMARY KEY COLLATE NOCASE,
                text TEXT NOT NULL
            );
            """,
        "The user's own languages (as their JSON) and the README each one carries."),
        new(3, """
            CREATE TABLE IF NOT EXISTS text_resource (
                scope       TEXT NOT NULL,
                key         TEXT NOT NULL,
                lang        TEXT NOT NULL,
                text        TEXT NOT NULL,
                seeded_hash TEXT NOT NULL,
                PRIMARY KEY (scope, key, lang)
            );
            """,
        "Built-in text in the database: the interface translations and the AI system prompts, with a fingerprint of the built-in text each row was seeded with."),
        new(4, """
            CREATE TABLE IF NOT EXISTS custom_skin (
                name TEXT PRIMARY KEY COLLATE NOCASE,
                data TEXT NOT NULL
            );
            """,
        "The user's own colour skins, as their JSON. The active skin is kept in app_meta."),
        new(5, """
            CREATE TABLE IF NOT EXISTS ai_prompt (
                name        TEXT NOT NULL,
                lang        TEXT NOT NULL,
                text        TEXT NOT NULL,
                seeded_hash TEXT NOT NULL,
                PRIMARY KEY (name, lang)
            );
            INSERT OR IGNORE INTO ai_prompt (name, lang, text, seeded_hash)
                SELECT key, lang, text, seeded_hash FROM text_resource WHERE scope = 'prompt';
            DELETE FROM text_resource WHERE scope = 'prompt';
            """,
        "The AI system prompts get their own table. Any prompt rows already in text_resource move there."),
        new(6, """
            CREATE TABLE IF NOT EXISTS grafana_preset (
                name           TEXT PRIMARY KEY COLLATE NOCASE,
                team           TEXT NOT NULL,
                service_name   TEXT NOT NULL,
                environment    TEXT NOT NULL,
                window_minutes INTEGER NOT NULL
            );
            CREATE TABLE IF NOT EXISTS grafana_sign_in (
                id              INTEGER PRIMARY KEY CHECK (id = 1),
                base_url        TEXT NOT NULL,
                datasource_uid  TEXT NOT NULL,
                use_token       INTEGER NOT NULL,
                protected_token TEXT NULL
            );
            """,
        "Grafana import presets, and the remembered sign-in with its token encrypted. The session cookie stays in the browser."),
    ];

    /// <summary>The newest schema version this build knows.</summary>
    public static int LatestVersion => Migrations[^1].Version;

    private readonly object _initLock = new();
    private readonly string _connectionString;
    private readonly IReadOnlyList<SchemaMigration> _migrations;
    private bool _initialized;

    public AppDatabase() : this(DefaultPath)
    {
    }

    /// <param name="path">The database file. Its folder is created on first use.</param>
    /// <param name="migrations">The steps to apply. Null uses <see cref="Migrations"/>; tests pass their own.</param>
    public AppDatabase(string path, IReadOnlyList<SchemaMigration>? migrations = null)
    {
        Path = path;
        _migrations = migrations ?? Migrations;
        ValidateMigrations(_migrations);
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = SqliteOpenMode.ReadWriteCreate,
            // Pooling keeps the file locked after a call returns, and tests delete the file. Each call is short anyway.
            Pooling = false,
        }.ToString();
    }

    /// <summary>The default location: <c>%LOCALAPPDATA%\TeamSystem\AlyCE Log Analyzer Data\alyce.db</c>.</summary>
    public static string DefaultPath { get; } = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "TeamSystem", "AlyCE Log Analyzer Data", "alyce.db");

    public string Path { get; }

    /// <summary>The schema version the file is at now. Opens the file, so it also applies any pending steps.</summary>
    public int SchemaVersion
    {
        get
        {
            using var connection = Open();
            return ReadVersion(connection);
        }
    }

    /// <summary>
    /// Opens a connection, creating the folder and bringing the schema up to date on first use. Throws when the file
    /// cannot be opened, or when it was written by a newer app; the callers decide what that means for the user
    /// (a failed save, or an empty list).
    /// </summary>
    public SqliteConnection Open()
    {
        lock (_initLock)
        {
            if (!_initialized)
            {
                var folder = System.IO.Path.GetDirectoryName(Path);
                // The database holds sealed secrets and network configuration: on Unix the
                // folder is owner-only (0700) and so is the file (0600), whatever the umask.
                if (!string.IsNullOrEmpty(folder)) PrivateFiles.EnsurePrivateDirectory(folder);

                using var setup = new SqliteConnection(_connectionString);
                setup.Open();
                Migrate(setup);
                PrivateFiles.RestrictFile(Path);
                _initialized = true;
            }
        }

        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        return connection;
    }

    /// <summary>
    /// Writes a consistent copy of the whole database to <paramref name="destinationPath"/> (which must not exist).
    /// </summary>
    public void ExportTo(string destinationPath)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "VACUUM INTO $path";
        command.Parameters.AddWithValue("$path", destinationPath);
        command.ExecuteNonQuery();
        // An export is the whole configuration, sealed secrets included: owner-only on Unix.
        PrivateFiles.RestrictFile(destinationPath);
    }

    /// <summary>Raised after <see cref="ImportFrom"/> replaced the content, so cached settings can be read again.</summary>
    public event Action? Replaced;

    /// <summary>
    /// What importing <paramref name="sourcePath"/> would change, without applying it: the
    /// sensitive settings that differ (AI providers and their endpoints, the Grafana sign-in,
    /// the update repository, AI prompts, stored translations, custom languages and skins,
    /// anonymizer rules) and the rows the import would drop as invalid. The interface shows
    /// this and imports only after an explicit confirmation.
    /// </summary>
    /// <exception cref="InvalidDataException">The file is not an AlyCE database.</exception>
    public DatabaseImportPreview PreviewImport(string sourcePath)
    {
        var copy = PrepareImportCopy(sourcePath);
        try
        {
            using var imported = new SqliteConnection(ReadOnly(copy));
            imported.Open();
            using var current = Open();
            return DatabaseImport.Compare(
                DatabaseImport.Read(current), DatabaseImport.Read(imported), imported);
        }
        finally
        {
            DeleteQuietly(copy);
        }
    }

    /// <summary>
    /// Replaces the content of this database with the one in <paramref name="sourcePath"/>, a file made by
    /// <see cref="ExportTo"/>. The file is checked first (it must be an app database, not from a newer version) and
    /// brought to the current schema; rows that fail the validation their own import paths apply
    /// (unsafe markup in a stored translation, an invalid custom language or skin) are dropped
    /// from the copy before it lands, so an imported database cannot plant them. If anything is
    /// wrong this database is left as it was. Callers are expected to show
    /// <see cref="PreviewImport"/> and get an explicit confirmation first: the replacement itself
    /// is total, endpoints and prompts included.
    /// </summary>
    /// <exception cref="InvalidDataException">The file is not an AlyCE database.</exception>
    public void ImportFrom(string sourcePath)
    {
        var copy = PrepareImportCopy(sourcePath);
        try
        {
            using (var imported = new SqliteConnection(new SqliteConnectionStringBuilder
                   { DataSource = copy, Mode = SqliteOpenMode.ReadWrite, Pooling = false }.ToString()))
            {
                imported.Open();
                DatabaseImport.Sanitize(imported);
            }

            using (var target = Open())
            using (var from = new SqliteConnection(ReadOnly(copy)))
            {
                from.Open();
                from.BackupDatabase(target);
            }
            PrivateFiles.RestrictFile(Path);
        }
        finally
        {
            DeleteQuietly(copy);
        }

        Replaced?.Invoke();
    }

    private static string ReadOnly(string path) => new SqliteConnectionStringBuilder
        { DataSource = path, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString();

    /// <summary>
    /// Copies the candidate file to a private temp file, migrates the copy to the current schema
    /// and checks it really is an app database. The user's original is never touched. The caller
    /// deletes the copy.
    /// </summary>
    /// <exception cref="InvalidDataException">The file is not an AlyCE database.</exception>
    private string PrepareImportCopy(string sourcePath)
    {
        var copy = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"alyce-import-{Guid.NewGuid():N}.db");
        File.Copy(sourcePath, copy);
        // The copy carries the same sealed secrets as the original: owner-only while it exists.
        PrivateFiles.RestrictFile(copy);
        try
        {
            var source = new AppDatabase(copy, _migrations);
            try
            {
                using var check = source.Open();
                using var probe = check.CreateCommand();
                probe.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'app_meta'";
                if (Convert.ToInt32(probe.ExecuteScalar()) == 0)
                    throw new InvalidDataException("The file is not an AlyCE Log Analyzer database.");
            }
            catch (SqliteException ex)
            {
                throw new InvalidDataException("The file is not an AlyCE Log Analyzer database.", ex);
            }
            return copy;
        }
        catch
        {
            DeleteQuietly(copy);
            throw;
        }
    }

    private static void DeleteQuietly(string path)
    {
        try { File.Delete(path); } catch (IOException) { /* a temp file left behind is harmless */ }
    }

    /// <summary>A value kept in <c>app_meta</c>, or null when it was never set.</summary>
    public string? GetMeta(string key)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT value FROM app_meta WHERE key = $key";
        command.Parameters.AddWithValue("$key", key);
        return command.ExecuteScalar() as string;
    }

    public void SetMeta(string key, string value)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "INSERT OR REPLACE INTO app_meta (key, value) VALUES ($key, $value)";
        command.Parameters.AddWithValue("$key", key);
        command.Parameters.AddWithValue("$value", value);
        command.ExecuteNonQuery();
    }

    /// <summary>Applies every step newer than the file's version, one transaction each. Refuses a newer file.</summary>
    private void Migrate(SqliteConnection connection)
    {
        var current = ReadVersion(connection);
        var latest = _migrations[^1].Version;
        if (current > latest)
            throw new InvalidOperationException(
                $"The database was written by a newer version of the app (schema {current}; this version knows up to {latest}). " +
                "It has not been changed.");

        foreach (var step in _migrations.Where(s => s.Version > current))
        {
            using var tx = connection.BeginTransaction();
            using (var command = connection.CreateCommand())
            {
                command.Transaction = tx;
                command.CommandText = step.Sql;
                command.ExecuteNonQuery();
            }
            // PRAGMA user_version is stored in the file, so it rolls back with the step if the step fails.
            using (var version = connection.CreateCommand())
            {
                version.Transaction = tx;
                version.CommandText = $"PRAGMA user_version = {step.Version}";
                version.ExecuteNonQuery();
            }
            tx.Commit();
        }
    }

    private static int ReadVersion(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA user_version";
        return Convert.ToInt32(command.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);
    }

    private static void ValidateMigrations(IReadOnlyList<SchemaMigration> migrations)
    {
        if (migrations.Count == 0) throw new ArgumentException("At least one schema step is needed.", nameof(migrations));
        for (var i = 0; i < migrations.Count; i++)
        {
            if (migrations[i].Version != i + 1)
                throw new ArgumentException(
                    $"Schema steps must be numbered 1, 2, 3 in order; step {i + 1} is numbered {migrations[i].Version}.",
                    nameof(migrations));
        }
    }
}
