using System.Text.Json;
using LogAnalyzer.Services.Analysis;
using LogAnalyzer.Services.Storage;
using Xunit;

namespace LogAnalyzer.Tests;

public class HtmlTemplateTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "alyce-html-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    private static AnalysisDocument Document(string title = "Report", string? warning = "Sample warning") => new(
        "en", title, "file.log · 3 entries", warning,
        [new ReportSection("Summary", [new ReportKeyValues([("Entries", "3")])])],
        "Footer", 0);

    private const string Valid = "<!DOCTYPE html><html><head><title>{{title}}</title></head><body>{{body}}</body></html>";

    private static HtmlTemplateStore NewStore(string folder)
    {
        Directory.CreateDirectory(folder);
        return new HtmlTemplateStore(new AppDatabase(Path.Combine(folder, "alyce.db")));
    }

    // ---- the rules

    [Fact]
    public void TheBuiltInTemplatesPassTheRules()
    {
        foreach (var id in HtmlTemplates.BuiltInIds)
            Assert.Empty(HtmlTemplates.Validate(HtmlTemplates.BuiltInHtml(id)));
    }

    [Theory]
    [InlineData("", "empty")]
    [InlineData("<html><body>{{body}}</body></html>", "noHead")]
    [InlineData("<html><head></head><body>text</body></html>", "noBody")]
    [InlineData("<head></head>{{body}}<script>alert(1)</script>", "script")]
    [InlineData("<head></head>{{body}}<img src=x onerror=alert(1)>", "handler")]
    [InlineData("<head></head>{{body}}<iframe src=x></iframe>", "element")]
    [InlineData("<head><link rel=stylesheet href=x.css></head>{{body}}", "element")]
    [InlineData("<head><meta http-equiv=refresh content=0></head>{{body}}", "element")]
    [InlineData("<head></head>{{body}}<form action=x></form>", "element")]
    [InlineData("<head></head>{{body}}<a href=\"javascript:alert(1)\">x</a>", "scheme")]
    [InlineData("<head></head>{{body}}<img src=\"https://example.com/x.png\">", "external")]
    [InlineData("<head></head>{{body}}<img src=\"//example.com/x.png\">", "external")]
    [InlineData("<head><style>body{background:url(x.png)}</style></head>{{body}}", "css")]
    [InlineData("<head><style>@import 'x.css';</style></head>{{body}}", "css")]
    [InlineData("<head></head>{{body}}{{secret}}", "placeholder")]
    [InlineData("<head></head>{{Body}}", "placeholder")]
    public void TheRulesRefuseWhatTheyMustRefuse(string html, string code)
    {
        Assert.Contains(HtmlTemplates.Validate(html), issue => issue.Code == code);
    }

    [Fact]
    public void ATemplateWithItsOwnStyleAndPlaceholdersIsAccepted()
    {
        var html = "<!DOCTYPE html><html lang=\"{{lang}}\"><head><title>{{title}}</title><style>body{color:#000}</style></head>" +
                   "<body><h1>{{title}}</h1><p>{{meta}}</p>{{warning}}<main>{{body}}</main><p>{{footer}}</p></body></html>";
        Assert.Empty(HtmlTemplates.Validate(html));
    }

    [Fact]
    public void TooLongATemplateIsRefused()
    {
        var html = "<head></head>{{body}}" + new string('x', HtmlTemplates.MaxHtmlLength);
        Assert.Contains(HtmlTemplates.Validate(html), issue => issue.Code == "tooLong");
    }

    // ---- rendering

    [Fact]
    public void TheSecurityHeaderIsAddedOnceAfterTheTemplatesHead()
    {
        var html = AnalysisReportRenderers.ToHtml(Document(), Valid);

        Assert.StartsWith("<!DOCTYPE html>", html);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(html, "Content-Security-Policy"));
        Assert.Contains("<head><meta charset=\"utf-8\"><meta http-equiv=\"Content-Security-Policy\" content=\"default-src 'none'; style-src 'unsafe-inline'\">", html);
    }

    [Fact]
    public void EveryBuiltInPageCarriesTheHeaderAndNoScript()
    {
        foreach (var id in HtmlTemplates.BuiltInIds)
        {
            var html = AnalysisReportRenderers.ToHtml(Document(), HtmlTemplates.BuiltInHtml(id));
            Assert.Contains("Content-Security-Policy", html);
            Assert.DoesNotContain("<script", html, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void ThePlaceholdersAreFilledAndTheValuesEscaped()
    {
        var html = AnalysisReportRenderers.ToHtml(Document(title: "<b>x</b>"), HtmlTemplates.BuiltInHtml(HtmlTemplates.Standard));

        Assert.Contains("&lt;b&gt;x&lt;/b&gt;", html);
        Assert.DoesNotContain("<b>x</b>", html);
        Assert.DoesNotContain("{{", html);
    }

    [Fact]
    public void AValueThatLooksLikeAPlaceholderIsPrintedAsWrittenAndNotFilledAgain()
    {
        var html = AnalysisReportRenderers.ToHtml(Document(title: "{{body}}"), HtmlTemplates.BuiltInHtml(HtmlTemplates.Standard));

        Assert.Contains("<h1>{{body}}</h1>", html);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(html, "<section>"));
    }

    [Fact]
    public void TheWarningAppearsOnlyWhenThereIsOne()
    {
        var template = HtmlTemplates.BuiltInHtml(HtmlTemplates.Standard);
        Assert.Contains("<p class=\"warn\">Sample warning</p>", AnalysisReportRenderers.ToHtml(Document(), template));
        Assert.DoesNotContain("class=\"warn\"", AnalysisReportRenderers.ToHtml(Document(warning: null), template));
    }

    [Fact]
    public void TheSectionsGoWhereTheTemplatePutsTheBodyPlaceholder()
    {
        var html = AnalysisReportRenderers.ToHtml(Document(), "<head></head><body><main>{{body}}</main></body>");
        Assert.Contains("<main><section><h2>Summary</h2>", html);
    }

    [Fact]
    public void ThePrintAndCompactPagesKeepTheirStyles()
    {
        Assert.Contains("@page{margin:1.5cm}", AnalysisReportRenderers.ToHtml(Document(), HtmlTemplates.BuiltInHtml(HtmlTemplates.Print)));
        Assert.Contains("table{font-size:.8rem}", AnalysisReportRenderers.ToHtml(Document(), HtmlTemplates.BuiltInHtml(HtmlTemplates.Compact)));
        Assert.DoesNotContain("@page", AnalysisReportRenderers.ToHtml(Document(), HtmlTemplates.BuiltInHtml(HtmlTemplates.Standard)));
    }

    [Fact]
    public void ADefaultIsUsedWhenNoTemplateIsGiven()
    {
        Assert.Equal(AnalysisReportRenderers.ToHtml(Document(), HtmlTemplates.BuiltInHtml(HtmlTemplates.Standard)),
            AnalysisReportRenderers.ToHtml(Document()));
    }

    // ---- the store

    [Fact]
    public void TheBuiltInTemplatesComeFirstAndTheUnknownCodeGivesStandard()
    {
        var store = NewStore(_folder);

        Assert.Equal(HtmlTemplates.BuiltInIds, store.All.Select(t => t.Id).ToList());
        Assert.Equal(HtmlTemplates.Standard, store.Get("neon").Id);
        Assert.Equal(HtmlTemplates.Standard, store.Get(null).Id);
        Assert.Equal(HtmlTemplates.Print, store.Get(" PRINT ").Id);
    }

    [Fact]
    public void EditingABuiltInTemplateReplacesItAndRestoringPutsTheDefaultBack()
    {
        var store = NewStore(_folder);
        var edited = HtmlTemplates.BuiltInHtml(HtmlTemplates.Print).Replace("</head>", "<style>h1{color:red}</style></head>");

        var result = store.Save("Print", "ignored name", edited);

        Assert.Equal(HtmlTemplateSaveStatus.Saved, result.Status);
        Assert.True(store.Get("print").Customised);
        Assert.Equal(edited, store.Get("print").Html);

        Assert.True(store.Restore("print"));
        Assert.False(store.Get("print").Customised);
        Assert.Equal(HtmlTemplates.BuiltInHtml(HtmlTemplates.Print), store.Get("print").Html);
        Assert.False(store.Restore("print"));
    }

    [Fact]
    public void SavingTheDefaultPageOfABuiltInTemplateKeepsNoEdit()
    {
        var store = NewStore(_folder);
        store.Save(HtmlTemplates.Compact, "", HtmlTemplates.BuiltInHtml(HtmlTemplates.Compact).Replace("</body>", "</body>\n"));
        Assert.True(store.Get("compact").Customised);

        store.Save(HtmlTemplates.Compact, "", HtmlTemplates.BuiltInHtml(HtmlTemplates.Compact));

        Assert.False(store.Get("compact").Customised);
    }

    [Fact]
    public void AnInvalidTemplateIsNotSavedAndTheIssuesAreReturned()
    {
        var store = NewStore(_folder);

        var result = store.Save(null, "Bad", "<html><head></head><body><script>x</script></body></html>");

        Assert.Equal(HtmlTemplateSaveStatus.Invalid, result.Status);
        Assert.Contains(result.Issues!, i => i.Code == "noBody");
        Assert.Contains(result.Issues!, i => i.Code == "script");
        Assert.DoesNotContain(store.All, t => t.Name == "Bad");
    }

    [Fact]
    public void OwnTemplatesNeedAUniqueNameAndCanBeRenamedAndDeleted()
    {
        var store = NewStore(_folder);

        Assert.Equal(HtmlTemplateSaveStatus.NameRequired, store.Save(null, "   ", Valid).Status);

        var created = store.Save(null, "Board", Valid).Template!;
        Assert.StartsWith("custom-", created.Id);
        Assert.Equal(HtmlTemplateSaveStatus.NameTaken, store.Save(null, "board", Valid).Status);

        var renamed = store.Save(created.Id, "Board v2", Valid.Replace("<body>", "<body><p>v2</p>"));
        Assert.Equal(created.Id, renamed.Template!.Id);
        Assert.Equal("Board v2", store.Get(created.Id).Name);

        Assert.False(store.Delete(HtmlTemplates.Print));
        Assert.True(store.Delete(created.Id));
        Assert.DoesNotContain(store.All, t => t.Id == created.Id);
    }

    [Fact]
    public void TheTemplatesSurviveARestart()
    {
        Directory.CreateDirectory(_folder);
        var dbPath = Path.Combine(_folder, "alyce.db");
        var first = new HtmlTemplateStore(new AppDatabase(dbPath));
        var id = first.Save(null, "Kept", Valid).Template!.Id;
        first.Save(HtmlTemplates.Print, "", Valid);

        var afterRestart = new HtmlTemplateStore(new AppDatabase(dbPath));

        Assert.Equal("Kept", afterRestart.Get(id).Name);
        Assert.True(afterRestart.Get("print").Customised);
    }

    [Fact]
    public void AStoredEntryThatNoLongerPassesTheRulesIsDroppedAndTheOthersKept()
    {
        var json = JsonSerializer.Serialize(new[]
        {
            new { Id = "print", Name = "", Html = "<html><body>no head</body></html>" },
            new { Id = "custom-aaaaaaaa", Name = "Ok", Html = Valid },
        });

        var kept = HtmlTemplateStore.Parse(json);

        Assert.Equal(new[] { "custom-aaaaaaaa" }, kept.Select(t => t.Id));
    }
}
