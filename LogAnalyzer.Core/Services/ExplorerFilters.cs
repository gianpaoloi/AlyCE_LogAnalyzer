using LogAnalyzer.Models;
using LogAnalyzer.Models.Query;

namespace LogAnalyzer.Services;

/// <summary>
/// The Explorer's filter, built from the session state so that other pages (Log analysis) can work on exactly the
/// same rows the Explorer shows. The time window is not part of it: the Explorer applies its window on top of the
/// query result, and so does every other page.
/// </summary>
public static class ExplorerFilters
{
    /// <summary>The filter the Explorer runs for a parsed query (or none).</summary>
    public static LogFilter Build(SessionState state, QueryNode? query)
    {
        var f = new LogFilter { Query = query, Logger = state.ExplorerLogger };
        f.ExcludedLoggers.AddRange(state.ExplorerExcludedLoggers);
        foreach (var l in state.ExplorerLevels) f.Levels.Add(l);
        foreach (var ev in state.ExplorerEnvironments) f.Environments.Add(ev);
        foreach (var co in state.ExplorerCompanies) f.Companies.Add(co);

        // The Message box is a plain, case-insensitive include; the Advanced rules narrow it further.
        if (!string.IsNullOrWhiteSpace(state.ExplorerMessage))
            f.MessageRules.Add(new MessageRule { Text = state.ExplorerMessage });
        f.MessageRules.AddRange(state.ExplorerMessageRules);
        return f;
    }

    /// <summary>True when the Explorer shows every loaded row: no query, no facet, no message rule, no logger filter.</summary>
    public static bool IsEmpty(SessionState state) =>
        string.IsNullOrWhiteSpace(state.ExplorerText)
        && string.IsNullOrWhiteSpace(state.ExplorerMessage)
        && state.ExplorerMessageRules.Count == 0
        && string.IsNullOrWhiteSpace(state.ExplorerLogger)
        && state.ExplorerExcludedLoggers.Count == 0
        && !state.ExplorerLevels.Any()
        && !state.ExplorerEnvironments.Any()
        && !state.ExplorerCompanies.Any();
}
