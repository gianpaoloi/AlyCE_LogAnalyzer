using LogAnalyzer.Services.Storage;
using Xunit;

namespace LogAnalyzer.Tests;

/// <summary>The user's languages, READMEs and active choice in the app database, against a real SQLite file.</summary>
public sealed class LanguageRepositoryTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "alyce-tests", Guid.NewGuid().ToString("N"));
    private readonly LanguageRepository _repo;

    public LanguageRepositoryTests()
    {
        _repo = new LanguageRepository(new AppDatabase(Path.Combine(_folder, "alyce.db")));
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

    private static string Language(string code, string name) =>
        $"{{\"Code\":\"{code}\",\"Name\":\"{name}\",\"Strings\":{{}}}}";

    [Fact]
    public void A_language_is_stored_and_replaced_by_its_code_whatever_the_case()
    {
        _repo.Upsert("xx", Language("xx", "First"));
        _repo.Upsert("XX", Language("XX", "Second"));

        var stored = Assert.Single(_repo.LoadCustomJson());
        Assert.Contains("Second", stored);
    }

    [Fact]
    public void Delete_removes_the_language_and_its_readme()
    {
        _repo.Upsert("xx", Language("xx", "X"));
        _repo.SetReadme("xx", "# Readme");

        _repo.Delete("xx");

        Assert.Empty(_repo.LoadCustomJson());
        Assert.Null(_repo.GetReadme("xx"));
    }

    [Fact]
    public void The_readme_can_be_set_read_and_removed()
    {
        Assert.Null(_repo.GetReadme("xx"));

        _repo.SetReadme("xx", "# Hello");
        Assert.Equal("# Hello", _repo.GetReadme("XX"));

        _repo.RemoveReadme("xx");
        Assert.Null(_repo.GetReadme("xx"));
    }

    [Fact]
    public void The_active_language_is_remembered()
    {
        Assert.Null(_repo.GetActiveCode());

        _repo.SetActiveCode("xx");

        Assert.Equal("xx", _repo.GetActiveCode());
    }

    [Fact]
    public void The_legacy_import_copies_once_and_skips_what_does_not_parse()
    {
        Assert.False(_repo.IsLegacyImported());

        _repo.ImportLegacy(
            languagesJson: [Language("xx", "X"), "not json"],
            activeCode: "xx",
            readmes: new Dictionary<string, string> { ["xx"] = "# X", ["zz"] = "# orphan" });

        Assert.True(_repo.IsLegacyImported());
        Assert.Equal("xx", _repo.GetActiveCode());
        Assert.Single(_repo.LoadCustomJson());
        Assert.Equal("# X", _repo.GetReadme("xx"));
        Assert.Null(_repo.GetReadme("zz"));

        // Another window that read the old storage too does not import a second time.
        _repo.ImportLegacy(languagesJson: [Language("yy", "Y")], activeCode: "yy", readmes: new Dictionary<string, string>());

        Assert.Equal("xx", _repo.GetActiveCode());
        Assert.Single(_repo.LoadCustomJson());
    }
}
