using System.Text.Json;
using LogAnalyzer.Services.Storage;
using Microsoft.JSInterop;

namespace LogAnalyzer.Services;

/// <summary>
/// Moves the user's languages, their READMEs and the active choice from the browser's localStorage (where earlier
/// versions kept them) into the app database, once. The old keys are emptied after the import.
/// </summary>
/// <remarks>
/// Scoped, like <see cref="LanguageStore"/>. Where the browser storage cannot be reached yet, it does nothing and
/// tries again on the next call, so a failure never blocks a page.
/// </remarks>
public sealed class LanguageLegacyImport
{
    private const string LanguagesKey = "alyce.languages";
    private const string ActiveKey = "alyce.activeLanguage";
    private const string ReadmeKeyPrefix = "alyce.readme.";

    private readonly IJSRuntime _js;
    private readonly LanguageRepository _repo;
    private bool _done;

    public LanguageLegacyImport(IJSRuntime js, LanguageRepository repo)
    {
        _js = js;
        _repo = repo;
    }

    public async Task EnsureAsync()
    {
        if (_done) return;

        var keys = new List<string> { LanguagesKey, ActiveKey };
        try
        {
            if (_repo.IsLegacyImported())
            {
                _done = true;
                return;
            }

            var languages = await LoadAsync(LanguagesKey);
            var active = await LoadAsync(ActiveKey);

            // A README is kept per language, under a key built from the code, so read them once the codes are known.
            var readmes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var json in languages)
            {
                var code = CodeOf(json);
                if (code is null) continue;
                var key = ReadmeKeyPrefix + code.ToLowerInvariant();
                keys.Add(key);
                var text = await LoadAsync(key);
                if (text.Count > 0) readmes[code] = text[0];
            }

            _repo.ImportLegacy(languages, active.FirstOrDefault(), readmes);
            _done = true;
        }
        catch (Exception)
        {
            // Browser storage not reachable yet, or the database refused the write: tried again on the next call.
            return;
        }

        foreach (var key in keys)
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

    private async Task<IReadOnlyList<string>> LoadAsync(string key) =>
        await _js.InvokeAsync<string[]>("pathHistoryLoad", key);

    private static string? CodeOf(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            return document.RootElement.TryGetProperty("Code", out var code) ? code.GetString() : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
