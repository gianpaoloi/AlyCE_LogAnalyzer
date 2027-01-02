using System.Text.Json;
using LogAnalyzer.Services.Analysis;
using Xunit;

namespace LogAnalyzer.Tests;

public class ReportTemplateTests
{
    [Fact]
    public void RoundTripKeepsTheTemplate()
    {
        var template = new ReportTemplate
        {
            Name = "Release check",
            Title = "Release check",
            Sections = [ReportSections.Summary, ReportSections.Problems],
            MaxProblems = 7,
            MaxSamples = 9,
        };

        var parsed = ReportTemplateSettings.Parse(JsonSerializer.Serialize(new[] { template }));

        var only = Assert.Single(parsed);
        Assert.Equal("Release check", only.Name);
        Assert.Equal("Release check", only.Title);
        Assert.Equal(new[] { ReportSections.Summary, ReportSections.Problems }, only.Sections);
        Assert.Equal(7, only.MaxProblems);
        Assert.Equal(9, only.MaxSamples);
    }

    [Fact]
    public void UnknownSectionsAreDroppedAndTheRestFollowReportOrder()
    {
        var template = new ReportTemplate
        {
            Name = "Mixed",
            Sections = ["samples", "script", "summary", "summary", "answer"],
        };

        var clean = ReportTemplateSettings.Sanitize([template]).Single();

        // Report order, not the order they were written in; duplicates and unknown codes are gone.
        Assert.Equal(new[] { ReportSections.Summary, ReportSections.Samples, ReportSections.Answer }, clean.Sections);
    }

    [Fact]
    public void LimitsAreClampedIntoTheirRange()
    {
        var clean = ReportTemplateSettings.Sanitize([
            new ReportTemplate { Name = "Low", MaxProblems = -5, MaxSamples = -1 },
            new ReportTemplate { Name = "High", MaxProblems = 100_000, MaxSamples = 100_000 },
        ]);

        var low = clean.Single(t => t.Name == "Low");
        Assert.Equal(0, low.MaxProblems);
        Assert.Equal(0, low.MaxSamples);

        var high = clean.Single(t => t.Name == "High");
        Assert.Equal(ReportTemplateSettings.MaxLimit, high.MaxProblems);
        Assert.Equal(ReportTemplateSettings.MaxLimit, high.MaxSamples);
    }

    [Fact]
    public void NamesAreTrimmedUniqueAndNonEmpty()
    {
        var clean = ReportTemplateSettings.Sanitize([
            new ReportTemplate { Name = "  Daily  ", Sections = [ReportSections.Summary] },
            new ReportTemplate { Name = "daily", Sections = [ReportSections.Levels] },
            new ReportTemplate { Name = "   " },
            null,
        ]);

        var only = Assert.Single(clean);
        Assert.Equal("Daily", only.Name);
        // The first one wins, so the second entry does not overwrite it.
        Assert.Equal(new[] { ReportSections.Summary }, only.Sections);
    }

    [Fact]
    public void LongNamesAndTitlesAreCut()
    {
        var longName = new string('n', ReportTemplateSettings.MaxNameLength + 30);
        var longTitle = new string('t', ReportTemplateSettings.MaxTitleLength + 30);

        var clean = Assert.Single(ReportTemplateSettings.Sanitize([new ReportTemplate { Name = longName, Title = longTitle }]));

        Assert.Equal(ReportTemplateSettings.MaxNameLength, clean.Name.Length);
        Assert.Equal(ReportTemplateSettings.MaxTitleLength, clean.Title.Length);
    }

    [Fact]
    public void BrokenEntriesDoNotLoseTheOthers()
    {
        const string json = """
            [
              { "Name": "Good", "Sections": ["summary"], "MaxProblems": 3 },
              { "Name": "Broken", "Sections": "not-a-list" },
              { "Name": "Also good", "Sections": ["levels"] }
            ]
            """;

        var parsed = ReportTemplateSettings.Parse(json);

        Assert.Equal(new[] { "Also good", "Good" }, parsed.Select(t => t.Name).ToArray());
    }

    [Fact]
    public void WrongJsonShapeGivesNoTemplates()
    {
        Assert.Empty(ReportTemplateSettings.Parse("{\"not\":\"an array\"}"));
        Assert.Empty(ReportTemplateSettings.Parse("this is not json"));
    }

    [Fact]
    public void StandardTemplateHasTheDefaultSectionsAndNoAnswer()
    {
        var standard = ReportTemplate.Standard;

        Assert.Equal("Standard", standard.Name);
        Assert.DoesNotContain(ReportSections.Answer, standard.Sections);
        Assert.Contains(ReportSections.Summary, standard.Sections);
        Assert.Equal(ReportTemplate.DefaultMaxProblems, standard.MaxProblems);
    }
}
