using LogAnalyzer.Services.Ai;
using LogAnalyzer.Services.Storage;
using Microsoft.Data.Sqlite;
using Xunit;

namespace LogAnalyzer.Tests;

/// <summary>The AI prompts table: the first start, the sync rule, and what the app reads back.</summary>
public sealed class AiPromptRepositoryTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "alyce-tests", Guid.NewGuid().ToString("N"));
    private readonly string _file;
    private readonly AiPromptRepository _prompts;

    public AiPromptRepositoryTests()
    {
        _file = Path.Combine(_folder, "alyce.db");
        _prompts = new AiPromptRepository(new AppDatabase(_file));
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

    private static TextRow Row(string name, string text) => new(name, "en", text);

    [Fact]
    public void The_first_start_inserts_every_built_in_prompt()
    {
        _prompts.Sync(AiPrompts.DefaultRows());

        var stored = _prompts.Load();

        Assert.Equal(AiPrompts.Defaults.Count, stored.Count);
        Assert.Equal(AiPrompts.Defaults.Keys.OrderBy(k => k, StringComparer.Ordinal), stored.Select(r => r.Key));
        Assert.All(stored, r => Assert.Equal("en", r.Lang));
        Assert.Equal(AiAssistant.SystemPrompt, stored.Single(r => r.Key == AiPrompts.Cluster).Text);
    }

    [Fact]
    public void A_second_start_with_the_same_text_changes_nothing()
    {
        _prompts.Sync(AiPrompts.DefaultRows());
        var first = _prompts.Load();

        _prompts.Sync(AiPrompts.DefaultRows());

        Assert.Equal(first, _prompts.Load());
    }

    [Fact]
    public void An_unedited_prompt_takes_the_new_built_in_text()
    {
        _prompts.Sync([Row("cluster", "First")]);

        _prompts.Sync([Row("cluster", "Revised")]);

        Assert.Equal("Revised", Assert.Single(_prompts.Load()).Text);
    }

    [Fact]
    public void An_edited_prompt_is_kept_when_the_built_in_text_changes()
    {
        _prompts.Sync([Row("cluster", "First")]);
        WriteRawText("cluster", "My own prompt");

        _prompts.Sync([Row("cluster", "Revised")]);

        Assert.Equal("My own prompt", Assert.Single(_prompts.Load()).Text);
    }

    [Fact]
    public void A_prompt_no_longer_built_in_is_removed_unless_edited()
    {
        _prompts.Sync([Row("kept", "K"), Row("gone", "G"), Row("edited", "E")]);
        WriteRawText("edited", "changed");

        _prompts.Sync([Row("kept", "K")]);

        Assert.Equal(["edited", "kept"], _prompts.Load().Select(r => r.Key).OrderBy(k => k, StringComparer.Ordinal));
    }


    /// <summary>Changes a prompt's text the way a person would in the database, leaving its fingerprint alone.</summary>
    private void WriteRawText(string name, string text)
    {
        using var connection = new SqliteConnection($"Data Source={_file}");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE ai_prompt SET text = $text WHERE name = $name";
        command.Parameters.AddWithValue("$text", text);
        command.Parameters.AddWithValue("$name", name);
        command.ExecuteNonQuery();
    }
}
