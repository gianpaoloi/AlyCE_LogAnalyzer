using System.IO.Compression;
using LogAnalyzer.Services;
using LogAnalyzer.Services.Ai;
using LogAnalyzer.Services.Storage;
using Xunit;

namespace LogAnalyzer.Tests;

/// <summary>The AI records in the app database, tested against a real SQLite file in a temporary folder.</summary>
public sealed class AiDataRepositoryTests : IDisposable
{
    private static readonly DateTime Now = new(2026, 12, 15, 10, 0, 0, DateTimeKind.Utc);

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "alyce-tests", Guid.NewGuid().ToString("N"));
    private readonly AppDatabase _db;
    private readonly AiDataRepository _repo;

    public AiDataRepositoryTests()
    {
        _db = new AppDatabase(Path.Combine(_folder, "alyce.db"));
        _repo = new AiDataRepository(_db);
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

    /// <summary>Protects a key by reversing it: enough for the round trip, with no real encryption in tests.</summary>
    private sealed class ReversingProtector : ISecretProtector
    {
        public string Protect(string plainText) => new(plainText.Reverse().ToArray());
        public string? Unprotect(string protectedText) => new(protectedText.Reverse().ToArray());
    }

    private static string Provider(string id, string name, string key = "") =>
        AiSettingsCodec.Seal(new AiProviderConfig(id, name,
            new AiSettings(AiProviderKind.Gateway, "http://localhost:4000", "model", key.Length == 0 ? null : key)),
            new ReversingProtector())!;

    [Fact]
    public void Providers_are_kept_in_order_and_replaced_as_a_whole()
    {
        _repo.ReplaceProviders([("a", Provider("a", "A")), ("b", Provider("b", "B"))]);

        Assert.Equal(["a", "b"], _repo.LoadProviders().Select(AiSettingsCodec.IdOf));

        _repo.ReplaceProviders([("b", Provider("b", "B"))]);

        Assert.Equal(["b"], _repo.LoadProviders().Select(AiSettingsCodec.IdOf));
    }

    [Fact]
    public void The_active_provider_can_be_chosen_and_cleared()
    {
        Assert.Null(_repo.GetActiveId());

        _repo.SetActiveId("b");
        Assert.Equal("b", _repo.GetActiveId());

        _repo.SetActiveId(null);
        Assert.Null(_repo.GetActiveId());
    }

    [Fact]
    public void An_answer_updates_the_totals_and_adds_one_log_entry()
    {
        _repo.RecordAnswer("p1", new AiResponse("ok", 100, 20, "haiku", 850), Now);
        _repo.RecordAnswer("p1", new AiResponse("ok", null, null, "haiku", 400), Now.AddMinutes(5));

        var total = Assert.Single(_repo.LoadTotals());
        Assert.Equal("p1", total.Id);
        Assert.Equal(2, total.Usage.Requests);
        Assert.Equal(1, total.Usage.ReportedRequests);
        Assert.Equal(100, total.Usage.InputTokens);
        Assert.Equal(Now.AddMinutes(5), total.Usage.LastUsedUtc);
        Assert.Equal(DateTimeKind.Utc, total.Usage.LastUsedUtc!.Value.Kind);

        var events = _repo.LoadEvents();
        Assert.Equal(2, events.Count);
        Assert.Equal(new AiUsageEvent(Now, "p1", "haiku", 100, 20, 850), events[0]);
        Assert.Equal(new AiUsageEvent(Now.AddMinutes(5), "p1", "haiku", null, null, 400), events[1]);
    }

    [Fact]
    public void Answers_older_than_the_retention_are_dropped_when_a_new_one_is_recorded()
    {
        _repo.RecordAnswer("p1", new AiResponse("ok", 1, 1, "m", 1), Now.AddDays(-400));
        _repo.RecordAnswer("p1", new AiResponse("ok", 1, 1, "m", 1), Now);

        var events = _repo.LoadEvents();

        Assert.Equal(new[] { Now }, events.Select(e => e.AtUtc));
    }

    [Fact]
    public void Only_the_newest_answers_up_to_the_cap_are_kept()
    {
        // Filled directly, in one transaction: recording that many answers one by one would be slow.
        using (var connection = _db.Open())
        using (var tx = connection.BeginTransaction())
        {
            for (var i = 0; i < AiUsageReport.MaxEvents + 3; i++)
            {
                using var insert = connection.CreateCommand();
                insert.Transaction = tx;
                insert.CommandText = "INSERT INTO ai_usage_event (at_utc, provider_id, model, input_tokens, output_tokens, duration_ms) VALUES ($at, 'p1', 'm', 1, 1, 1)";
                insert.Parameters.AddWithValue("$at", Now.AddSeconds(-(AiUsageReport.MaxEvents + 3 - i)).ToString("yyyy-MM-ddTHH:mm:ss.fffffffZ", System.Globalization.CultureInfo.InvariantCulture));
                insert.ExecuteNonQuery();
            }

            tx.Commit();
        }

        _repo.RecordAnswer("p1", new AiResponse("ok", 1, 1, "m", 1), Now);

        var events = _repo.LoadEvents();
        Assert.Equal(AiUsageReport.MaxEvents, events.Count);
        Assert.Equal(Now, events[^1].AtUtc);

        // The four answers beyond the cap went to the archive first.
        var archived = ArchivedLines(Now);
        Assert.Equal(1 + 4, archived.Length);
    }

    [Fact]
    public void Expired_answers_are_written_to_the_archive_before_they_are_deleted()
    {
        _repo.RecordAnswer("p1", new AiResponse("ok", 7, 3, "a,\"b\"", 90), Now.AddDays(-400));
        _repo.RecordAnswer("p1", new AiResponse("ok", 1, 1, "m", 1), Now);

        Assert.Equal(new[] { Now }, _repo.LoadEvents().Select(e => e.AtUtc));

        var csv = ArchivedCsv(Now);
        Assert.StartsWith("at_utc,provider_id,model,input_tokens,output_tokens,duration_ms", csv);
        Assert.Contains("2025-", csv);
        Assert.Contains("\"a,\"\"b\"\"\",7,3,90", csv);
    }

    [Fact]
    public void Answers_stay_in_the_log_when_the_archive_cannot_be_written()
    {
        _repo.RecordAnswer("p1", new AiResponse("ok", 1, 1, "m", 1), Now.AddDays(-400));

        // A file where the archive folder should be: the archive cannot be created.
        Directory.CreateDirectory(_folder);
        File.WriteAllText(Path.Combine(_folder, "archive"), "not a folder");

        _repo.RecordAnswer("p1", new AiResponse("ok", 1, 1, "m", 1), Now);

        Assert.Equal(2, _repo.LoadEvents().Count);
    }

    /// <summary>The text of every CSV entry in the month's archive zip, concatenated.</summary>
    private string ArchivedCsv(DateTime utcDay)
    {
        var path = Path.Combine(_folder, "archive", $"ai-usage-{utcDay:yyyy-MM}.zip");
        using var zip = ZipFile.OpenRead(path);
        var text = "";
        foreach (var entry in zip.Entries)
        {
            using var reader = new StreamReader(entry.Open());
            text += reader.ReadToEnd();
        }

        return text;
    }

    private string[] ArchivedLines(DateTime utcDay) =>
        ArchivedCsv(utcDay).Split("\r\n", StringSplitOptions.RemoveEmptyEntries);

    [Fact]
    public void Reset_clears_only_the_chosen_provider()
    {
        _repo.RecordAnswer("p1", new AiResponse("ok", 1, 1, "m", 1), Now);
        _repo.RecordAnswer("p2", new AiResponse("ok", 2, 2, "m", 2), Now);

        _repo.ResetProvider("p1");

        Assert.Equal(["p2"], _repo.LoadTotals().Select(t => t.Id));
        Assert.Equal(["p2"], _repo.LoadEvents().Select(e => e.ProviderId));
    }

    [Fact]
    public void The_legacy_import_copies_the_data_once_and_sets_the_flag()
    {
        Assert.False(_repo.IsLegacyImported());

        _repo.ImportLegacy(
            providers: [Provider("a", "A")],
            activeId: "a",
            totals: [
                "{\"Id\":\"a\",\"Usage\":{\"Requests\":3,\"ReportedRequests\":2,\"InputTokens\":30,\"OutputTokens\":6,\"LastUsedUtc\":\"2026-12-14T08:00:00Z\"}}",
                "not json",
            ],
            events: [
                "{\"AtUtc\":\"2026-12-14T08:00:00Z\",\"ProviderId\":\"a\",\"Model\":\"m\",\"InputTokens\":10,\"OutputTokens\":2,\"DurationMs\":900}",
            ]);

        Assert.True(_repo.IsLegacyImported());
        Assert.Equal("a", _repo.GetActiveId());
        Assert.Equal(["a"], _repo.LoadProviders().Select(AiSettingsCodec.IdOf));
        var total = Assert.Single(_repo.LoadTotals());
        Assert.Equal(3, total.Usage.Requests);
        Assert.Equal(new DateTime(2026, 12, 14, 8, 0, 0, DateTimeKind.Utc), total.Usage.LastUsedUtc);
        Assert.Equal(new AiUsageEvent(new DateTime(2026, 12, 14, 8, 0, 0, DateTimeKind.Utc), "a", "m", 10, 2, 900),
                     Assert.Single(_repo.LoadEvents()));

        // A second import, from another window that read the old storage too, changes nothing.
        _repo.ImportLegacy(providers: [Provider("z", "Z")], activeId: "z", totals: [], events: []);

        Assert.Equal(["a"], _repo.LoadProviders().Select(AiSettingsCodec.IdOf));
        Assert.Equal("a", _repo.GetActiveId());
    }

    [Fact]
    public void A_provider_saved_before_ids_existed_reads_as_the_default_id()
    {
        const string legacy = "{\"Kind\":\"Gateway\",\"BaseUrl\":\"http://localhost\",\"Model\":\"m\",\"Secret\":\"\",\"Verified\":false}";

        Assert.Equal(AiSettingsStore.LegacyId, AiSettingsCodec.IdOf(legacy));
    }
}
