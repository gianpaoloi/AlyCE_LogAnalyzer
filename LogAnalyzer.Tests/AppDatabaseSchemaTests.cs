using LogAnalyzer.Services.Storage;
using Microsoft.Data.Sqlite;
using Xunit;

namespace LogAnalyzer.Tests;

/// <summary>The schema version of the app database: fresh files, upgrades, refusals and rollbacks.</summary>
public sealed class AppDatabaseSchemaTests : IDisposable
{
    private const string AddTable2 = "CREATE TABLE extra (x INTEGER NOT NULL);";

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "alyce-tests", Guid.NewGuid().ToString("N"));

    private string File => Path.Combine(_folder, "alyce.db");

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
        }
        catch (IOException)
        {
            // A locked file in the temp folder is left for the system to clean up.
        }
    }

    private static SchemaMigration Step1 => AppDatabase.Migrations[0];

    private static SchemaMigration Step2(string sql = AddTable2) =>
        new(2, sql, "Test step");

    private bool HasTable(string name)
    {
        using var connection = new SqliteConnection($"Data Source={File}");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = $name";
        command.Parameters.AddWithValue("$name", name);
        return Convert.ToInt64(command.ExecuteScalar()) == 1;
    }

    [Fact]
    public void Prompt_rows_in_the_old_text_table_move_to_the_prompt_table_on_upgrade()
    {
        // A file at version 4 with a prompt row in text_resource, as the previous build left it.
        var earlier = AppDatabase.Migrations.Take(4).ToList();
        new AppDatabase(File, earlier).Open().Dispose();
        using (var raw = new SqliteConnection($"Data Source={File}"))
        {
            raw.Open();
            using var insert = raw.CreateCommand();
            insert.CommandText = "INSERT INTO text_resource (scope, key, lang, text, seeded_hash) " +
                                 "VALUES ('prompt', 'triage', 'en', 'Edited triage', 'x')";
            insert.ExecuteNonQuery();
        }

        var db = new AppDatabase(File);
        using var connection = db.Open();
        using var count = connection.CreateCommand();
        count.CommandText = "SELECT text FROM ai_prompt WHERE name = 'triage' AND lang = 'en'";
        Assert.Equal("Edited triage", count.ExecuteScalar());
        using var left = connection.CreateCommand();
        left.CommandText = "SELECT COUNT(*) FROM text_resource WHERE scope = 'prompt'";
        Assert.Equal(0L, left.ExecuteScalar());
    }

    [Fact]
    public void A_new_file_is_brought_to_the_latest_version()
    {
        var db = new AppDatabase(File);

        Assert.Equal(AppDatabase.LatestVersion, db.SchemaVersion);
        Assert.Equal(6, AppDatabase.LatestVersion);
    }

    [Fact]
    public void Opening_a_file_at_the_latest_version_does_not_apply_the_steps_again()
    {
        // The second run would fail on the plain CREATE TABLE if the step ran twice.
        var migrations = new[] { Step1, Step2() };
        _ = new AppDatabase(File, migrations).SchemaVersion;
        var again = new AppDatabase(File, migrations);

        Assert.Equal(2, again.SchemaVersion);
        Assert.True(HasTable("extra"));
    }

    [Fact]
    public void An_older_file_is_upgraded_with_its_data_kept()
    {
        new AppDatabase(File, [Step1]).SetMeta("kept", "yes");

        var upgraded = new AppDatabase(File, [Step1, Step2()]);

        Assert.Equal(2, upgraded.SchemaVersion);
        Assert.Equal("yes", upgraded.GetMeta("kept"));
        Assert.True(HasTable("extra"));
    }

    [Fact]
    public void A_file_from_a_newer_app_is_refused_and_left_unchanged()
    {
        _ = new AppDatabase(File, [Step1, Step2()]).SchemaVersion;

        var older = new AppDatabase(File, [Step1]);
        var error = Assert.Throws<InvalidOperationException>(() => older.Open());

        Assert.Contains("newer version", error.Message);
        Assert.Equal(2, new AppDatabase(File, [Step1, Step2()]).SchemaVersion);
    }

    [Fact]
    public void A_failing_step_is_rolled_back_and_the_version_stays_where_it_was()
    {
        // The first statement would succeed; the second is not SQL. The whole step must be undone.
        var broken = Step2("CREATE TABLE partial (x INTEGER); THIS IS NOT SQL;");

        Assert.ThrowsAny<SqliteException>(() => new AppDatabase(File, [Step1, broken]).Open());

        Assert.Equal(1, new AppDatabase(File, [Step1]).SchemaVersion);
        Assert.False(HasTable("partial"));
    }

    [Fact]
    public void A_file_made_before_versions_existed_moves_to_version_1_without_losing_data()
    {
        // Created the way the first builds did it: the tables exist, but user_version was never set.
        Directory.CreateDirectory(_folder);
        using (var raw = new SqliteConnection($"Data Source={File}"))
        {
            raw.Open();
            using var create = raw.CreateCommand();
            create.CommandText = AppDatabase.Migrations[0].Sql;
            create.ExecuteNonQuery();
            using var insert = raw.CreateCommand();
            insert.CommandText = "INSERT INTO app_meta (key, value) VALUES ('kept', 'yes')";
            insert.ExecuteNonQuery();
        }

        var db = new AppDatabase(File);

        Assert.Equal(AppDatabase.LatestVersion, db.SchemaVersion);
        Assert.Equal("yes", db.GetMeta("kept"));
    }

    [Fact]
    public void Steps_must_be_numbered_in_order_from_one()
    {
        Assert.Throws<ArgumentException>(() => new AppDatabase(File, [Step2()]));
        Assert.Throws<ArgumentException>(() => new AppDatabase(File, [Step1, new SchemaMigration(3, "SELECT 1;", "gap")]));
    }
}
