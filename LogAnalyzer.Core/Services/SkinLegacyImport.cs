using LogAnalyzer.Services.Storage;
using Microsoft.JSInterop;

namespace LogAnalyzer.Services;

/// <summary>
/// Moves the user's skins and the active skin from the browser's localStorage (where earlier versions kept them)
/// into the app database, once. The old keys are emptied after the import.
/// </summary>
/// <remarks>
/// Scoped, like <see cref="SkinStore"/>. Where the browser storage cannot be reached yet, it does nothing and tries
/// again on the next call, so a failure never blocks a page.
/// </remarks>
public sealed class SkinLegacyImport
{
    private const string SkinsKey = "alyce.skins";
    private const string ActiveKey = "alyce.activeSkin";

    private readonly IJSRuntime _js;
    private readonly SkinRepository _repo;
    private bool _done;

    public SkinLegacyImport(IJSRuntime js, SkinRepository repo)
    {
        _js = js;
        _repo = repo;
    }

    public async Task EnsureAsync()
    {
        if (_done) return;

        try
        {
            if (_repo.IsLegacyImported())
            {
                _done = true;
                return;
            }

            var skins = await LoadAsync(SkinsKey);
            var active = await LoadAsync(ActiveKey);
            _repo.ImportLegacy(skins, active.FirstOrDefault());
            _done = true;
        }
        catch (Exception)
        {
            // Browser storage not reachable yet, or the database refused the write: tried again on the next call.
            return;
        }

        foreach (var key in new[] { SkinsKey, ActiveKey })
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
}
