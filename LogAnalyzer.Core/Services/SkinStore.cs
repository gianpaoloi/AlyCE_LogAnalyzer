using System.Text.Json;
using LogAnalyzer.Services.Storage;
using Microsoft.JSInterop;

namespace LogAnalyzer.Services;

/// <summary>
/// Saves the user's skins and which one is active, in the app database (see <see cref="SkinRepository"/>), and
/// applies a skin to the page. The built-in skins are not stored.
/// </summary>
public sealed class SkinStore
{
    private readonly IJSRuntime _js;
    private readonly SkinLegacyImport _legacy;
    private readonly SkinRepository _repo;

    /// <summary>Raised after the saved skins or the active skin change, so other components can refresh.</summary>
    public event Action? Changed;

    public SkinStore(IJSRuntime js, SkinLegacyImport legacy, SkinRepository repo)
    {
        _js = js;
        _legacy = legacy;
        _repo = repo;
    }

    /// <summary>The user's own skins, sorted by name. Empty when none are saved or the database is unavailable.</summary>
    public async Task<List<AppSkin>> GetCustomAsync()
    {
        await _legacy.EnsureAsync();
        var skins = new List<AppSkin>();
        try
        {
            foreach (var json in _repo.LoadCustomJson())
            {
                try
                {
                    var skin = JsonSerializer.Deserialize<AppSkin>(json);
                    if (skin is not null && SkinCatalog.Validate(skin) is null) skins.Add(SkinCatalog.Resolve(skin));
                }
                catch (JsonException)
                {
                    // A damaged entry is dropped rather than failing the whole list.
                }
            }
        }
        catch (Exception)
        {
            // Database unreadable: skins are optional, so the list is simply empty.
        }

        return skins.OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Adds or replaces the skin with the same name (case-insensitive). Returns false when it is invalid or cannot be stored.</summary>
    public async Task<bool> SaveAsync(AppSkin skin)
    {
        if (SkinCatalog.Validate(skin) is not null) return false;

        var clean = SkinCatalog.Resolve(skin with { Name = skin.Name.Trim() });
        await _legacy.EnsureAsync();
        try
        {
            _repo.Upsert(clean.Name, JsonSerializer.Serialize(clean));
            Changed?.Invoke();
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>Removes the skin with that name. Built-in skins cannot be removed.</summary>
    public async Task<bool> DeleteAsync(string name)
    {
        await _legacy.EnsureAsync();
        try
        {
            // Nothing to remove means nothing was deleted, as before.
            if ((await GetCustomAsync()).All(s => !string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase)))
                return false;
            _repo.Delete(name);
            Changed?.Invoke();
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>The name of the skin last applied, or null when none was chosen.</summary>
    public async Task<string?> GetActiveNameAsync()
    {
        await _legacy.EnsureAsync();
        try
        {
            return _repo.GetActiveName();
        }
        catch (Exception)
        {
            return null;
        }
    }

    public async Task SetActiveNameAsync(string name)
    {
        await _legacy.EnsureAsync();
        try
        {
            _repo.SetActiveName(name);
            Changed?.Invoke();
        }
        catch (Exception)
        {
            // Failing to remember the choice must not stop the skin being applied.
        }
    }

    /// <summary>Finds a skin by name among the built-in and the user's own. Null when there is none with that name.</summary>
    public async Task<AppSkin?> FindAsync(string name)
    {
        // The built-in skin called "Slate" was renamed "Blue"; keep a saved choice of the old name working.
        if (string.Equals(name, "Slate", StringComparison.OrdinalIgnoreCase)) name = "Blue";
        // The built-in skin called "Launcher" was renamed "Default".
        if (string.Equals(name, "Launcher", StringComparison.OrdinalIgnoreCase)) name = SkinCatalog.DefaultName;

        var builtIn = SkinCatalog.BuiltIn.FirstOrDefault(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase));
        if (builtIn is not null) return SkinCatalog.Resolve(builtIn);
        return (await GetCustomAsync()).FirstOrDefault(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The skin to show now: the active one if it still exists, otherwise the default.</summary>
    public async Task<AppSkin> GetActiveAsync()
    {
        var name = await GetActiveNameAsync();
        return (name is not null ? await FindAsync(name) : null) ?? SkinCatalog.Resolve(SkinCatalog.Default);
    }

    /// <summary>Sets the page's colours to the skin. Fails quietly when the page is not ready yet.</summary>
    public async Task ApplyAsync(AppSkin skin)
    {
        try
        {
            await _js.InvokeVoidAsync("applySkinVariables", SkinCatalog.Resolve(skin).Variables);
        }
        catch
        {
            // Not rendered yet, or the circuit has gone: the next apply will set the colours.
        }
    }
}
