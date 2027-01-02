using LogAnalyzer.Services.Storage;

namespace LogAnalyzer.Services.Ai;

/// <summary>
/// The system prompts the AI features send, by name. The built-in text is the one compiled into the app. At start-up
/// it is copied into the app database (table <c>ai_prompt</c>, see <see cref="AiPromptRepository"/>), and the database
/// copy is what gets sent, so a prompt can be changed there. Edits take effect at the next start.
/// </summary>
public static class AiPrompts
{
    public const string Cluster = "cluster";
    public const string Overview = "overview";
    public const string Spike = "spike";
    public const string Incident = "incident";
    public const string Query = "query";
    public const string SearchQuery = "searchquery";
    public const string SearchRule = "searchrule";
    public const string Issue = "issue";
    public const string Entry = "entry";
    public const string Triage = "triage";
    public const string Analysis = "analysis";

    /// <summary>The built-in prompts, by name.</summary>
    public static IReadOnlyDictionary<string, string> Defaults { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        [Cluster] = AiAssistant.SystemPrompt,
        [Overview] = AiFeatures.OverviewSystemPrompt,
        [Spike] = AiFeatures.SpikeSystemPrompt,
        [Incident] = AiFeatures.IncidentSystemPrompt,
        [Query] = AiFeatures.QuerySystemPrompt,
        [SearchQuery] = AiFeatures.SearchQuerySystemPrompt,
        [SearchRule] = AiFeatures.SearchRuleSystemPrompt,
        [Issue] = AiFeatures.IssueSystemPrompt,
        [Entry] = AiLogAnalysis.EntrySystemPrompt,
        [Triage] = AiLogAnalysis.TriageSystemPrompt,
        [Analysis] = AiFeatures.AnalysisSystemPrompt,
    };

    private static IReadOnlyDictionary<string, string>? _stored;

    /// <summary>The built-in prompts as rows, ready to be copied into the database.</summary>
    public static IReadOnlyList<TextRow> DefaultRows() =>
        Defaults.Select(p => new TextRow(p.Key, "en", p.Value)).ToList();

    /// <summary>Uses the prompts read from the database. Call once at start-up; empty rows keep the built-in text.</summary>
    public static void UseStored(IReadOnlyList<TextRow> rows)
    {
        if (rows.Count == 0) return;
        _stored = rows.Where(r => r.Lang == "en").ToDictionary(r => r.Key, r => r.Text, StringComparer.Ordinal);
    }

    /// <summary>The prompt to send under <paramref name="name"/>: the stored text when there is one, else the built-in text.</summary>
    public static string Text(string name) =>
        _stored is not null && _stored.TryGetValue(name, out var stored) ? stored : Defaults[name];
}
