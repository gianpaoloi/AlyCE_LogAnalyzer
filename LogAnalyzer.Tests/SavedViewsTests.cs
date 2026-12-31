using System.Text.Json;
using LogAnalyzer.Services;
using Xunit;

namespace LogAnalyzer.Tests;

public class SavedViewsTests
{
    private static SavedView Sample(string name = "Payments errors") => new()
    {
        Name = name,
        Text = "level:ERROR timeout",
        Message = "timeout",
        Logger = "Payments",
        Levels = ["ERROR", "WARN"],
        Environments = ["prod"],
        Companies = ["ACME"],
        ExcludedLoggers = ["Payments.Health"],
        Rules = [new SavedViewRule { Mode = "exclude", Text = "healthcheck", UseRegex = false }],
        Columns = ["Logger", "Cid"],
        Grouping = "similar",
        GroupSort = "count",
    };

    [Fact]
    public void RoundTripKeepsTheWholeView()
    {
        var json = JsonSerializer.Serialize(new[] { Sample() });

        var parsed = SavedViewsSettings.Parse(json);

        var view = Assert.Single(parsed);
        Assert.Equal("Payments errors", view.Name);
        Assert.Equal("level:ERROR timeout", view.Text);
        Assert.Equal(["ERROR", "WARN"], view.Levels);
        Assert.Equal(["Payments.Health"], view.ExcludedLoggers);
        Assert.Equal("exclude", Assert.Single(view.Rules).Mode);
        Assert.Equal(["Logger", "Cid"], view.Columns);
        Assert.Equal("similar", view.Grouping);
        Assert.Equal("count", view.GroupSort);
    }

    [Fact]
    public void UnknownAndLegacyFieldsAreSanitizedOnLoad()
    {
        // Hand-edited / older / imported value: unknown field, unknown column, invalid
        // grouping and sort, blank and duplicate names, null lists.
        const string json = """
            [
              { "Name": "  Kept  ", "Text": "x", "FutureField": 42,
                "Columns": ["Logger", "Nope", "Logger"], "Grouping": "bogus", "GroupSort": "bogus",
                "Levels": null, "Rules": [ { "Mode": "sideways", "Text": "y" } ] },
              { "Name": "kept", "Text": "duplicate name, dropped" },
              { "Name": "   ", "Text": "blank name, dropped" },
              { "Name": 123 },
              "not an object"
            ]
            """;

        var parsed = SavedViewsSettings.Parse(json);

        var view = Assert.Single(parsed);
        Assert.Equal("Kept", view.Name);
        Assert.Equal(["Logger"], view.Columns);
        Assert.Equal("off", view.Grouping);
        Assert.Equal("first", view.GroupSort);
        Assert.Empty(view.Levels);
        Assert.Equal("include", Assert.Single(view.Rules).Mode);
    }

    [Fact]
    public void SaveRenameDeleteByName()
    {
        var views = new SavedViewsSettings();

        views.Save(Sample("Beta"));
        views.Save(Sample("alpha"));
        views.Save(Sample("BETA") with { Text = "replaced" });

        Assert.Equal(["alpha", "BETA"], views.Current.Select(v => v.Name));
        Assert.Equal("replaced", views.Current[1].Text);

        views.Rename("alpha", "Gamma");
        Assert.Equal(["BETA", "Gamma"], views.Current.Select(v => v.Name));

        views.Delete("beta");
        Assert.Equal(["Gamma"], views.Current.Select(v => v.Name));
    }

    [Fact]
    public void BlankNameIsNotSaved()
    {
        var views = new SavedViewsSettings();
        views.Save(Sample("   "));
        Assert.Empty(views.Current);
    }
}
