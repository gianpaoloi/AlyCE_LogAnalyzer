using Microsoft.JSInterop;

namespace LogAnalyzer.Services.Ai;

/// <summary>
/// Moves what earlier versions kept in the browser's localStorage (saved providers, usage totals, the answer log)
/// into the app database, once. Those keys are emptied after a successful import, so nothing is read twice.
/// </summary>
/// <remarks>
/// Scoped, like the stores that use it. It runs from the first store call of a page and does nothing after that.
/// Where the browser storage cannot be reached yet (for example during pre-rendering), it does nothing and tries
/// again on the next call, so a failure never blocks a page.
/// </remarks>
public sealed class AiLegacyImport
{
    private const string ProvidersKey = "alyce.ai";
    private const string ActiveKey = "alyce.aiActive";
    private const string TotalsKey = "alyce.aiUsage";
    private const string LogKey = "alyce.aiUsageLog";

    private readonly IJSRuntime _js;
    private readonly AiDataRepository _data;
    private bool _done;

    public AiLegacyImport(IJSRuntime js, AiDataRepository data)
    {
        _js = js;
        _data = data;
    }

    public async Task EnsureAsync()
    {
        if (_done) return;

        try
        {
            if (_data.IsLegacyImported())
            {
                _done = true;
                return;
            }

            var providers = await LoadAsync(ProvidersKey);
            var active = await LoadAsync(ActiveKey);
            var totals = await LoadAsync(TotalsKey);
            var events = await LoadAsync(LogKey);
            _data.ImportLegacy(providers, active.FirstOrDefault(), totals, events);
            _done = true;
        }
        catch (Exception)
        {
            // Browser storage not reachable yet, or the database refused the write: tried again on the next call.
            return;
        }

        // The data is in the database now. Empty the old keys; if that fails, the stale copies are ignored by the flag.
        foreach (var key in new[] { ProvidersKey, ActiveKey, TotalsKey, LogKey })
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
