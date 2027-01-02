using System.Text.Json;
using LogAnalyzer.Services.Storage;

namespace LogAnalyzer.Services.Analysis;

/// <summary>A question the user chose to keep, with the title they gave it (or a title taken from the text).</summary>
public sealed record SavedPrompt(string Id, string Title, string Text);

public enum SaveStatus
{
    /// <summary>A new prompt was stored.</summary>
    Saved,
    /// <summary>The same text was already stored: its title was replaced and it moved to the top.</summary>
    Updated,
    /// <summary>Nothing to store: the text was empty or blank.</summary>
    Empty,
    /// <summary>The list already holds <see cref="SavedPrompts.MaxEntries"/> prompts; nothing was changed.</summary>
    Full,
}

public sealed record SaveResult(SaveStatus Status, SavedPrompt? Prompt);

/// <summary>
/// The questions the user asked in the Log analysis page and chose to keep, most recently saved first.
/// Nothing is kept automatically: a question is stored only when the user presses Save. Only the typed text and
/// the title are kept, never an answer and never log lines. Stored as a JSON array under one app_meta key. Every
/// read and write passes through <see cref="Sanitize"/>, so a value edited by hand cannot put the page into a
/// state it cannot show.
/// </summary>
public sealed class SavedPrompts
{
    public const string Key = "analysis.savedPrompts";

    /// <summary>
    /// Earlier builds stored every question here without asking. The value is cleared the first time the list
    /// is read, because those questions were never chosen by the user.
    /// </summary>
    private const string LegacyKey = "analysis.promptHistory";

    public const int MaxEntries = 50;
    public const int MaxPromptChars = 1_000;
    public const int MaxTitleChars = 120;
    public const int DefaultTitleChars = 60;
    private const int MaxIdChars = 64;

    private readonly AppDatabase? _db;
    private readonly object _lock = new();
    private List<SavedPrompt>? _current;

    public SavedPrompts(AppDatabase? db = null)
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

    /// <summary>The saved prompts, most recently saved first.</summary>
    public IReadOnlyList<SavedPrompt> Current
    {
        get { lock (_lock) return _current ??= Load(); }
    }

    /// <summary>
    /// Stores a question with the given title. A blank title is replaced by <see cref="SuggestTitle"/>. A text that
    /// is already stored keeps its id, takes the new title and moves to the top; the comparison ignores case and
    /// surrounding spaces.
    /// </summary>
    public SaveResult Save(string? text, string? title)
    {
        var prompt = Clean(text);
        if (prompt.Length == 0) return new SaveResult(SaveStatus.Empty, null);

        var list = Current.ToList();
        var name = CleanTitle(title, prompt);
        var existing = list.FindIndex(p => Same(p.Text, prompt));
        if (existing >= 0)
        {
            var updated = list[existing] with { Title = name };
            list.RemoveAt(existing);
            list.Insert(0, updated);
            Store(list);
            return new SaveResult(SaveStatus.Updated, updated);
        }

        if (list.Count >= MaxEntries) return new SaveResult(SaveStatus.Full, null);
        var added = new SavedPrompt(NewId(), name, prompt);
        list.Insert(0, added);
        Store(list);
        return new SaveResult(SaveStatus.Saved, added);
    }

    /// <summary>Deletes one saved prompt. An unknown id changes nothing.</summary>
    public IReadOnlyList<SavedPrompt> Remove(string id) =>
        Store(Current.Where(p => p.Id != id).ToList());

    /// <summary>The title used when the user leaves the title blank: the text in one line, cut to <see cref="DefaultTitleChars"/>.</summary>
    public static string SuggestTitle(string? text)
    {
        var line = string.Join(' ', (text ?? "").Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)).Trim();
        return line.Length <= DefaultTitleChars ? line : line[..DefaultTitleChars] + "...";
    }

    private IReadOnlyList<SavedPrompt> Store(List<SavedPrompt> prompts)
    {
        var clean = Sanitize(prompts);
        lock (_lock)
        {
            _db?.SetMeta(Key, JsonSerializer.Serialize(clean.Select(p => new { id = p.Id, title = p.Title, text = p.Text })));
            _current = clean;
        }
        Changed?.Invoke();
        return clean;
    }

    private List<SavedPrompt> Load()
    {
        try
        {
            ClearLegacyHistory();
            if (_db?.GetMeta(Key) is { Length: > 0 } json)
                return Parse(json);
        }
        catch (Exception ex) when (ex is JsonException or Microsoft.Data.Sqlite.SqliteException)
        {
            // An unreadable stored value must not stop the page from opening: an empty list.
        }
        return new List<SavedPrompt>();
    }

    private void ClearLegacyHistory()
    {
        if (_db?.GetMeta(LegacyKey) is { Length: > 0 } old && old != "[]")
            _db.SetMeta(LegacyKey, "[]");
    }

    /// <summary>Parses the stored JSON. A value that is not a list of prompts gives an empty list.</summary>
    public static List<SavedPrompt> Parse(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return new List<SavedPrompt>();
            var items = new List<SavedPrompt?>();
            foreach (var element in doc.RootElement.EnumerateArray())
            {
                if (element.ValueKind != JsonValueKind.Object) continue;
                items.Add(new SavedPrompt(Text(element, "id") ?? "", Text(element, "title") ?? "", Text(element, "text") ?? ""));
            }
            return Sanitize(items);
        }
        catch (JsonException)
        {
            return new List<SavedPrompt>();
        }
    }

    /// <summary>
    /// Brings the list into a state the page can show: trimmed, non-empty text, no repeated text (the first,
    /// most recent, one wins), no repeated or unusable id (a new id is given), a title in every entry, at most
    /// <see cref="MaxEntries"/>.
    /// </summary>
    public static List<SavedPrompt> Sanitize(IEnumerable<SavedPrompt?> prompts)
    {
        var result = new List<SavedPrompt>();
        var ids = new HashSet<string>();
        foreach (var prompt in prompts)
        {
            if (prompt is null) continue;
            var text = Clean(prompt.Text);
            if (text.Length == 0 || result.Any(p => Same(p.Text, text))) continue;

            var id = prompt.Id.Trim();
            if (id.Length == 0 || id.Length > MaxIdChars || !ids.Add(id)) id = NewId();
            ids.Add(id);

            result.Add(new SavedPrompt(id, CleanTitle(prompt.Title, text), text));
            if (result.Count == MaxEntries) break;
        }
        return result;
    }

    private static string? Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static string CleanTitle(string? title, string text)
    {
        var clean = string.Join(' ', (title ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (clean.Length == 0) clean = SuggestTitle(text);
        return clean.Length <= MaxTitleChars ? clean : clean[..MaxTitleChars];
    }

    private static string Clean(string? prompt)
    {
        var text = (prompt ?? "").Trim();
        return text.Length <= MaxPromptChars ? text : text[..MaxPromptChars];
    }

    private static string NewId() => Guid.NewGuid().ToString("N");

    private static bool Same(string a, string b) =>
        string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);
}
