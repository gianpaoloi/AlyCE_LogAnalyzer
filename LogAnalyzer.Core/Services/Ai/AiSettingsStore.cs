using System.Text.Json;

namespace LogAnalyzer.Services.Ai;

/// <summary>
/// One saved provider as it is stored: the key encrypted, everything else readable.
/// Saves from before named providers have no <see cref="Id"/> or <see cref="Name"/>; they read as the default.
/// </summary>
public sealed record StoredAiConfig(string Id, string Name, string Kind, string BaseUrl, string Model, string Secret, bool Verified = false);

/// <summary>Turns a saved provider into its stored form and back. The key is encrypted with the host's <see cref="ISecretProtector"/>.</summary>
public static class AiSettingsCodec
{
    /// <summary>
    /// The JSON to store, with the key encrypted. Returns null when the key cannot be encrypted, so that a
    /// plain-text key is never the fallback. A provider without a key (a local model) needs no protector.
    /// </summary>
    public static string? Seal(AiProviderConfig config, ISecretProtector protector)
    {
        try
        {
            var settings = config.Settings;
            var secret = settings.HasKey ? protector.Protect(settings.ApiKey!.Trim()) : "";
            return JsonSerializer.Serialize(new StoredAiConfig(
                config.Id, config.Name.Trim(), settings.Kind.ToString(), settings.BaseUrl.Trim(),
                settings.Model.Trim(), secret, settings.Verified));
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>
    /// Reads a saved provider. A key that cannot be decrypted comes back as null, so the page asks for it again.
    /// Returns null for damaged text or an unknown provider type.
    /// </summary>
    public static AiProviderConfig? Open(string json, ISecretProtector protector)
    {
        try
        {
            var stored = JsonSerializer.Deserialize<StoredAiConfig>(json);
            if (stored is null) return null;

            // LiteLLM used to be a provider of its own. Its saved settings keep working as a generic gateway.
            var kindName = stored.Kind == "LiteLlm" ? nameof(AiProviderKind.Gateway) : stored.Kind;
            if (!Enum.TryParse<AiProviderKind>(kindName, out var kind)) return null;

            var key = string.IsNullOrEmpty(stored.Secret) ? null : protector.Unprotect(stored.Secret);
            var id = string.IsNullOrWhiteSpace(stored.Id) ? AiSettingsStore.LegacyId : stored.Id;
            var name = string.IsNullOrWhiteSpace(stored.Name) ? kind.ToString() : stored.Name;
            var settings = new AiSettings(kind, stored.BaseUrl, stored.Model, key, stored.Verified, id, name);
            return new AiProviderConfig(id, name, settings);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// The stored secret token of an entry, read without decrypting it — what a rotation or
    /// removal hands to <see cref="ISecretProtector.Delete"/> once the entry no longer
    /// references it. Null when the entry holds no secret or cannot be read.
    /// </summary>
    public static string? SecretOf(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            return document.RootElement.TryGetProperty(nameof(StoredAiConfig.Secret), out var secret) &&
                   secret.GetString() is { Length: > 0 } value
                ? value
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>The id of a stored entry, read without decrypting it. Entries from before ids existed are the legacy id.</summary>
    public static string IdOf(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            return document.RootElement.TryGetProperty(nameof(StoredAiConfig.Id), out var id) &&
                   id.GetString() is { Length: > 0 } value
                ? value
                : AiSettingsStore.LegacyId;
        }
        catch (JsonException)
        {
            return AiSettingsStore.LegacyId;
        }
    }
}

/// <summary>
/// The saved AI providers, kept in the app database (see <see cref="AiDataRepository"/>). Each provider is stored on
/// its own with its key encrypted, and one of them is the active one used for explanations. A provider whose stored
/// text cannot be read is kept as it is, so saving another one never loses it.
/// </summary>
public sealed class AiSettingsStore
{
    /// <summary>The id given to a provider saved before providers had ids.</summary>
    public const string LegacyId = "default";

    private readonly AiLegacyImport _legacy;
    private readonly AiDataRepository _data;
    private readonly ISecretProtector _protector;

    public AiSettingsStore(AiLegacyImport legacy, AiDataRepository data, ISecretProtector protector)
    {
        _legacy = legacy;
        _data = data;
        _protector = protector;
    }

    /// <summary>
    /// True when a saved key is held only by fallback protection (OS keyring unavailable), so
    /// the AI page can warn instead of the fallback being visible only in the log.
    /// </summary>
    public bool UsesFallbackSecretProtection => _protector.UsesFallbackProtection;

    /// <summary>Every saved provider, in the order they were added. Empty when none are saved or the database is unavailable.</summary>
    public async Task<List<AiProviderConfig>> GetAllAsync()
    {
        await _legacy.EnsureAsync();
        var list = new List<AiProviderConfig>();
        var entries = new List<(string Id, string Json)>();
        var resealedSecrets = new List<string>();
        foreach (var json in ReadProviders())
        {
            var config = AiSettingsCodec.Open(json, _protector);
            if (config is null)
            {
                // Kept as it is, secret included: writing the migrated list back must not
                // drop a provider this build cannot read.
                entries.Add((AiSettingsCodec.IdOf(json), json));
                continue;
            }
            list.Add(config);

            // A key sealed before keyring protection (or while the keyring was unavailable) is
            // re-sealed into the keyring now, so it migrates without the user re-entering it.
            var stored = System.Text.Json.JsonSerializer.Deserialize<StoredAiConfig>(json);
            var resealed = stored is { Secret.Length: > 0 } ? _protector.TryReseal(stored.Secret) : null;
            if (resealed is not null && stored is not null)
                resealedSecrets.Add(resealed);
            entries.Add((config.Id, resealed is not null && stored is not null ? System.Text.Json.JsonSerializer.Serialize(stored with { Secret = resealed }) : json));
        }
        if (resealedSecrets.Count > 0)
        {
            try { _data.ReplaceProviders(entries); }
            catch (Exception)
            {
                // Migration retries on a later read; the keys already opened. The re-sealed
                // keyring entries are not referenced by anything yet, so remove them instead
                // of leaving an orphan behind on every retry.
                foreach (var resealed in resealedSecrets)
                    _protector.Delete(resealed);
            }
        }

        return list;
    }

    /// <summary>The id of the provider used for explanations, or null when none is chosen.</summary>
    public async Task<string?> GetActiveIdAsync()
    {
        await _legacy.EnsureAsync();
        try
        {
            return _data.GetActiveId();
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>
    /// True when a provider is active and its settings pass validation. Pages use it to enable their AI controls.
    /// False, not an error, when the database cannot be read yet.
    /// </summary>
    public async Task<bool> HasUsableProviderAsync()
    {
        try
        {
            var active = await GetActiveAsync();
            return active is not null && active.Settings.Validate() is null;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>The provider used for explanations: the chosen one, or the first saved one. Null when none is saved.</summary>
    public async Task<AiProviderConfig?> GetActiveAsync()
    {
        var all = await GetAllAsync();
        if (all.Count == 0) return null;

        var activeId = await GetActiveIdAsync();
        return all.FirstOrDefault(c => c.Id == activeId) ?? all[0];
    }

    /// <summary>
    /// Adds the provider, or replaces the one with the same id. The first provider saved becomes the active one.
    /// Returns false, and stores nothing, when the key cannot be encrypted or the database refuses the write.
    /// </summary>
    public async Task<bool> SaveAsync(AiProviderConfig config)
    {
        var sealedJson = AiSettingsCodec.Seal(config, _protector);
        if (sealedJson is null) return false;

        await _legacy.EnsureAsync();
        string? replacedSecret = null;
        var stored = false;
        try
        {
            var entries = Entries();
            var index = entries.FindIndex(e => e.Id == config.Id);
            if (index >= 0) replacedSecret = AiSettingsCodec.SecretOf(entries[index].Json);
            var entry = (Id: config.Id, Json: sealedJson);
            if (index >= 0) entries[index] = entry;
            else entries.Add(entry);

            var activeId = _data.GetActiveId();
            var activeStillExists = activeId is not null && entries.Any(e => e.Id == activeId);

            _data.ReplaceProviders(entries);
            stored = true;
            if (!activeStillExists) _data.SetActiveId(config.Id);
            // The rotation is stored: the previous key's keyring entry is no longer referenced.
            if (replacedSecret is not null &&
                !string.Equals(replacedSecret, AiSettingsCodec.SecretOf(sealedJson), StringComparison.Ordinal))
                _protector.Delete(replacedSecret);
            return true;
        }
        catch (Exception)
        {
            if (stored)
            {
                // The provider was written; only choosing it as active failed. The rotation
                // still happened, so the previous secret is still the orphan.
                if (replacedSecret is not null)
                    _protector.Delete(replacedSecret);
            }
            else
            {
                // Nothing references the newly sealed secret: remove it rather than orphan it.
                _protector.Delete(AiSettingsCodec.SecretOf(sealedJson));
            }
            return false;
        }
    }

    /// <summary>Removes the provider. If it was the active one, the first remaining provider becomes active.</summary>
    public async Task RemoveAsync(string id)
    {
        await _legacy.EnsureAsync();
        try
        {
            var entries = Entries();
            var removedSecrets = entries.Where(e => e.Id == id)
                .Select(e => AiSettingsCodec.SecretOf(e.Json))
                .Where(s => s is not null)
                .ToList();
            if (entries.RemoveAll(e => e.Id == id) == 0) return;

            _data.ReplaceProviders(entries);
            if (_data.GetActiveId() == id)
                _data.SetActiveId(entries.Count == 0 ? null : entries[0].Id);
            // Removed from the database: remove the key from the keyring too.
            foreach (var secret in removedSecrets)
                _protector.Delete(secret);
        }
        catch (Exception)
        {
            // Not removed this time; the list is read again on the next visit.
        }
    }

    /// <summary>Chooses the provider used for explanations.</summary>
    public async Task SetActiveAsync(string id)
    {
        await _legacy.EnsureAsync();
        try
        {
            _data.SetActiveId(id);
        }
        catch (Exception)
        {
            // Not chosen this time; the previous choice stays in effect.
        }
    }

    /// <summary>
    /// The stored providers as (id, json) pairs, in order. This read is not guarded: a save or removal must fail
    /// rather than write back a list that is missing the providers it could not read.
    /// </summary>
    private List<(string Id, string Json)> Entries() =>
        _data.LoadProviders().Select(json => (Id: AiSettingsCodec.IdOf(json), Json: json)).ToList();

    private IReadOnlyList<string> ReadProviders()
    {
        try
        {
            return _data.LoadProviders();
        }
        catch (Exception)
        {
            // Unreadable database: the page starts empty rather than failing.
            return [];
        }
    }
}
