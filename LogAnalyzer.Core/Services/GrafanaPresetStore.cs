using LogAnalyzer.Services.Storage;
using Microsoft.JSInterop;

namespace LogAnalyzer.Services;

/// <summary>A named set of Grafana selectors and time window, saved so it can be reloaded later.</summary>
public sealed record GrafanaPreset(string Name, string Team, string ServiceName, string Environment, int WindowMinutes);

/// <summary>
/// The Grafana address, datasource and sign-in last used, remembered when the user asks for it.
/// <see cref="UseToken"/> says which of the two secrets is the current sign-in mode; older saves lack it and read as the cookie.
/// </summary>
public sealed record GrafanaSignIn(string BaseUrl, string DatasourceUid, string? Token, string? SessionCookie, bool UseToken = false);

/// <summary>
/// Grafana import presets, the remembered sign-in and the last link, kept in the app database. The token is encrypted
/// with an <see cref="ISecretProtector"/> before it is stored. The session cookie is not kept in the database: it is
/// encrypted and kept in the browser's localStorage, because a session needs a new one each time anyway. The dialog
/// only saves the sign-in when the user ticks "Remember sign-in".
/// </summary>
public sealed class GrafanaPresetStore
{
    /// <summary>The browser key of the encrypted session cookie. It is written and read through the generic helpers in download.js.</summary>
    public const string SessionCookieKey = "alyce.grafanaSessionCookie";

    private readonly IJSRuntime _js;
    private readonly ISecretProtector _protector;
    private readonly GrafanaRepository _repo;
    private readonly GrafanaLegacyImport _legacy;

    public GrafanaPresetStore(IJSRuntime js, ISecretProtector protector, GrafanaRepository repo, GrafanaLegacyImport legacy)
    {
        _js = js;
        _protector = protector;
        _repo = repo;
        _legacy = legacy;
    }

    /// <summary>
    /// True when the remembered sign-in is held only by fallback protection (OS keyring
    /// unavailable), so the sign-in dialog can warn instead of it being visible only in the log.
    /// </summary>
    public bool UsesFallbackSecretProtection => _protector.UsesFallbackProtection;

    /// <summary>Presets sorted by name. Empty when nothing is stored yet or the database is unavailable.</summary>
    public async Task<List<GrafanaPreset>> GetAsync()
    {
        try
        {
            await _legacy.EnsureAsync();
            return _repo.LoadPresets().OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }
        catch (Exception)
        {
            // Presets are optional: a database or browser problem leaves the list empty rather than failing the page.
            return new List<GrafanaPreset>();
        }
    }

    /// <summary>Adds or replaces the preset with the same name (case-insensitive) and returns the list.</summary>
    public async Task<List<GrafanaPreset>> SaveAsync(GrafanaPreset preset)
    {
        try
        {
            await _legacy.EnsureAsync();
            _repo.UpsertPreset(preset);
        }
        catch (Exception)
        {
            // Failing to persist must not block the import the user asked for.
        }

        return await GetAsync();
    }

    /// <summary>Removes the preset with that name and returns the list.</summary>
    public async Task<List<GrafanaPreset>> DeleteAsync(string name)
    {
        try
        {
            await _legacy.EnsureAsync();
            _repo.DeletePreset(name);
        }
        catch (Exception)
        {
            // As above: the list is read back as it is stored.
        }

        return await GetAsync();
    }

    /// <summary>The remembered sign-in, or null when none was saved. The cookie comes from the browser, the rest from the database.</summary>
    public async Task<GrafanaSignIn?> GetSignInAsync()
    {
        try
        {
            await _legacy.EnsureAsync();
            var row = _repo.LoadSignIn();
            if (row is null) return null;

            var token = OpenOrNull(row.ProtectedToken);
            var storedCookie = await LoadCookieAsync();
            var cookie = OpenOrNull(storedCookie);

            // Secrets sealed before keyring protection migrate into the keyring on this read.
            // A re-sealed entry whose write-back fails is removed again, not orphaned: the old
            // value stays stored and migration retries on a later read.
            if (row.ProtectedToken is { Length: > 0 } && _protector.TryReseal(row.ProtectedToken) is { } resealedToken)
            {
                try { _repo.SaveSignIn(row with { ProtectedToken = resealedToken }); }
                catch (Exception) { _protector.Delete(resealedToken); }
            }
            if (storedCookie is { Length: > 0 } && _protector.TryReseal(storedCookie) is { } resealedCookie)
            {
                try { await WriteCookieAsync(resealedCookie); }
                catch (Exception) { _protector.Delete(resealedCookie); }
            }

            return new GrafanaSignIn(row.BaseUrl, row.DatasourceUid, token, cookie, row.UseToken);
        }
        catch (Exception)
        {
            // Pre-render, blocked storage or a damaged entry: the dialog simply starts empty.
            return null;
        }
    }

    /// <summary>
    /// Stores the sign-in: the token encrypted in the database, the cookie encrypted in the browser. Returns false, and
    /// stores nothing, when a secret cannot be encrypted or the write is refused.
    /// </summary>
    public async Task<bool> SaveSignInAsync(GrafanaSignIn signIn)
    {
        string? protectedToken = null;
        string? protectedCookie = null;
        string? oldToken = null;
        string? oldCookie = null;
        var tokenStored = false;
        var cookieStored = false;
        try
        {
            await _legacy.EnsureAsync();

            // What this save replaces, so its keyring entries can be removed once the new
            // values are the referenced ones.
            oldToken = _repo.LoadSignIn()?.ProtectedToken;
            oldCookie = await LoadCookieAsync();

            // Encrypt both secrets before writing anything, so a failure stores nothing.
            protectedToken = string.IsNullOrEmpty(signIn.Token) ? null : _protector.Protect(signIn.Token);
            protectedCookie = string.IsNullOrEmpty(signIn.SessionCookie) ? null : _protector.Protect(signIn.SessionCookie);

            _repo.SaveSignIn(new GrafanaSignInRow(signIn.BaseUrl, signIn.DatasourceUid, signIn.UseToken, protectedToken));
            tokenStored = true;
            await WriteCookieAsync(protectedCookie);
            cookieStored = true;

            if (!string.Equals(oldToken, protectedToken, StringComparison.Ordinal))
                _protector.Delete(oldToken);
            if (!string.Equals(oldCookie, protectedCookie, StringComparison.Ordinal))
                _protector.Delete(oldCookie);
            return true;
        }
        catch (Exception)
        {
            // Remove whichever newly sealed secret nothing ended up referencing; a half that
            // was stored keeps its new secret and loses the replaced one instead.
            if (tokenStored)
            {
                if (!string.Equals(oldToken, protectedToken, StringComparison.Ordinal))
                    _protector.Delete(oldToken);
            }
            else
            {
                _protector.Delete(protectedToken);
            }
            if (cookieStored)
            {
                if (!string.Equals(oldCookie, protectedCookie, StringComparison.Ordinal))
                    _protector.Delete(oldCookie);
            }
            else
            {
                _protector.Delete(protectedCookie);
            }
            return false;
        }
    }

    /// <summary>
    /// Removes the remembered sign-in, its token from the database, its cookie from the
    /// browser, and both secrets from the OS keyring.
    /// </summary>
    public async Task ForgetSignInAsync()
    {
        string? oldToken = null;
        string? oldCookie = null;
        try
        {
            await _legacy.EnsureAsync();
            oldToken = _repo.LoadSignIn()?.ProtectedToken;
            oldCookie = await LoadCookieAsync();
            _repo.DeleteSignIn();
            await WriteCookieAsync(null);
            _protector.Delete(oldToken);
            _protector.Delete(oldCookie);
        }
        catch (Exception)
        {
            // Storage unreachable: the stored references may still exist, so their keyring
            // entries are left alone rather than deleted under a sign-in that is still saved.
        }
    }

    /// <summary>The Grafana link pasted last, or null. A link holds no secret.</summary>
    public async Task<string?> GetLastLinkAsync()
    {
        try
        {
            await _legacy.EnsureAsync();
            return _repo.GetLastLink();
        }
        catch (Exception)
        {
            return null;
        }
    }

    public async Task SaveLastLinkAsync(string link)
    {
        try
        {
            await _legacy.EnsureAsync();
            _repo.SetLastLink(link.Trim());
        }
        catch (Exception)
        {
            // Remembering the link is a convenience only.
        }
    }

    /// <summary>
    /// Which collapsible sections of the import dialog were open, by section name. Sections missing from the
    /// result were never saved and keep their defaults. Not secret.
    /// </summary>
    public async Task<Dictionary<string, bool>> GetSectionsAsync()
    {
        try
        {
            await _legacy.EnsureAsync();
            return _repo.GetSections();
        }
        catch (Exception)
        {
            // Unreachable storage: the sections keep their defaults.
            return new Dictionary<string, bool>();
        }
    }

    public async Task SaveSectionsAsync(IReadOnlyDictionary<string, bool> sections)
    {
        try
        {
            await _legacy.EnsureAsync();
            _repo.SetSections(sections);
        }
        catch (Exception)
        {
            // Remembering the layout is a convenience only.
        }
    }

    /// <summary>Writes the encrypted cookie to the browser, or removes it when <paramref name="sealedCookie"/> is null.</summary>
    private async Task WriteCookieAsync(string? sealedCookie) =>
        await _js.InvokeVoidAsync("pathHistorySave", SessionCookieKey, sealedCookie is null ? Array.Empty<string>() : new[] { sealedCookie });

    private async Task<string?> LoadCookieAsync()
    {
        var stored = await _js.InvokeAsync<string[]>("pathHistoryLoad", SessionCookieKey);
        return stored.Length == 0 ? null : stored[0];
    }

    /// <summary>Decrypts a stored secret, or null when there is none or it cannot be opened (another account, a changed key).</summary>
    private string? OpenOrNull(string? protectedText) =>
        string.IsNullOrEmpty(protectedText) ? null : _protector.Unprotect(protectedText);
}
