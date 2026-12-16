using System.Globalization;
using System.Text.Json;
using LogAnalyzer.Services.Storage;
using Microsoft.Data.Sqlite;

namespace LogAnalyzer.Services.Ai;

/// <summary>
/// The AI records in the app database: the saved providers (as the sealed JSON <see cref="AiSettingsCodec"/> writes,
/// so the keys stay encrypted), which one is active, the usage totals and the log of answers.
/// Every write that touches more than one row is one transaction.
/// </summary>
public sealed class AiDataRepository
{
    /// <summary>The flag in <c>app_meta</c> that says the browser storage of earlier versions was already moved here.</summary>
    public const string LegacyImportedFlag = "ai.legacyImported";

    private const string ActiveKeyName = "activeProvider";

    private readonly AppDatabase _db;
    private readonly AiUsageArchive _archive;

    public AiDataRepository(AppDatabase db)
    {
        _db = db;
        _archive = new AiUsageArchive(Path.Combine(Path.GetDirectoryName(db.Path)!, "archive"));
    }

    // ------------------------------------------------------------ providers

    /// <summary>The saved providers as their stored JSON, in the order they were added.</summary>
    public IReadOnlyList<string> LoadProviders()
    {
        using var connection = _db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT data FROM ai_provider ORDER BY position";
        using var reader = command.ExecuteReader();
        var result = new List<string>();
        while (reader.Read()) result.Add(reader.GetString(0));
        return result;
    }

    /// <summary>Replaces the whole provider list in one transaction, so a failure leaves the old list in place.</summary>
    public void ReplaceProviders(IReadOnlyList<(string Id, string Json)> providers)
    {
        using var connection = _db.Open();
        using var tx = connection.BeginTransaction();
        using (var clear = connection.CreateCommand())
        {
            clear.Transaction = tx;
            clear.CommandText = "DELETE FROM ai_provider";
            clear.ExecuteNonQuery();
        }
        for (var i = 0; i < providers.Count; i++)
        {
            using var insert = connection.CreateCommand();
            insert.Transaction = tx;
            insert.CommandText = "INSERT INTO ai_provider (id, position, data) VALUES ($id, $position, $data)";
            insert.Parameters.AddWithValue("$id", providers[i].Id);
            insert.Parameters.AddWithValue("$position", i);
            insert.Parameters.AddWithValue("$data", providers[i].Json);
            insert.ExecuteNonQuery();
        }
        tx.Commit();
    }

    /// <summary>The id of the active provider, or null when none is chosen.</summary>
    public string? GetActiveId() => ReadSetting(ActiveKeyName);

    /// <summary>Chooses the active provider. Null or empty clears the choice.</summary>
    public void SetActiveId(string? id)
    {
        if (string.IsNullOrEmpty(id))
        {
            using var connection = _db.Open();
            using var delete = connection.CreateCommand();
            delete.CommandText = "DELETE FROM ai_setting WHERE key = $key";
            delete.Parameters.AddWithValue("$key", ActiveKeyName);
            delete.ExecuteNonQuery();
            return;
        }
        using var upsert = _db.Open();
        using var command = upsert.CreateCommand();
        command.CommandText = "INSERT OR REPLACE INTO ai_setting (key, value) VALUES ($key, $value)";
        command.Parameters.AddWithValue("$key", ActiveKeyName);
        command.Parameters.AddWithValue("$value", id);
        command.ExecuteNonQuery();
    }

    private string? ReadSetting(string key)
    {
        using var connection = _db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT value FROM ai_setting WHERE key = $key";
        command.Parameters.AddWithValue("$key", key);
        return command.ExecuteScalar() as string;
    }

    // ------------------------------------------------------------ usage

    /// <summary>The totals of every provider that has answered. Providers that never answered are absent.</summary>
    public IReadOnlyList<AiUsageEntry> LoadTotals()
    {
        using var connection = _db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT provider_id, requests, reported_requests, input_tokens, output_tokens, last_used_utc FROM ai_usage_total";
        using var reader = command.ExecuteReader();
        var result = new List<AiUsageEntry>();
        while (reader.Read())
        {
            var last = reader.IsDBNull(5) ? (DateTime?)null : ParseUtc(reader.GetString(5));
            result.Add(new AiUsageEntry(reader.GetString(0), new AiUsage(
                reader.GetInt32(1), reader.GetInt32(2), reader.GetInt64(3), reader.GetInt64(4), last)));
        }
        return result;
    }

    /// <summary>Every answer still in the log, oldest first.</summary>
    public IReadOnlyList<AiUsageEvent> LoadEvents()
    {
        using var connection = _db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT at_utc, provider_id, model, input_tokens, output_tokens, duration_ms " +
                              "FROM ai_usage_event ORDER BY at_utc, id";
        using var reader = command.ExecuteReader();
        var result = new List<AiUsageEvent>();
        while (reader.Read())
        {
            result.Add(new AiUsageEvent(
                ParseUtc(reader.GetString(0)), reader.GetString(1), reader.GetString(2),
                reader.IsDBNull(3) ? null : reader.GetInt64(3),
                reader.IsDBNull(4) ? null : reader.GetInt64(4),
                reader.IsDBNull(5) ? null : reader.GetInt64(5)));
        }
        return result;
    }

    /// <summary>
    /// Adds one answer to the provider's totals and to the log, then applies the log's retention. One transaction,
    /// so the totals and the log never disagree.
    /// </summary>
    public void RecordAnswer(string providerId, AiResponse response, DateTime nowUtc)
    {
        using var connection = _db.Open();
        using var tx = connection.BeginTransaction();

        var current = ReadTotal(connection, tx, providerId) ?? AiUsage.None;
        var updated = current.Add(response, nowUtc);
        using (var upsert = connection.CreateCommand())
        {
            upsert.Transaction = tx;
            upsert.CommandText = "INSERT OR REPLACE INTO ai_usage_total " +
                                 "(provider_id, requests, reported_requests, input_tokens, output_tokens, last_used_utc) " +
                                 "VALUES ($id, $requests, $reported, $input, $output, $last)";
            upsert.Parameters.AddWithValue("$id", providerId);
            upsert.Parameters.AddWithValue("$requests", updated.Requests);
            upsert.Parameters.AddWithValue("$reported", updated.ReportedRequests);
            upsert.Parameters.AddWithValue("$input", updated.InputTokens);
            upsert.Parameters.AddWithValue("$output", updated.OutputTokens);
            upsert.Parameters.AddWithValue("$last", (object?)FormatUtcOrNull(updated.LastUsedUtc) ?? DBNull.Value);
            upsert.ExecuteNonQuery();
        }

        using (var insert = connection.CreateCommand())
        {
            insert.Transaction = tx;
            insert.CommandText = "INSERT INTO ai_usage_event " +
                                 "(at_utc, provider_id, model, input_tokens, output_tokens, duration_ms) " +
                                 "VALUES ($at, $provider, $model, $input, $output, $duration)";
            insert.Parameters.AddWithValue("$at", FormatUtc(nowUtc));
            insert.Parameters.AddWithValue("$provider", providerId);
            insert.Parameters.AddWithValue("$model", response.Model ?? "");
            insert.Parameters.AddWithValue("$input", (object?)response.InputTokens ?? DBNull.Value);
            insert.Parameters.AddWithValue("$output", (object?)response.OutputTokens ?? DBNull.Value);
            insert.Parameters.AddWithValue("$duration", (object?)response.DurationMs ?? DBNull.Value);
            insert.ExecuteNonQuery();
        }

        // Retention: copy what is about to be dropped to the archive, then drop it. If the archive cannot be written,
        // the answers stay in the log and the next answer tries again.
        var cutoff = FormatUtc(nowUtc - AiUsageReport.Retention);
        var expired = ReadEvents(connection, tx, "WHERE at_utc < $cutoff", ("$cutoff", cutoff));
        if (expired.Count > 0 && TryArchive(expired, nowUtc))
        {
            using var age = connection.CreateCommand();
            age.Transaction = tx;
            age.CommandText = "DELETE FROM ai_usage_event WHERE at_utc < $cutoff";
            age.Parameters.AddWithValue("$cutoff", cutoff);
            age.ExecuteNonQuery();
        }

        const string beyondCap = "WHERE id NOT IN (SELECT id FROM ai_usage_event ORDER BY at_utc DESC, id DESC LIMIT $max)";
        var overflow = ReadEvents(connection, tx, beyondCap, ("$max", AiUsageReport.MaxEvents));
        if (overflow.Count > 0 && TryArchive(overflow, nowUtc))
        {
            using var cap = connection.CreateCommand();
            cap.Transaction = tx;
            cap.CommandText = "DELETE FROM ai_usage_event WHERE id NOT IN " +
                              "(SELECT id FROM ai_usage_event ORDER BY at_utc DESC, id DESC LIMIT $max)";
            cap.Parameters.AddWithValue("$max", AiUsageReport.MaxEvents);
            cap.ExecuteNonQuery();
        }

        tx.Commit();
    }

    /// <summary>The answers matching <paramref name="where"/>, read inside the caller's transaction.</summary>
    private static List<AiUsageEvent> ReadEvents(SqliteConnection connection, SqliteTransaction tx, string where,
                                                 params (string Name, object Value)[] parameters)
    {
        using var command = connection.CreateCommand();
        command.Transaction = tx;
        command.CommandText = "SELECT at_utc, provider_id, model, input_tokens, output_tokens, duration_ms " +
                              "FROM ai_usage_event " + where + " ORDER BY at_utc, id";
        foreach (var (name, value) in parameters) command.Parameters.AddWithValue(name, value);

        using var reader = command.ExecuteReader();
        var result = new List<AiUsageEvent>();
        while (reader.Read())
        {
            result.Add(new AiUsageEvent(
                ParseUtc(reader.GetString(0)), reader.GetString(1), reader.GetString(2),
                reader.IsDBNull(3) ? null : reader.GetInt64(3),
                reader.IsDBNull(4) ? null : reader.GetInt64(4),
                reader.IsDBNull(5) ? null : reader.GetInt64(5)));
        }

        return result;
    }

    /// <summary>True when the answers are safely in the archive. False keeps them in the log.</summary>
    private bool TryArchive(IReadOnlyList<AiUsageEvent> events, DateTime nowUtc)
    {
        try
        {
            _archive.Append(events, nowUtc);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return false;
        }
    }

    /// <summary>Clears the totals and the log of one provider.</summary>
    public void ResetProvider(string providerId)
    {
        using var connection = _db.Open();
        using var tx = connection.BeginTransaction();
        foreach (var sql in new[]
                 {
                     "DELETE FROM ai_usage_total WHERE provider_id = $id",
                     "DELETE FROM ai_usage_event WHERE provider_id = $id",
                 })
        {
            using var command = connection.CreateCommand();
            command.Transaction = tx;
            command.CommandText = sql;
            command.Parameters.AddWithValue("$id", providerId);
            command.ExecuteNonQuery();
        }
        tx.Commit();
    }

    // ------------------------------------------------------------ import

    public bool IsLegacyImported() => ReadMeta(LegacyImportedFlag) == "1";

    /// <summary>
    /// Writes what earlier versions kept in the browser's storage, all in one transaction, and sets the flag so it
    /// is never read twice. Rows that do not parse are skipped, not guessed at.
    /// </summary>
    public void ImportLegacy(IReadOnlyList<string> providers, string? activeId,
                             IReadOnlyList<string> totals, IReadOnlyList<string> events)
    {
        var parsedProviders = providers
            .Select(json => (Id: AiSettingsCodec.IdOf(json), Json: json))
            .ToList();
        var parsedTotals = totals.Select(ParseOrNull<AiUsageEntry>).OfType<AiUsageEntry>().ToList();
        var parsedEvents = events.Select(ParseOrNull<AiUsageEvent>).OfType<AiUsageEvent>().ToList();

        using (var connection = _db.Open())
        using (var tx = connection.BeginTransaction())
        {
            // Checked again inside the transaction: two windows starting at once must not both import the same data.
            using (var check = connection.CreateCommand())
            {
                check.Transaction = tx;
                check.CommandText = "SELECT value FROM app_meta WHERE key = $key";
                check.Parameters.AddWithValue("$key", LegacyImportedFlag);
                if (check.ExecuteScalar() as string == "1") return;
            }

            Execute(connection, tx, "DELETE FROM ai_provider");
            for (var i = 0; i < parsedProviders.Count; i++)
            {
                using var insert = connection.CreateCommand();
                insert.Transaction = tx;
                insert.CommandText = "INSERT OR REPLACE INTO ai_provider (id, position, data) VALUES ($id, $position, $data)";
                insert.Parameters.AddWithValue("$id", parsedProviders[i].Id);
                insert.Parameters.AddWithValue("$position", i);
                insert.Parameters.AddWithValue("$data", parsedProviders[i].Json);
                insert.ExecuteNonQuery();
            }

            if (!string.IsNullOrEmpty(activeId))
            {
                using var active = connection.CreateCommand();
                active.Transaction = tx;
                active.CommandText = "INSERT OR REPLACE INTO ai_setting (key, value) VALUES ($key, $value)";
                active.Parameters.AddWithValue("$key", ActiveKeyName);
                active.Parameters.AddWithValue("$value", activeId);
                active.ExecuteNonQuery();
            }

            foreach (var entry in parsedTotals)
            {
                using var upsert = connection.CreateCommand();
                upsert.Transaction = tx;
                upsert.CommandText = "INSERT OR REPLACE INTO ai_usage_total " +
                                     "(provider_id, requests, reported_requests, input_tokens, output_tokens, last_used_utc) " +
                                     "VALUES ($id, $requests, $reported, $input, $output, $last)";
                upsert.Parameters.AddWithValue("$id", entry.Id);
                upsert.Parameters.AddWithValue("$requests", entry.Usage.Requests);
                upsert.Parameters.AddWithValue("$reported", entry.Usage.ReportedRequests);
                upsert.Parameters.AddWithValue("$input", entry.Usage.InputTokens);
                upsert.Parameters.AddWithValue("$output", entry.Usage.OutputTokens);
                upsert.Parameters.AddWithValue("$last", (object?)FormatUtcOrNull(entry.Usage.LastUsedUtc) ?? DBNull.Value);
                upsert.ExecuteNonQuery();
            }

            foreach (var e in parsedEvents)
            {
                using var insert = connection.CreateCommand();
                insert.Transaction = tx;
                insert.CommandText = "INSERT INTO ai_usage_event " +
                                     "(at_utc, provider_id, model, input_tokens, output_tokens, duration_ms) " +
                                     "VALUES ($at, $provider, $model, $input, $output, $duration)";
                insert.Parameters.AddWithValue("$at", FormatUtc(e.AtUtc));
                insert.Parameters.AddWithValue("$provider", e.ProviderId);
                insert.Parameters.AddWithValue("$model", e.Model);
                insert.Parameters.AddWithValue("$input", (object?)e.InputTokens ?? DBNull.Value);
                insert.Parameters.AddWithValue("$output", (object?)e.OutputTokens ?? DBNull.Value);
                insert.Parameters.AddWithValue("$duration", (object?)e.DurationMs ?? DBNull.Value);
                insert.ExecuteNonQuery();
            }

            using (var flag = connection.CreateCommand())
            {
                flag.Transaction = tx;
                flag.CommandText = "INSERT OR REPLACE INTO app_meta (key, value) VALUES ($key, '1')";
                flag.Parameters.AddWithValue("$key", LegacyImportedFlag);
                flag.ExecuteNonQuery();
            }

            tx.Commit();
        }
    }

    // ------------------------------------------------------------ helpers

    private AiUsage? ReadTotal(SqliteConnection connection, SqliteTransaction tx, string providerId)
    {
        using var command = connection.CreateCommand();
        command.Transaction = tx;
        command.CommandText = "SELECT requests, reported_requests, input_tokens, output_tokens, last_used_utc " +
                              "FROM ai_usage_total WHERE provider_id = $id";
        command.Parameters.AddWithValue("$id", providerId);
        using var reader = command.ExecuteReader();
        if (!reader.Read()) return null;
        return new AiUsage(reader.GetInt32(0), reader.GetInt32(1), reader.GetInt64(2), reader.GetInt64(3),
                           reader.IsDBNull(4) ? null : ParseUtc(reader.GetString(4)));
    }

    private string? ReadMeta(string key)
    {
        using var connection = _db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT value FROM app_meta WHERE key = $key";
        command.Parameters.AddWithValue("$key", key);
        return command.ExecuteScalar() as string;
    }

    private static void Execute(SqliteConnection connection, SqliteTransaction tx, string sql)
    {
        using var command = connection.CreateCommand();
        command.Transaction = tx;
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private static T? ParseOrNull<T>(string json) where T : class
    {
        try
        {
            return JsonSerializer.Deserialize<T>(json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>UTC as ISO 8601 with a "Z", so the text sorts in time order.</summary>
    private static string FormatUtc(DateTime value) =>
        DateTime.SpecifyKind(value, DateTimeKind.Utc).ToString("yyyy-MM-ddTHH:mm:ss.fffffffZ", CultureInfo.InvariantCulture);

    private static string? FormatUtcOrNull(DateTime? value) => value is { } v ? FormatUtc(v) : null;

    private static DateTime ParseUtc(string text) =>
        DateTime.Parse(text, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal);
}
