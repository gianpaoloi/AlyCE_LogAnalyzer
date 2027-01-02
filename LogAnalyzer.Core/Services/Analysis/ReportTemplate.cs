using System.Text.Json;
using LogAnalyzer.Services.Storage;
using LogAnalyzer.Models;

namespace LogAnalyzer.Services.Analysis;

/// <summary>The sections a log analysis report can contain. The order of <see cref="All"/> is the order in the file.</summary>
public static class ReportSections
{
    public const string Summary = "summary";
    public const string Levels = "levels";
    public const string Timeline = "timeline";
    public const string Problems = "problems";
    public const string Samples = "samples";
    public const string Answer = "answer";

    public static readonly IReadOnlyList<string> All = [Summary, Levels, Timeline, Problems, Samples, Answer];
}

/// <summary>
/// A named choice of report sections and limits. Plain data, stored as JSON in the app database.
/// The template never holds log content: it only says what the report includes.
/// </summary>
public sealed record ReportTemplate
{
    public const int DefaultMaxProblems = 20;
    public const int DefaultMaxSamples = 50;

    public string Name { get; init; } = "";

    /// <summary>The heading of the report. Empty means the app's default title.</summary>
    public string Title { get; init; } = "";

    /// <summary>The included sections, as <see cref="ReportSections"/> codes.</summary>
    public List<string> Sections { get; init; } = new();

    /// <summary>
    /// The log levels the report includes, as <see cref="LogLevels.Series"/> codes. Applies to the levels table,
    /// the hourly volume, the problems and the sample lines. Empty means every level.
    /// </summary>
    public List<string> Levels { get; init; } = new(ReportLevels.All);

    /// <summary>How many problem groups the problems section lists.</summary>
    public int MaxProblems { get; init; } = DefaultMaxProblems;

    /// <summary>How many warning and error lines the samples section lists.</summary>
    public int MaxSamples { get; init; } = DefaultMaxSamples;

    /// <summary>The template offered when nothing has been saved yet.</summary>
    public static ReportTemplate Standard { get; } = new()
    {
        Name = "Standard",
        Title = "",
        Sections = [ReportSections.Summary, ReportSections.Levels, ReportSections.Timeline,
                    ReportSections.Problems, ReportSections.Samples],
        Levels = [.. ReportLevels.All],
        MaxProblems = DefaultMaxProblems,
        MaxSamples = DefaultMaxSamples,
    };
}

/// <summary>
/// The saved report templates, in the app database under one meta key, so the configuration export and import
/// carry them with everything else. Every read and every write passes through <see cref="Sanitize"/>, so a stored
/// value edited by hand or written by a different version cannot produce a report the page cannot show.
/// </summary>
public sealed class ReportTemplateSettings
{
    public const string Key = "analysis.reportTemplates";

    public const int MaxTemplates = 50;
    public const int MaxNameLength = 80;
    public const int MaxTitleLength = 200;
    public const int MaxLimit = 500;

    private readonly AppDatabase? _db;
    private readonly object _lock = new();
    private List<ReportTemplate>? _saved;

    public ReportTemplateSettings(AppDatabase? db = null)
    {
        _db = db;
        if (db is not null)
            db.Replaced += () =>
            {
                lock (_lock) _saved = null;
                Changed?.Invoke();
            };
    }

    public event Action? Changed;

    /// <summary>The templates the user saved, sorted by name. Empty until one is saved.</summary>
    public IReadOnlyList<ReportTemplate> Saved
    {
        get { lock (_lock) return _saved ??= Load(); }
    }

    /// <summary>The templates to offer: the saved ones, or the standard template when none is saved.</summary>
    public IReadOnlyList<ReportTemplate> Available
    {
        get
        {
            var saved = Saved;
            return saved.Count == 0 ? new List<ReportTemplate> { ReportTemplate.Standard } : saved;
        }
    }

    /// <summary>Saves a template under its name, replacing a template of the same name (case-insensitive).</summary>
    public IReadOnlyList<ReportTemplate> Save(ReportTemplate template)
    {
        var clean = Sanitize([template]);
        if (clean.Count == 0) return Saved;
        var templates = Saved
            .Where(t => !string.Equals(t.Name, clean[0].Name, StringComparison.OrdinalIgnoreCase))
            .Append(clean[0])
            .ToList();
        return Store(templates);
    }

    public IReadOnlyList<ReportTemplate> Delete(string name) =>
        Store(Saved.Where(t => !string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase)).ToList());

    private IReadOnlyList<ReportTemplate> Store(List<ReportTemplate> templates)
    {
        var clean = Sanitize(templates);
        lock (_lock)
        {
            _db?.SetMeta(Key, JsonSerializer.Serialize(clean));
            _saved = clean;
        }
        Changed?.Invoke();
        return clean;
    }

    private List<ReportTemplate> Load()
    {
        try
        {
            if (_db?.GetMeta(Key) is { Length: > 0 } json)
                return Parse(json);
        }
        catch (Exception ex) when (ex is JsonException or Microsoft.Data.Sqlite.SqliteException)
        {
            // An unreadable stored value must not stop the page from opening: no saved templates.
        }
        return new List<ReportTemplate>();
    }

    /// <summary>
    /// Parses the stored JSON tolerantly: unknown fields are ignored and an entry that does not parse is dropped
    /// without losing the others. The result is sanitized.
    /// </summary>
    public static List<ReportTemplate> Parse(string json)
    {
        var templates = new List<ReportTemplate?>();
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return new List<ReportTemplate>();
            foreach (var element in doc.RootElement.EnumerateArray())
            {
                try { templates.Add(element.Deserialize<ReportTemplate>()); }
                catch (JsonException) { /* one broken entry does not lose the rest */ }
            }
        }
        catch (JsonException)
        {
            return new List<ReportTemplate>();
        }
        return Sanitize(templates);
    }

    /// <summary>
    /// Brings templates into a state the page can show: trimmed, non-empty, unique names (the first one wins),
    /// bounded text, known section codes only in report order, and limits inside their range.
    /// </summary>
    public static List<ReportTemplate> Sanitize(IEnumerable<ReportTemplate?> templates)
    {
        var result = new List<ReportTemplate>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var t in templates)
        {
            if (t is null) continue;
            var name = Trim(t.Name, MaxNameLength);
            if (name.Length == 0 || !names.Add(name)) continue;

            var sections = ReportSections.All
                .Where(s => t.Sections is not null && t.Sections.Contains(s, StringComparer.Ordinal))
                .ToList();

            result.Add(new ReportTemplate
            {
                Name = name,
                Title = Trim(t.Title, MaxTitleLength),
                Sections = sections,
                Levels = ReportLevels.Normalize(t.Levels),
                MaxProblems = Math.Clamp(t.MaxProblems, 0, MaxLimit),
                MaxSamples = Math.Clamp(t.MaxSamples, 0, MaxLimit),
            });
            if (result.Count == MaxTemplates) break;
        }
        return result.OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static string Trim(string? text, int max)
    {
        var value = (text ?? "").Trim();
        return value.Length <= max ? value : value[..max];
    }
}

/// <summary>The log levels a report can include, in report order.</summary>
public static class ReportLevels
{
    public static readonly IReadOnlyList<string> All = [LogLevels.Debug, LogLevels.Info, LogLevels.Warn, LogLevels.Error, LogLevels.Other];

    /// <summary>
    /// The levels from <paramref name="levels"/> that are known, in report order. Nothing known (or nothing at all)
    /// means every level: a report with no level would be empty by mistake.
    /// </summary>
    public static List<string> Normalize(IEnumerable<string?>? levels)
    {
        var chosen = levels is null ? new HashSet<string>(StringComparer.Ordinal)
            : levels.Where(l => l is not null).ToHashSet(StringComparer.Ordinal);
        var result = All.Where(chosen.Contains).ToList();
        return result.Count == 0 ? new List<string>(All) : result;
    }
}
