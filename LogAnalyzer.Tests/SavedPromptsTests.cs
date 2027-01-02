using System.Text.Json;
using LogAnalyzer.Services.Analysis;
using LogAnalyzer.Services.Storage;
using Xunit;

namespace LogAnalyzer.Tests;

public class SavedPromptsTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "alyce-saved-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    [Fact]
    public void NothingIsStoredUntilTheUserSavesIt()
    {
        var prompts = new SavedPrompts();

        Assert.Empty(prompts.Current);
        Assert.Equal(SaveStatus.Saved, prompts.Save("why did payments fail", null).Status);
        Assert.Single(prompts.Current);
    }

    [Fact]
    public void BlankTitleFallsBackToTheStartOfTheText()
    {
        var prompts = new SavedPrompts();

        var result = prompts.Save("why did payments fail", "   ");

        Assert.Equal("why did payments fail", result.Prompt!.Title);
    }

    [Fact]
    public void LongTextGivesAShortenedSuggestedTitle()
    {
        var title = SavedPrompts.SuggestTitle(new string('a', 200));

        Assert.Equal(SavedPrompts.DefaultTitleChars + 3, title.Length);
        Assert.EndsWith("...", title);
    }

    [Fact]
    public void SuggestedTitleJoinsLinesSoItStaysOnOneLine()
    {
        Assert.Equal("first line second line", SavedPrompts.SuggestTitle("first line\r\nsecond line\n"));
    }

    [Fact]
    public void CustomTitleIsKeptTrimmedAndCapped()
    {
        var prompts = new SavedPrompts();

        var result = prompts.Save("question", "  Payments   errors\tweekly  ");
        Assert.Equal("Payments errors weekly", result.Prompt!.Title);

        var longer = prompts.Save("another", new string('t', 500));
        Assert.Equal(SavedPrompts.MaxTitleChars, longer.Prompt!.Title.Length);
    }

    [Fact]
    public void NewestSavedPromptComesFirst()
    {
        var prompts = new SavedPrompts();

        prompts.Save("first", "one");
        prompts.Save("second", "two");

        Assert.Equal(new[] { "two", "one" }, prompts.Current.Select(p => p.Title));
    }

    [Fact]
    public void SavingTheSameTextAgainUpdatesTheTitleAndKeepsOneEntry()
    {
        var prompts = new SavedPrompts();
        var first = prompts.Save("why did payments fail", "old title").Prompt!;
        prompts.Save("another one", null);

        var result = prompts.Save("  WHY did payments fail ", "new title");

        Assert.Equal(SaveStatus.Updated, result.Status);
        Assert.Equal(2, prompts.Current.Count);
        Assert.Equal(first.Id, prompts.Current[0].Id);
        Assert.Equal("new title", prompts.Current[0].Title);
    }

    [Fact]
    public void EmptyTextIsNotStored()
    {
        var prompts = new SavedPrompts();

        Assert.Equal(SaveStatus.Empty, prompts.Save("", "title").Status);
        Assert.Equal(SaveStatus.Empty, prompts.Save("   \n  ", null).Status);
        Assert.Empty(prompts.Current);
    }

    [Fact]
    public void FiftySavedPromptsIsTheLimit()
    {
        var prompts = new SavedPrompts();
        for (var i = 0; i < SavedPrompts.MaxEntries; i++)
            prompts.Save("question " + i, null);

        var result = prompts.Save("one more", null);

        Assert.Equal(SaveStatus.Full, result.Status);
        Assert.Equal(SavedPrompts.MaxEntries, prompts.Current.Count);
        Assert.DoesNotContain(prompts.Current, p => p.Text == "one more");
    }

    [Fact]
    public void LongTextIsCutToTheLimit()
    {
        var prompts = new SavedPrompts();

        var result = prompts.Save(new string('q', SavedPrompts.MaxPromptChars + 200), null);

        Assert.Equal(SavedPrompts.MaxPromptChars, result.Prompt!.Text.Length);
    }

    [Fact]
    public void RemoveDeletesOnlyTheChosenPrompt()
    {
        var prompts = new SavedPrompts();
        var keep = prompts.Save("keep me", null).Prompt!;
        var drop = prompts.Save("drop me", null).Prompt!;

        var list = prompts.Remove(drop.Id);

        Assert.Single(list);
        Assert.Equal(keep.Id, list[0].Id);
        Assert.Single(prompts.Remove("no such id"));
    }

    [Fact]
    public void StoredJsonRoundTripsIdsTitlesAndOrder()
    {
        var json = JsonSerializer.Serialize(new[]
        {
            new { id = "a1", title = "Payments", text = "why did payments fail" },
            new { id = "b2", title = "Timeouts", text = "timeouts last hour" },
        });

        var list = SavedPrompts.Parse(json);

        Assert.Equal(new[] { "a1", "b2" }, list.Select(p => p.Id));
        Assert.Equal(new[] { "Payments", "Timeouts" }, list.Select(p => p.Title));
        Assert.Equal("timeouts last hour", list[1].Text);
    }

    [Fact]
    public void BrokenEntriesAreDroppedWithoutLosingTheOthers()
    {
        var list = SavedPrompts.Parse("""[ "just text", { "id": "ok", "title": "Good", "text": "valid" }, { "title": "no text" }, 42 ]""");

        Assert.Single(list);
        Assert.Equal("valid", list[0].Text);
    }

    [Fact]
    public void MissingTitleAndDuplicateIdsAreRepaired()
    {
        var clean = SavedPrompts.Sanitize(
        [
            new SavedPrompt("same", "", "first text"),
            new SavedPrompt("same", "second", "second text"),
            new SavedPrompt("", "third", "third text"),
        ]);

        Assert.Equal(3, clean.Count);
        Assert.Equal("first text", clean[0].Title);
        Assert.NotEqual(clean[0].Id, clean[1].Id);
        Assert.False(string.IsNullOrEmpty(clean[2].Id));
    }

    [Fact]
    public void WrongShapeGivesAnEmptyList()
    {
        Assert.Empty(SavedPrompts.Parse("{\"id\":\"x\"}"));
        Assert.Empty(SavedPrompts.Parse("not json at all"));
    }

    [Fact]
    public void SanitizeRemovesRepeatedTextIgnoringCaseAndSpaces()
    {
        var clean = SavedPrompts.Sanitize(
        [
            new SavedPrompt("1", "A", "Same"),
            new SavedPrompt("2", "B", " same "),
            new SavedPrompt("3", "C", "other"),
            null,
        ]);

        Assert.Equal(new[] { "Same", "other" }, clean.Select(p => p.Text));
    }

    [Fact]
    public void SavedPromptsSurviveARestartAndTheOldUnsavedHistoryIsCleared()
    {
        Directory.CreateDirectory(_folder);
        var dbPath = Path.Combine(_folder, "alyce.db");

        var db = new AppDatabase(dbPath);
        db.SetMeta("analysis.promptHistory", "[\"auto-collected question\"]");
        var first = new SavedPrompts(db);
        first.Save("keep this one", "Kept");
        first.Save("and this one", null);

        var afterRestart = new SavedPrompts(new AppDatabase(dbPath));

        Assert.Equal(new[] { "and this one", "keep this one" }, afterRestart.Current.Select(p => p.Text));
        Assert.Equal("Kept", afterRestart.Current[1].Title);
        Assert.Equal("[]", db.GetMeta("analysis.promptHistory"));
    }
}
