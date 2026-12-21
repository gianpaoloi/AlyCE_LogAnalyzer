using LogAnalyzer.Services;
using LogAnalyzer.Services.Ai;
using LogAnalyzer.Services.Storage;
using Xunit;

namespace LogAnalyzer.Tests;

/// <summary>The built-in text in the database: the sync rule, the catalog built from it, and the prompt defaults.</summary>
public sealed class BuiltInTextTests : IDisposable
{
    private const string Scope = TextResourceRepository.UiScope;

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "alyce-tests", Guid.NewGuid().ToString("N"));
    private readonly TextResourceRepository _texts;

    public BuiltInTextTests()
    {
        _texts = new TextResourceRepository(new AppDatabase(Path.Combine(_folder, "alyce.db")));
    }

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

    private static TextRow Row(string key, string lang, string text) => new(key, lang, text);

    private IReadOnlyList<TextRow> Stored() => _texts.Load(Scope);

    [Fact]
    public void A_missing_row_is_added()
    {
        _texts.Sync(Scope, [Row("a", "en", "Alpha")]);

        Assert.Equal([Row("a", "en", "Alpha")], Stored());
    }

    [Fact]
    public void An_unedited_row_takes_the_new_built_in_text()
    {
        _texts.Sync(Scope, [Row("a", "en", "Alpha")]);

        _texts.Sync(Scope, [Row("a", "en", "Alpha, revised")]);

        Assert.Equal("Alpha, revised", Assert.Single(Stored()).Text);
    }

    [Fact]
    public void A_row_the_user_edited_is_kept_when_the_built_in_text_changes()
    {
        _texts.Sync(Scope, [Row("a", "en", "Alpha")]);
        // Edited by hand in the database: the text no longer matches the fingerprint it was seeded with.

        WriteRawText(Scope, "a", "en", "My own text");
        _texts.Sync(Scope, [Row("a", "en", "Alpha, revised")]);

        Assert.Equal("My own text", Assert.Single(Stored()).Text);
    }

    [Fact]
    public void A_row_no_longer_built_in_is_removed_unless_edited()
    {
        _texts.Sync(Scope, [Row("kept", "en", "K"), Row("gone", "en", "G"), Row("edited", "en", "E")]);
        WriteRawText(Scope, "edited", "en", "changed");

        _texts.Sync(Scope, [Row("kept", "en", "K")]);

        var keys = Stored().Select(r => r.Key).OrderBy(k => k, StringComparer.Ordinal).ToList();
        Assert.Equal(["edited", "kept"], keys);
    }

    [Fact]
    public void A_scope_with_no_rows_left_is_emptied_without_touching_others()
    {
        _texts.Sync(Scope, [Row("a", "en", "UI")]);
        _texts.Sync("other", [Row("a", "en", "Other")]);

        _texts.Sync("other", []);

        Assert.Equal("UI", Assert.Single(Stored()).Text);
        Assert.Empty(_texts.Load("other"));
    }

    [Fact]
    public void The_compiled_translations_become_the_same_catalog_when_read_back()
    {
        var compiled = LanguageCatalog.EmbeddedRows();
        var languages = LanguageCatalog.LanguagesFrom(compiled);

        Assert.Equal(LanguageCatalog.BuiltIn.Select(l => l.Code), languages.Select(l => l.Code));
        Assert.Equal(LanguageCatalog.English.Strings, languages[0].Strings);
        Assert.Equal(LanguageCatalog.Keys.Count, compiled.Count(r => r.Lang == "en"));
    }

    [Fact]
    public void Every_built_in_prompt_has_a_name_and_text()
    {
        Assert.Equal(10, AiPrompts.Defaults.Count);
        Assert.All(AiPrompts.Defaults, p => Assert.False(string.IsNullOrWhiteSpace(p.Value)));
        Assert.Equal(AiPrompts.Defaults.Count, AiPrompts.DefaultRows().Count);
    }

    [Fact]
    public void Without_stored_prompts_the_built_in_text_is_sent()
    {
        Assert.Equal(AiAssistant.SystemPrompt, AiPrompts.Text(AiPrompts.Cluster));
    }

    /// <summary>Changes a row's text the way a person would in the database, leaving its fingerprint alone.</summary>
    private void WriteRawText(string scope, string key, string lang, string text)
    {
        using var connection = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={Path.Combine(_folder, "alyce.db")}");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE text_resource SET text = $text WHERE scope = $scope AND key = $key AND lang = $lang";
        command.Parameters.AddWithValue("$text", text);
        command.Parameters.AddWithValue("$scope", scope);
        command.Parameters.AddWithValue("$key", key);
        command.Parameters.AddWithValue("$lang", lang);
        command.ExecuteNonQuery();
    }
}
