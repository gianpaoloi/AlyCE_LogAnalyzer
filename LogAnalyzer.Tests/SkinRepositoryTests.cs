using LogAnalyzer.Services.Storage;
using Xunit;

namespace LogAnalyzer.Tests;

/// <summary>The user's skins and the active skin in the app database, against a real SQLite file.</summary>
public sealed class SkinRepositoryTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "alyce-tests", Guid.NewGuid().ToString("N"));
    private readonly SkinRepository _repo;

    public SkinRepositoryTests()
    {
        _repo = new SkinRepository(new AppDatabase(Path.Combine(_folder, "alyce.db")));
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

    private static string Skin(string name) => $"{{\"Name\":\"{name}\",\"Description\":\"d\",\"Variables\":{{}}}}";

    [Fact]
    public void A_skin_is_stored_and_replaced_by_its_name_whatever_the_case()
    {
        _repo.Upsert("Night", Skin("Night"));
        _repo.Upsert("NIGHT", Skin("NIGHT"));

        var stored = Assert.Single(_repo.LoadCustomJson());
        Assert.Contains("NIGHT", stored);
    }

    [Fact]
    public void Delete_removes_the_skin_whatever_the_case()
    {
        _repo.Upsert("Night", Skin("Night"));

        _repo.Delete("night");

        Assert.Empty(_repo.LoadCustomJson());
    }

    [Fact]
    public void The_active_skin_is_remembered()
    {
        Assert.Null(_repo.GetActiveName());

        _repo.SetActiveName("Night");

        Assert.Equal("Night", _repo.GetActiveName());
    }

    [Fact]
    public void The_legacy_import_copies_once_and_skips_what_does_not_parse()
    {
        Assert.False(_repo.IsLegacyImported());

        _repo.ImportLegacy([Skin("Night"), "not json"], "Night");

        Assert.True(_repo.IsLegacyImported());
        Assert.Equal("Night", _repo.GetActiveName());
        Assert.Single(_repo.LoadCustomJson());

        // Another window that read the old storage too does not import a second time.
        _repo.ImportLegacy([Skin("Day")], "Day");

        Assert.Equal("Night", _repo.GetActiveName());
        Assert.Single(_repo.LoadCustomJson());
    }
}
