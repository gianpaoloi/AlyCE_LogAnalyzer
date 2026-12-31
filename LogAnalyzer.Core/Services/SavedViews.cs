using System.Text.Json;
using LogAnalyzer.Models;
using LogAnalyzer.Services.Storage;

namespace LogAnalyzer.Services;

/// <summary>One advanced message rule inside a <see cref="SavedView"/>, as plain data.</summary>
public sealed record SavedViewRule
{
    /// <summary>"include" or "exclude".</summary>
    public string Mode { get; init; } = "include";
    public string Text { get; init; } = "";
    public bool CaseSensitive { get; init; }
    public bool UseRegex { get; init; }
}

/// <summary>
/// A named Explorer state: search text, message and logger filters, advanced rules, facet
/// selections, excluded loggers, visible columns, duplicate grouping and its sort. The time
/// window is deliberately not stored: an absolute range from an old dataset would usually
/// select nothing on the next one, so applying a view clears it instead.
/// </summary>
public sealed record SavedView
{
    public string Name { get; init; } = "";
    public string? Text { get; init; }
    public string? Message { get; init; }
    public string? Logger { get; init; }
    public List<string> Levels { get; init; } = new();
    public List<string> Environments { get; init; } = new();
    public List<string> Companies { get; init; } = new();
    public List<string> ExcludedLoggers { get; init; } = new();
    public List<SavedViewRule> Rules { get; init; } = new();
    public List<string> Columns { get; init; } = new();

    /// <summary>Duplicate grouping code: "off", "similar", "exact" or "anyLogger".</summary>
    public string Grouping { get; init; } = "off";

    /// <summary>Group order: <see cref="DuplicateGrouper.SortFirstSeen"/> or <see cref="DuplicateGrouper.SortByCount"/>.</summary>
    public string GroupSort { get; init; } = DuplicateGrouper.SortFirstSeen;
}

/// <summary>
/// The saved Explorer views, in the app database under one meta key, so the configuration
/// export/import carries them with everything else. A saved search can contain sensitive
/// text, so the import preview lists views by name and count only. Every read and every
/// write passes through <see cref="Sanitize"/>: a stored value edited by hand, written by
/// an older version or carried in by an imported database cannot put the page into a
/// state the controls cannot show.
/// </summary>
public sealed class SavedViewsSettings
{
    /// <summary>Meta key the views live under; the database import summary reads the same key.</summary>
    public const string Key = "explorer.savedViews";

    public const int MaxViews = 50;
    public const int MaxNameLength = 80;
    private const int MaxTextLength = 2000;
    private const int MaxListItems = 200;
    private const int MaxItemLength = 500;
    private const int MaxRules = 50;

    private readonly AppDatabase? _db;
    private readonly object _lock = new();
    private List<SavedView>? _current;

    public SavedViewsSettings(AppDatabase? db = null)
    {
        _db = db;
        if (db is not null)
            db.Replaced += () =>
            {
                lock (_lock) _current = null;
                Changed?.Invoke();
            };
    }

    public event Action? Changed;

    /// <summary>The views, sorted by name. Sanitized on load, never the raw stored value.</summary>
    public IReadOnlyList<SavedView> Current
    {
        get { lock (_lock) return _current ??= Load(); }
    }

    /// <summary>Saves a view under its name, replacing a view of the same name (case-insensitive).</summary>
    public IReadOnlyList<SavedView> Save(SavedView view)
    {
        var clean = Sanitize([view]);
        if (clean.Count == 0) return Current;
        var views = Current
            .Where(v => !string.Equals(v.Name, clean[0].Name, StringComparison.OrdinalIgnoreCase))
            .Append(clean[0])
            .ToList();
        return Store(views);
    }

    /// <summary>Renames a view; a name already taken by another view replaces that view.</summary>
    public IReadOnlyList<SavedView> Rename(string name, string newName)
    {
        var existing = Current.FirstOrDefault(v =>
            string.Equals(v.Name, name, StringComparison.OrdinalIgnoreCase));
        if (existing is null) return Current;
        var renamed = Sanitize([existing with { Name = newName }]);
        if (renamed.Count == 0) return Current;
        var views = Current
            .Where(v => !string.Equals(v.Name, existing.Name, StringComparison.OrdinalIgnoreCase) &&
                        !string.Equals(v.Name, renamed[0].Name, StringComparison.OrdinalIgnoreCase))
            .Append(renamed[0])
            .ToList();
        return Store(views);
    }

    public IReadOnlyList<SavedView> Delete(string name) =>
        Store(Current.Where(v =>
            !string.Equals(v.Name, name, StringComparison.OrdinalIgnoreCase)).ToList());

    private IReadOnlyList<SavedView> Store(List<SavedView> views)
    {
        var clean = Sanitize(views);
        lock (_lock)
        {
            _db?.SetMeta(Key, JsonSerializer.Serialize(clean));
            _current = clean;
        }
        Changed?.Invoke();
        return clean;
    }

    private List<SavedView> Load()
    {
        try
        {
            if (_db?.GetMeta(Key) is { Length: > 0 } json)
                return Parse(json);
        }
        catch (Exception ex) when (ex is JsonException or Microsoft.Data.Sqlite.SqliteException)
        {
            // An unreadable stored value must not stop the page from opening: no views.
        }
        return new List<SavedView>();
    }

    /// <summary>
    /// Parses the stored JSON tolerantly: unknown and legacy fields are ignored, an entry
    /// that does not parse is dropped without losing the others, and the result is sanitized.
    /// </summary>
    public static List<SavedView> Parse(string json)
    {
        var views = new List<SavedView?>();
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return new List<SavedView>();
            foreach (var element in doc.RootElement.EnumerateArray())
            {
                try { views.Add(element.Deserialize<SavedView>()); }
                catch (JsonException) { /* one broken entry does not lose the rest */ }
            }
        }
        catch (JsonException)
        {
            return new List<SavedView>();
        }
        return Sanitize(views);
    }

    /// <summary>
    /// Brings views into the state the page can apply: trimmed non-empty unique names
    /// (first one wins), bounded text and lists, known columns only, valid grouping codes.
    /// </summary>
    public static List<SavedView> Sanitize(IEnumerable<SavedView?> views)
    {
        var knownColumns = LogColumns.Optional.Select(c => c.Key).ToHashSet(StringComparer.Ordinal);
        var result = new List<SavedView>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var view in views)
        {
            if (view is null || result.Count >= MaxViews) continue;
            var name = Trim(view.Name, MaxNameLength);
            if (name.Length == 0 || !names.Add(name)) continue;

            result.Add(new SavedView
            {
                Name = name,
                Text = TrimOrNull(view.Text),
                Message = TrimOrNull(view.Message),
                Logger = TrimOrNull(view.Logger),
                Levels = CleanList(view.Levels),
                Environments = CleanList(view.Environments),
                Companies = CleanList(view.Companies),
                ExcludedLoggers = CleanList(view.ExcludedLoggers),
                Rules = ((List<SavedViewRule>?)view.Rules ?? new List<SavedViewRule>())
                    .Where(r => r is not null)
                    .Take(MaxRules)
                    .Select(r => new SavedViewRule
                    {
                        Mode = string.Equals(r.Mode, "exclude", StringComparison.OrdinalIgnoreCase)
                            ? "exclude" : "include",
                        Text = Trim(r.Text, MaxTextLength),
                        CaseSensitive = r.CaseSensitive,
                        UseRegex = r.UseRegex,
                    })
                    .ToList(),
                Columns = CleanList(view.Columns).Where(knownColumns.Contains).ToList(),
                Grouping = view.Grouping == "off" || DuplicateGrouper.KeyForCode(view.Grouping ?? "") is not null
                    ? view.Grouping! : "off",
                GroupSort = view.GroupSort == DuplicateGrouper.SortByCount
                    ? view.GroupSort : DuplicateGrouper.SortFirstSeen,
            });
        }

        return result.OrderBy(v => v.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static string Trim(string? value, int max)
    {
        var text = (value ?? "").Trim();
        return text.Length <= max ? text : text[..max].TrimEnd();
    }

    private static string? TrimOrNull(string? value)
    {
        var text = Trim(value, MaxTextLength);
        return text.Length == 0 ? null : text;
    }

    private static List<string> CleanList(List<string>? values) =>
        (values ?? new List<string>())
            .Select(v => Trim(v, MaxItemLength))
            .Where(v => v.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(MaxListItems)
            .ToList();
}
