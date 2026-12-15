using System.Text.Json;
using LogAnalyzer.Services.Storage;

namespace LogAnalyzer.Services;

/// <summary>
/// Saves the user's own languages, their READMEs and which language is active, in the app database (see
/// <see cref="LanguageRepository"/>). The built-in languages are not stored.
/// </summary>
public sealed class LanguageStore
{
    private readonly LanguageLegacyImport _legacy;
    private readonly LanguageRepository _repo;

    /// <summary>Raised after the saved languages or the active language change, so menus can refresh.</summary>
    public event Action? Changed;

    public LanguageStore(LanguageLegacyImport legacy, LanguageRepository repo)
    {
        _legacy = legacy;
        _repo = repo;
    }

    /// <summary>The user's own languages, sorted by name. Empty when none are saved or the database is unavailable.</summary>
    public async Task<List<AppLanguage>> GetCustomAsync()
    {
        await _legacy.EnsureAsync();
        var languages = new List<AppLanguage>();
        try
        {
            foreach (var json in _repo.LoadCustomJson())
            {
                try
                {
                    var language = JsonSerializer.Deserialize<AppLanguage>(json);
                    if (language is not null && LanguageCatalog.Validate(language) is null)
                        languages.Add(language with { Strings = LanguageCatalog.Trimmed(language.Strings) });
                }
                catch (JsonException)
                {
                    // A damaged entry is dropped rather than failing the whole list.
                }
            }
        }
        catch (Exception)
        {
            // Database unreadable: languages are optional, so the list is simply empty.
        }

        return languages.OrderBy(l => l.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Adds or replaces the language with the same code. Returns false when it is invalid or cannot be stored.</summary>
    public async Task<bool> SaveAsync(AppLanguage language)
    {
        if (LanguageCatalog.Validate(language) is not null) return false;

        var clean = language with { Code = language.Code.Trim().ToLowerInvariant(), Name = language.Name.Trim(), Strings = LanguageCatalog.Trimmed(language.Strings) };
        await _legacy.EnsureAsync();
        try
        {
            _repo.Upsert(clean.Code, JsonSerializer.Serialize(clean));
            Changed?.Invoke();
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>Removes the language with that code, and its README. Built-in languages cannot be removed.</summary>
    public async Task<bool> DeleteAsync(string code)
    {
        await _legacy.EnsureAsync();
        try
        {
            // Nothing to remove means nothing was deleted, as before.
            if ((await GetCustomAsync()).All(l => !string.Equals(l.Code, code, StringComparison.OrdinalIgnoreCase)))
                return false;
            _repo.Delete(code);
            Changed?.Invoke();
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>The README a custom language carries, or null when none was uploaded (the English README is then shown).</summary>
    public async Task<string?> GetReadmeAsync(string code)
    {
        await _legacy.EnsureAsync();
        try
        {
            return _repo.GetReadme(code);
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>Stores the README for a custom language. Returns false when the text is not acceptable or cannot be stored.</summary>
    public async Task<bool> SetReadmeAsync(string code, string text)
    {
        if (LanguageCatalog.ValidateReadme(text) is not null || LanguageCatalog.IsBuiltInCode(code)) return false;
        await _legacy.EnsureAsync();
        try
        {
            _repo.SetReadme(code, text);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>Removes the README of a custom language, so it shows the English README again.</summary>
    public async Task RemoveReadmeAsync(string code)
    {
        await _legacy.EnsureAsync();
        try
        {
            _repo.RemoveReadme(code);
        }
        catch (Exception)
        {
            // Nothing stored, or the database unavailable: there is nothing to remove.
        }
    }

    /// <summary>The code of the language last chosen, or null when none was chosen.</summary>
    public async Task<string?> GetActiveCodeAsync()
    {
        await _legacy.EnsureAsync();
        try
        {
            return _repo.GetActiveCode();
        }
        catch (Exception)
        {
            return null;
        }
    }

    public async Task SetActiveCodeAsync(string code)
    {
        await _legacy.EnsureAsync();
        try
        {
            _repo.SetActiveCode(code);
            Changed?.Invoke();
        }
        catch (Exception)
        {
            // Failing to remember the choice must not stop the language being shown.
        }
    }

    /// <summary>Finds a language by code among the built-in and the user's own. Null when there is none.</summary>
    public async Task<AppLanguage?> FindAsync(string code)
    {
        var builtIn = LanguageCatalog.BuiltIn.FirstOrDefault(l => string.Equals(l.Code, code, StringComparison.OrdinalIgnoreCase));
        if (builtIn is not null) return builtIn;
        return (await GetCustomAsync()).FirstOrDefault(l => string.Equals(l.Code, code, StringComparison.OrdinalIgnoreCase));
    }
}
