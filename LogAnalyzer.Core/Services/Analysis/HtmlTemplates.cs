using System.Text.Json;
using System.Text.RegularExpressions;
using LogAnalyzer.Services.Storage;

namespace LogAnalyzer.Services.Analysis;

/// <summary>
/// An HTML template of the report: a whole page with placeholders. The three built-in templates can be edited and
/// restored; the others are the user's own and can be deleted.
/// </summary>
/// <param name="Id">The code: <c>standard</c>, <c>print</c>, <c>compact</c>, or <c>custom-…</c> for the user's own.</param>
/// <param name="Name">The name of a user's own template. Empty for a built-in one, whose name the page translates.</param>
/// <param name="Html">The page, with its placeholders.</param>
/// <param name="BuiltIn">True for the three built-in templates.</param>
/// <param name="Customised">True when a built-in template has been edited and differs from its default.</param>
public sealed record HtmlTemplate(string Id, string Name, string Html, bool BuiltIn, bool Customised);

/// <summary>One reason a template cannot be saved: <see cref="Code"/> is translated by the page, <see cref="Detail"/> is the text that caused it.</summary>
public sealed record HtmlTemplateIssue(string Code, string Detail = "");

public enum HtmlTemplateSaveStatus { Saved, Invalid, NameRequired, NameTaken, Full }

public sealed record HtmlTemplateSaveResult(HtmlTemplateSaveStatus Status, HtmlTemplate? Template = null, IReadOnlyList<HtmlTemplateIssue>? Issues = null);

/// <summary>
/// The rules of an HTML template and the filling of its placeholders. A template is a full page. The app supplies
/// the values, already escaped, and adds the security header (CSP, charset, referrer) itself, so a template cannot
/// remove it. A template may not contain scripts, event handlers, external resources, frames or forms.
/// </summary>
public static class HtmlTemplates
{
    public const string Standard = "standard";
    public const string Print = "print";
    public const string Compact = "compact";

    public static readonly IReadOnlyList<string> BuiltInIds = [Standard, Print, Compact];

    /// <summary>The placeholders a template may use. Any other <c>{{name}}</c> is refused, so a typo is caught on save.</summary>
    public static readonly IReadOnlyList<string> Placeholders = ["lang", "title", "meta", "warning", "body", "footer"];

    public const int MaxHtmlLength = 100_000;

    private static readonly Regex PlaceholderPattern = new(@"\{\{\s*([A-Za-z_]+)\s*\}\}", RegexOptions.CultureInvariant);

    /// <summary>The patterns a template may not contain, with the code the page shows for each.</summary>
    private static readonly (Regex Pattern, string Code)[] Forbidden =
    [
        (new(@"<\s*script\b", RegexOptions.IgnoreCase), "script"),
        (new(@"<\s*/?\s*(iframe|frame|frameset|object|embed|applet|link|base|form|meta|import)\b", RegexOptions.IgnoreCase), "element"),
        (new(@"[\s""'/]on[a-z]+\s*=", RegexOptions.IgnoreCase), "handler"),
        (new(@"(javascript|vbscript)\s*:", RegexOptions.IgnoreCase), "scheme"),
        (new(@"https?:\/\/|(src|href|action|poster|srcset)\s*=\s*[""']?\s*\/\/", RegexOptions.IgnoreCase), "external"),
        (new(@"url\s*\(|@import|expression\s*\(", RegexOptions.IgnoreCase), "css"),
    ];

    /// <summary>The built-in id for a code in any letter case, or null when the code is not a built-in one.</summary>
    public static string? CanonicalBuiltIn(string? id)
    {
        var code = id?.Trim();
        return BuiltInIds.FirstOrDefault(b => string.Equals(b, code, StringComparison.OrdinalIgnoreCase));
    }

    public static bool IsBuiltIn(string? id) => CanonicalBuiltIn(id) is not null;

    /// <summary>The default page of a built-in template: its stylesheet in a full page with every placeholder.</summary>
    public static string BuiltInHtml(string id) => Shell(AnalysisReportRenderers.BuiltInCss(CanonicalBuiltIn(id) ?? Standard));

    private static string Shell(string css) =>
        "<!DOCTYPE html>\n" +
        "<html lang=\"{{lang}}\"><head><title>{{title}}</title><style>" + css + "</style></head>\n" +
        "<body>\n" +
        "<header><h1>{{title}}</h1><p class=\"meta\">{{meta}}</p>{{warning}}</header>\n" +
        "{{body}}\n" +
        "<footer><p>{{footer}}</p></footer>\n" +
        "</body></html>\n";

    /// <summary>
    /// Every problem that stops a template from being saved. An empty list means the template is valid.
    /// </summary>
    public static IReadOnlyList<HtmlTemplateIssue> Validate(string? html)
    {
        var issues = new List<HtmlTemplateIssue>();
        if (string.IsNullOrWhiteSpace(html))
        {
            issues.Add(new HtmlTemplateIssue("empty"));
            return issues;
        }
        if (html.Length > MaxHtmlLength)
            issues.Add(new HtmlTemplateIssue("tooLong", MaxHtmlLength.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        if (!Regex.IsMatch(html, @"<head\b", RegexOptions.IgnoreCase))
            issues.Add(new HtmlTemplateIssue("noHead"));
        if (!html.Contains("{{body}}", StringComparison.Ordinal))
            issues.Add(new HtmlTemplateIssue("noBody"));

        foreach (Match match in PlaceholderPattern.Matches(html))
        {
            if (!Placeholders.Contains(match.Groups[1].Value))
                issues.Add(new HtmlTemplateIssue("placeholder", Clip(match.Value)));
        }
        foreach (var (pattern, code) in Forbidden)
        {
            var hit = pattern.Match(html);
            if (hit.Success) issues.Add(new HtmlTemplateIssue(code, Clip(hit.Value.Trim())));
        }
        return issues;
    }

    /// <summary>
    /// Replaces each <c>{{name}}</c> with its value, in one pass: a value that itself contains <c>{{…}}</c> is
    /// printed as written, never filled again. A name without a value is left as it is (validation refuses those).
    /// </summary>
    public static string Fill(string html, IReadOnlyDictionary<string, string> values) =>
        PlaceholderPattern.Replace(html, match =>
            values.TryGetValue(match.Groups[1].Value, out var value) ? value : match.Value);

    private static string Clip(string text) => text.Length <= 40 ? text : text[..40] + "…";
}

/// <summary>
/// The report's HTML templates: the three built-in ones, which can be edited and restored, and the user's own.
/// Kept as JSON under one app_meta key. Only edits are stored; a built-in template that was never edited is not.
/// Every read and write passes through <see cref="Sanitize"/>, so a template the rules refuse is never offered.
/// </summary>
public sealed class HtmlTemplateStore
{
    public const string Key = "analysis.htmlTemplates";
    public const int MaxCustom = 20;
    public const int MaxNameLength = 80;

    private readonly AppDatabase? _db;
    private readonly object _lock = new();
    private List<StoredHtmlTemplate>? _stored;

    public HtmlTemplateStore(AppDatabase? db = null)
    {
        _db = db;
        if (db is not null)
            db.Replaced += () =>
            {
                lock (_lock) _stored = null;
                Changed?.Invoke();
            };
    }

    public event Action? Changed;

    private List<StoredHtmlTemplate> Stored
    {
        get { lock (_lock) return _stored ??= Load(); }
    }

    /// <summary>The built-in templates first, in their order, then the user's own by name.</summary>
    public IReadOnlyList<HtmlTemplate> All
    {
        get
        {
            var stored = Stored;
            var builtIns = HtmlTemplates.BuiltInIds.Select(id =>
            {
                var edit = stored.FirstOrDefault(s => s.Id == id);
                return new HtmlTemplate(id, "", edit?.Html ?? HtmlTemplates.BuiltInHtml(id), BuiltIn: true, Customised: edit is not null);
            });
            var own = stored
                .Where(s => !HtmlTemplates.IsBuiltIn(s.Id))
                .OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase)
                .Select(s => new HtmlTemplate(s.Id, s.Name, s.Html, BuiltIn: false, Customised: false));
            return builtIns.Concat(own).ToList();
        }
    }

    /// <summary>The template for a code, in any letter case. An unknown code gives the Standard template.</summary>
    public HtmlTemplate Get(string? id)
    {
        var code = id?.Trim();
        return All.FirstOrDefault(t => string.Equals(t.Id, code, StringComparison.OrdinalIgnoreCase))
            ?? All.First(t => t.Id == HtmlTemplates.Standard);
    }

    /// <summary>
    /// Saves a template. A built-in id replaces that built-in page (the name is ignored). Any other id, or none, is a
    /// user's own template: a new one gets a new id, an existing one is renamed and replaced.
    /// </summary>
    public HtmlTemplateSaveResult Save(string? id, string name, string html)
    {
        var issues = HtmlTemplates.Validate(html);
        var builtIn = HtmlTemplates.CanonicalBuiltIn(id);
        if (builtIn is not null)
        {
            if (issues.Count > 0) return Invalid(issues);
            var stored = Stored.Where(s => s.Id != builtIn).ToList();
            var isDefault = string.Equals(html, HtmlTemplates.BuiltInHtml(builtIn), StringComparison.Ordinal);
            if (!isDefault) stored.Add(new StoredHtmlTemplate(builtIn, "", html));
            Commit(stored);
            return new HtmlTemplateSaveResult(HtmlTemplateSaveStatus.Saved, Get(builtIn));
        }

        var cleanName = CleanName(name);
        if (cleanName.Length == 0) return new HtmlTemplateSaveResult(HtmlTemplateSaveStatus.NameRequired);

        var current = Stored;
        var existingId = id?.Trim();
        var existing = current.FirstOrDefault(s => !HtmlTemplates.IsBuiltIn(s.Id) && s.Id == existingId);
        var own = current.Where(s => !HtmlTemplates.IsBuiltIn(s.Id)).ToList();
        if (own.Any(s => s.Id != existing?.Id && string.Equals(s.Name, cleanName, StringComparison.OrdinalIgnoreCase)))
            return new HtmlTemplateSaveResult(HtmlTemplateSaveStatus.NameTaken);
        if (existing is null && own.Count >= MaxCustom)
            return new HtmlTemplateSaveResult(HtmlTemplateSaveStatus.Full);
        if (issues.Count > 0) return Invalid(issues);

        var newId = existing?.Id ?? "custom-" + Guid.NewGuid().ToString("N")[..8];
        var updated = current.Where(s => s.Id != newId).Append(new StoredHtmlTemplate(newId, cleanName, html)).ToList();
        Commit(updated);
        return new HtmlTemplateSaveResult(HtmlTemplateSaveStatus.Saved, Get(newId));
    }

    /// <summary>Deletes one of the user's own templates. Built-in templates are not deleted. Returns false when nothing was deleted.</summary>
    public bool Delete(string id)
    {
        if (HtmlTemplates.IsBuiltIn(id)) return false;
        var code = id.Trim();
        var current = Stored;
        if (current.All(s => s.Id != code)) return false;
        Commit(current.Where(s => s.Id != code).ToList());
        return true;
    }

    /// <summary>Puts a built-in template back to its default. Returns false when it was already the default.</summary>
    public bool Restore(string id)
    {
        var builtIn = HtmlTemplates.CanonicalBuiltIn(id);
        if (builtIn is null) return false;
        var current = Stored;
        if (current.All(s => s.Id != builtIn)) return false;
        Commit(current.Where(s => s.Id != builtIn).ToList());
        return true;
    }

    private static HtmlTemplateSaveResult Invalid(IReadOnlyList<HtmlTemplateIssue> issues) =>
        new(HtmlTemplateSaveStatus.Invalid, Issues: issues);

    private void Commit(List<StoredHtmlTemplate> templates)
    {
        var clean = Sanitize(templates);
        lock (_lock)
        {
            _db?.SetMeta(Key, JsonSerializer.Serialize(clean));
            _stored = clean;
        }
        Changed?.Invoke();
    }

    private List<StoredHtmlTemplate> Load()
    {
        try
        {
            if (_db?.GetMeta(Key) is { Length: > 0 } json)
                return Parse(json);
        }
        catch (Exception ex) when (ex is JsonException or Microsoft.Data.Sqlite.SqliteException)
        {
            // An unreadable stored value must not stop the page from opening: no stored templates, so the built-in ones.
        }
        return new List<StoredHtmlTemplate>();
    }

    /// <summary>
    /// Reads the stored JSON tolerantly: an entry that does not parse, or whose page the rules refuse, is dropped
    /// without losing the others.
    /// </summary>
    public static List<StoredHtmlTemplate> Parse(string json)
    {
        var entries = new List<StoredHtmlTemplate?>();
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return new List<StoredHtmlTemplate>();
            foreach (var element in doc.RootElement.EnumerateArray())
            {
                try { entries.Add(element.Deserialize<StoredHtmlTemplate>()); }
                catch (JsonException) { /* one broken entry does not lose the rest */ }
            }
        }
        catch (JsonException)
        {
            return new List<StoredHtmlTemplate>();
        }
        return Sanitize(entries);
    }

    /// <summary>
    /// Keeps what the page can show: known built-in ids once each, user templates with a name that is unique and
    /// a page that passes <see cref="HtmlTemplates.Validate"/>, and at most <see cref="MaxCustom"/> of the user's own.
    /// </summary>
    public static List<StoredHtmlTemplate> Sanitize(IEnumerable<StoredHtmlTemplate?> entries)
    {
        var result = new List<StoredHtmlTemplate>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var own = 0;
        foreach (var entry in entries)
        {
            if (entry is null || HtmlTemplates.Validate(entry.Html).Count > 0) continue;
            var builtIn = HtmlTemplates.CanonicalBuiltIn(entry.Id);
            if (builtIn is not null)
            {
                if (ids.Add(builtIn)) result.Add(new StoredHtmlTemplate(builtIn, "", entry.Html));
                continue;
            }
            var name = CleanName(entry.Name);
            var id = entry.Id?.Trim() ?? "";
            if (name.Length == 0 || id.Length == 0 || id.Length > 40 || !names.Add(name) || !ids.Add(id)) continue;
            if (own++ >= MaxCustom) break;
            result.Add(new StoredHtmlTemplate(id, name, entry.Html));
        }
        return result;
    }

    private static string CleanName(string? name)
    {
        var line = string.Join(' ', (name ?? "").Split(['\r', '\n', '\t'], StringSplitOptions.RemoveEmptyEntries)).Trim();
        return line.Length <= MaxNameLength ? line : line[..MaxNameLength].Trim();
    }
}

/// <summary>One stored template: an edited built-in page (empty name) or one of the user's own.</summary>
public sealed record StoredHtmlTemplate(string Id, string Name, string Html);
