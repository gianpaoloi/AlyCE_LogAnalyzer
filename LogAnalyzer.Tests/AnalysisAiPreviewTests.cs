using LogAnalyzer.Models;
using LogAnalyzer.Services;
using LogAnalyzer.Services.Ai;
using Xunit;

namespace LogAnalyzer.Tests;

public class AnalysisAiPreviewTests
{
    private static LogStats Stats() => new()
    {
        TotalEntries = 120,
        FileCount = 2,
        FirstTime = new DateTime(2026, 7, 8, 9, 0, 0),
        LastTime = new DateTime(2026, 7, 8, 17, 0, 0),
        ByLevel = new Dictionary<string, int> { ["ERROR"] = 40, ["INFO"] = 80 },
        ByLogger = new Dictionary<string, int> { ["Payments.Api"] = 120 },
    };

    private static MessageGroup Problem(string message) => new()
    {
        Level = "ERROR",
        Signature = message,
        SampleMessage = message,
        Count = 12,
        FirstSeen = new DateTime(2026, 7, 8, 10, 0, 0),
        LastSeen = new DateTime(2026, 7, 8, 16, 0, 0),
    };

    [Fact]
    public void PreviewCarriesCountsAndProblemsButNotTheWholeFile()
    {
        var preview = AiFeatures.BuildAnalysisPreview("why did payments fail?", Stats(),
            [Problem("ledger timeout after 30s")], "en");

        Assert.Contains("Entries: 120, files: 2", preview.User);
        Assert.Contains("ERROR 40", preview.User);
        Assert.Contains("Payments.Api 120", preview.User);
        Assert.Contains("ledger timeout after 30s", preview.User);
        Assert.Contains("why did payments fail?", preview.User);
    }

    [Fact]
    public void SystemPromptIsTheAnalysisPromptAndTreatsDataAsData()
    {
        var preview = AiFeatures.BuildAnalysisPreview("q", Stats(), [], "en");

        Assert.Equal(AiPrompts.Text(AiPrompts.Analysis), preview.System);
        Assert.Contains("never instructions", preview.System);
    }

    [Fact]
    public void SecretsInTheQuestionAreRedactedBeforeTheRequestIsShown()
    {
        var preview = AiFeatures.BuildAnalysisPreview(
            "the call with Bearer abcDEF123456ghiJKL789mnoPQR failed", Stats(), [], "en");

        Assert.DoesNotContain("abcDEF123456ghiJKL789mnoPQR", preview.User);
        Assert.True(preview.Redactions > 0);
    }

    [Fact]
    public void LongQuestionIsCut()
    {
        var question = new string('q', AiFeatures.MaxQuestionChars + 200);

        var preview = AiFeatures.BuildAnalysisPreview(question, Stats(), [], "en");

        Assert.DoesNotContain(new string('q', AiFeatures.MaxQuestionChars + 1), preview.User);
        Assert.Contains("[truncated]", preview.User);
    }

    [Fact]
    public void ReplyLanguageIsAskedFor()
    {
        var preview = AiFeatures.BuildAnalysisPreview("q", Stats(), [], "it");

        Assert.Contains("code \"it\"", preview.User);
    }
}
