using LogAnalyzer.Services;
using LogAnalyzer.Services.Storage;
using Xunit;

namespace LogAnalyzer.Tests;

/// <summary>The Grafana presets, sign-in row, link and sections in the app database, against a real SQLite file.</summary>
public sealed class GrafanaRepositoryTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "alyce-tests", Guid.NewGuid().ToString("N"));
    private readonly GrafanaRepository _repo;

    public GrafanaRepositoryTests()
    {
        _repo = new GrafanaRepository(new AppDatabase(Path.Combine(_folder, "alyce.db")));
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

    private static GrafanaPreset Preset(string name, int window = 60) => new(name, "team-a", "payments", "prod", window);

    [Fact]
    public void A_preset_is_stored_and_read_back()
    {
        _repo.UpsertPreset(Preset("Payments"));

        var loaded = Assert.Single(_repo.LoadPresets());
        Assert.Equal(Preset("Payments"), loaded);
    }

    [Fact]
    public void A_preset_with_the_same_name_in_another_case_replaces_the_first()
    {
        _repo.UpsertPreset(Preset("Payments", window: 60));
        _repo.UpsertPreset(Preset("PAYMENTS", window: 15));

        var loaded = Assert.Single(_repo.LoadPresets());
        Assert.Equal(15, loaded.WindowMinutes);
    }

    [Fact]
    public void A_preset_is_deleted_by_name()
    {
        _repo.UpsertPreset(Preset("Payments"));
        _repo.UpsertPreset(Preset("Checkout"));

        _repo.DeletePreset("payments");

        Assert.Equal("Checkout", Assert.Single(_repo.LoadPresets()).Name);
    }

    [Fact]
    public void The_sign_in_is_stored_once_and_replaced()
    {
        Assert.Null(_repo.LoadSignIn());

        _repo.SaveSignIn(new GrafanaSignInRow("https://grafana.example", "loki-uid", UseToken: true, ProtectedToken: "sealed-1"));
        _repo.SaveSignIn(new GrafanaSignInRow("https://grafana.example", "loki-2", UseToken: false, ProtectedToken: null));

        var row = _repo.LoadSignIn();
        Assert.NotNull(row);
        Assert.Equal("loki-2", row!.DatasourceUid);
        Assert.False(row.UseToken);
        Assert.Null(row.ProtectedToken);
    }

    [Fact]
    public void Forgetting_the_sign_in_removes_it()
    {
        _repo.SaveSignIn(new GrafanaSignInRow("https://grafana.example", "loki-uid", true, "sealed"));

        _repo.DeleteSignIn();

        Assert.Null(_repo.LoadSignIn());
    }

    [Fact]
    public void The_last_link_and_the_sections_are_kept()
    {
        Assert.Null(_repo.GetLastLink());
        Assert.Empty(_repo.GetSections());

        _repo.SetLastLink("https://grafana.example/explore?x=1");
        _repo.SetSections(new Dictionary<string, bool> { ["filters"] = true, ["window"] = false });

        Assert.Equal("https://grafana.example/explore?x=1", _repo.GetLastLink());
        var sections = _repo.GetSections();
        Assert.True(sections["filters"]);
        Assert.False(sections["window"]);
    }

    [Fact]
    public void The_legacy_import_copies_everything_once_and_sets_the_flag()
    {
        var presets = new List<GrafanaPreset> { Preset("Payments") };
        var sections = new Dictionary<string, bool> { ["filters"] = true };

        var signInWritten = _repo.ImportLegacy(presets, "https://grafana.example/explore", sections,
            new GrafanaSignInRow("https://grafana.example", "loki-uid", true, "sealed"));

        Assert.True(signInWritten);
        Assert.True(_repo.IsLegacyImported());
        Assert.Equal("Payments", Assert.Single(_repo.LoadPresets()).Name);
        Assert.Equal("https://grafana.example/explore", _repo.GetLastLink());
        Assert.True(_repo.GetSections()["filters"]);
        Assert.Equal("sealed", _repo.LoadSignIn()!.ProtectedToken);

        // A second run, with different old data, changes nothing.
        var again = _repo.ImportLegacy(new List<GrafanaPreset> { Preset("Other") }, null, null, null);
        Assert.False(again);
        Assert.Equal("Payments", Assert.Single(_repo.LoadPresets()).Name);
    }

    [Fact]
    public void The_legacy_import_does_not_overwrite_what_is_already_in_the_database()
    {
        _repo.UpsertPreset(Preset("Payments", window: 15));
        _repo.SaveSignIn(new GrafanaSignInRow("https://new.example", "new-uid", false, null));
        _repo.SetLastLink("https://new.example/link");

        var signInWritten = _repo.ImportLegacy(
            new List<GrafanaPreset> { Preset("Payments", window: 240), Preset("Checkout") },
            "https://old.example/link",
            null,
            new GrafanaSignInRow("https://old.example", "old-uid", true, "old-sealed"));

        Assert.False(signInWritten);
        var presets = _repo.LoadPresets().OrderBy(p => p.Name).ToList();
        Assert.Equal(2, presets.Count);
        Assert.Equal(15, presets.Single(p => p.Name == "Payments").WindowMinutes);
        Assert.Equal("https://new.example", _repo.LoadSignIn()!.BaseUrl);
        Assert.Equal("https://new.example/link", _repo.GetLastLink());
    }
}
