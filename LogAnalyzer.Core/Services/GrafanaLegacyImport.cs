using System.Text.Json;
using LogAnalyzer.Services.Storage;
using Microsoft.JSInterop;

namespace LogAnalyzer.Services;

/// <summary>
/// Moves the Grafana presets, last link, open sections and remembered sign-in from the browser's localStorage (where
/// earlier versions kept them) into the app database, once. The token is re-encrypted for the database; the cookie is
/// re-encrypted for the browser. The old keys are emptied after the import.
/// </summary>
/// <remarks>
/// Scoped, like <see cref="GrafanaPresetStore"/>. Where the browser storage cannot be reached yet, it does nothing and tries
/// again on the next call, so a failure never blocks a page.
/// </remarks>
public sealed class GrafanaLegacyImport
{
    private const string PresetsKey = "alyce.grafanaPresets";
    private const string LastLinkKey = "alyce.grafanaLastLink";
    private const string SectionsKey = "alyce.grafanaSections";
    private const string SignInKey = "alyce.grafanaSignIn";

    private readonly IJSRuntime _js;
    private readonly ISecretProtector _protector;
    private readonly GrafanaRepository _repo;
    private bool _done;

    public GrafanaLegacyImport(IJSRuntime js, ISecretProtector protector, GrafanaRepository repo)
    {
        _js = js;
        _protector = protector;
        _repo = repo;
    }

    public async Task EnsureAsync()
    {
        if (_done) return;

        GrafanaSignInRow? signIn = null;
        string? cookie = null;
        var signInWritten = false;
        var cookieWritten = false;
        try
        {
            if (_repo.IsLegacyImported())
            {
                _done = true;
                return;
            }

            var presets = ParsePresets(await LoadAsync(PresetsKey));
            var lastLink = (await LoadAsync(LastLinkKey)).FirstOrDefault();
            var sections = ParseSections(await LoadAsync(SectionsKey));
            (signIn, cookie) = await ReadSignInAsync();

            signInWritten = _repo.ImportLegacy(presets, lastLink, sections, signIn);
            if (signInWritten && cookie is not null)
            {
                // Only with a sign-in of its own: a cookie with no sign-in would be orphaned.
                await _js.InvokeVoidAsync("pathHistorySave", GrafanaPresetStore.SessionCookieKey, new[] { cookie });
                cookieWritten = true;
            }

            _done = true;
        }
        catch (Exception)
        {
            // Browser storage not reachable yet, or the database refused the write: tried again
            // on the next call. Secrets sealed for an import that did not land are removed, so
            // each retry does not leave another orphan in the keyring.
            if (!signInWritten) _protector.Delete(signIn?.ProtectedToken);
            if (!cookieWritten) _protector.Delete(cookie);
            return;
        }

        if (!signInWritten)
        {
            // The import landed without a sign-in of its own (one was already saved): the
            // legacy secrets sealed above are referenced by nothing.
            _protector.Delete(signIn?.ProtectedToken);
            _protector.Delete(cookie);
        }

        foreach (var key in new[] { PresetsKey, LastLinkKey, SectionsKey, SignInKey })
        {
            try
            {
                await _js.InvokeVoidAsync("pathHistorySave", key, Array.Empty<string>());
            }
            catch (Exception)
            {
                // Left in place; harmless, as the flag stops the import from running again.
            }
        }
    }

    /// <summary>
    /// The old sign-in, with its token encrypted for the database and its cookie encrypted for the browser. Either
    /// half is null when there is none. An old save in plain text is read as well (<see cref="GrafanaSignInCodec"/>).
    /// </summary>
    private async Task<(GrafanaSignInRow? Row, string? SealedCookie)> ReadSignInAsync()
    {
        var stored = await LoadAsync(SignInKey);
        if (stored.Count == 0) return (null, null);

        var read = GrafanaSignInCodec.Open(stored[0], _protector);
        if (read is null) return (null, null);

        var signIn = read.SignIn;
        var protectedToken = string.IsNullOrEmpty(signIn.Token) ? null : _protector.Protect(signIn.Token);
        var protectedCookie = string.IsNullOrEmpty(signIn.SessionCookie) ? null : _protector.Protect(signIn.SessionCookie);
        return (new GrafanaSignInRow(signIn.BaseUrl, signIn.DatasourceUid, signIn.UseToken, protectedToken), protectedCookie);
    }

    private static List<GrafanaPreset> ParsePresets(IReadOnlyList<string> entries)
    {
        var presets = new List<GrafanaPreset>();
        foreach (var json in entries)
        {
            try
            {
                var preset = JsonSerializer.Deserialize<GrafanaPreset>(json);
                if (preset is not null && !string.IsNullOrWhiteSpace(preset.Name)) presets.Add(preset);
            }
            catch (JsonException)
            {
                // A damaged entry is skipped rather than guessed at.
            }
        }

        return presets;
    }

    /// <summary>The sections were kept as "name=0" or "name=1" entries.</summary>
    private static Dictionary<string, bool> ParseSections(IReadOnlyList<string> entries)
    {
        var sections = new Dictionary<string, bool>();
        foreach (var entry in entries)
        {
            var parts = entry.Split('=', 2);
            if (parts.Length == 2) sections[parts[0]] = parts[1] == "1";
        }

        return sections;
    }

    private async Task<IReadOnlyList<string>> LoadAsync(string key) =>
        await _js.InvokeAsync<string[]>("pathHistoryLoad", key);
}
