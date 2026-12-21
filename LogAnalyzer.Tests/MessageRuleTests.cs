using System.Diagnostics;
using LogAnalyzer.Models;
using LogAnalyzer.Models.Query;
using Xunit;

namespace LogAnalyzer.Tests;

public class MessageRuleTests
{
    [Fact]
    public void Plain_text_is_case_insensitive_by_default()
    {
        var rule = new MessageRule { Text = "timeout" };

        Assert.True(rule.Matches("Connection TIMEOUT after 30s"));
        Assert.False(rule.Matches("all good"));
    }

    [Fact]
    public void Match_case_makes_plain_text_case_sensitive()
    {
        var rule = new MessageRule { Text = "Timeout", CaseSensitive = true };

        Assert.True(rule.Matches("Timeout reached"));
        Assert.False(rule.Matches("timeout reached"));
    }

    [Fact]
    public void Regex_is_used_when_enabled()
    {
        var rule = new MessageRule { Text = @"^Order \d+ failed", UseRegex = true };

        Assert.True(rule.Matches("Order 42 failed: stock"));
        Assert.False(rule.Matches("Order X failed"));
    }

    [Fact]
    public void Regex_is_case_insensitive_unless_match_case_is_on()
    {
        var loose = new MessageRule { Text = "error \\d", UseRegex = true };
        var strict = new MessageRule { Text = "error \\d", UseRegex = true, CaseSensitive = true };

        Assert.True(loose.Matches("ERROR 7"));
        Assert.False(strict.Matches("ERROR 7"));
    }

    [Fact]
    public void A_bad_regex_is_reported_inactive_and_matches_nothing()
    {
        var rule = new MessageRule { Text = "(unclosed", UseRegex = true };

        Assert.NotNull(rule.Error);
        Assert.False(rule.IsActive);
        Assert.False(rule.Matches("(unclosed"));
    }

    [Fact]
    public void Editing_the_pattern_recompiles_it()
    {
        var rule = new MessageRule { Text = "(open", UseRegex = true };
        Assert.NotNull(rule.Error);

        rule.Text = "open";

        Assert.Null(rule.Error);
        Assert.True(rule.Matches("open door"));
    }

    [Fact]
    public void Blank_text_is_inactive()
    {
        var rule = new MessageRule { Text = "   " };

        Assert.False(rule.IsActive);
        Assert.False(rule.Matches("anything"));
    }
}

public class LogFilterMessageRulesTests
{
    private static LogEntry Entry(string message) => new() { Level = "INFO", Message = message };

    [Fact]
    public void Every_include_rule_must_match()
    {
        var filter = new LogFilter();
        filter.MessageRules.Add(new MessageRule { Text = "payment" });
        filter.MessageRules.Add(new MessageRule { Text = "timeout" });

        Assert.True(filter.Matches(Entry("payment gateway timeout")));
        Assert.False(filter.Matches(Entry("payment accepted")));
        Assert.False(filter.Matches(Entry("cache timeout")));
    }

    [Fact]
    public void An_exclude_rule_hides_any_row_it_matches()
    {
        var filter = new LogFilter();
        filter.MessageRules.Add(new MessageRule { Mode = MessageFilterMode.Exclude, Text = "heartbeat" });

        Assert.False(filter.Matches(Entry("heartbeat ok")));
        Assert.True(filter.Matches(Entry("order saved")));
    }

    [Fact]
    public void Includes_and_excludes_work_together()
    {
        var filter = new LogFilter();
        filter.MessageRules.Add(new MessageRule { Text = "order" });
        filter.MessageRules.Add(new MessageRule { Mode = MessageFilterMode.Exclude, Text = "retry", CaseSensitive = true });

        Assert.True(filter.Matches(Entry("order 1 saved")));
        Assert.True(filter.Matches(Entry("order 2 RETRY later")));
        Assert.False(filter.Matches(Entry("order 3 retry later")));
        Assert.False(filter.Matches(Entry("invoice saved")));
    }

    [Fact]
    public void Inactive_and_invalid_rules_are_ignored()
    {
        var filter = new LogFilter();
        filter.MessageRules.Add(new MessageRule { Text = "  " });
        filter.MessageRules.Add(new MessageRule { Text = "(broken", UseRegex = true });
        filter.MessageRules.Add(new MessageRule { Mode = MessageFilterMode.Exclude, Text = "(broken", UseRegex = true });

        Assert.True(filter.Matches(Entry("anything at all")));
    }

    [Fact]
    public void Several_logger_prefixes_match_any_of_them()
    {
        var filter = new LogFilter();
        filter.LoggerPrefixes.Add("A.Services.Requests");
        filter.LoggerPrefixes.Add("A.Biz");

        Assert.True(filter.Matches(new LogEntry { Logger = "A.Services.Requests.Api" }));
        Assert.True(filter.Matches(new LogEntry { Logger = "A.Biz" }));
        Assert.False(filter.Matches(new LogEntry { Logger = "A.Services.Cache" }));
        Assert.False(filter.Matches(new LogEntry { Logger = "A.BizExtra" }));
    }
}

public class CompiledMessageRuleTests
{
    [Fact]
    public void A_pathological_regex_runs_on_the_non_backtracking_engine_and_does_not_hang()
    {
        // (a+)+$ on a near-miss is catastrophic on the classic engine; NonBacktracking
        // answers in linear time, so no timeout is counted either.
        var rule = new MessageRule { Text = "(a+)+$", UseRegex = true };
        var compiled = rule.Compile();
        var stats = new QueryEvaluationStats();
        var message = new string('a', 40) + "b";

        var stopwatch = Stopwatch.StartNew();
        Assert.False(compiled.Matches(message, stats));
        stopwatch.Stop();

        Assert.False(compiled.UsedFallbackEngine);
        Assert.Equal(0, stats.RegexTimeouts);
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(5),
                    $"took {stopwatch.ElapsedMilliseconds} ms");
    }

    [Fact]
    public void A_fallback_regex_timeout_is_counted_not_silent()
    {
        // The lookahead forces the classic engine, where the per-match timeout bounds the
        // catastrophic pattern — and the timeout is reported through the stats, exactly
        // like a query-language regex, instead of silently reading as a non-match.
        var rule = new MessageRule { Text = "(?=a)(a+)+$", UseRegex = true };
        var compiled = rule.Compile();
        var stats = new QueryEvaluationStats();

        Assert.True(compiled.UsedFallbackEngine);
        Assert.False(compiled.Matches(new string('a', 40) + "b", stats));
        Assert.Equal(1, stats.RegexTimeouts);
    }

    [Fact]
    public void Editing_a_rule_does_not_change_a_snapshot_already_captured()
    {
        var rule = new MessageRule { Text = "timeout", Mode = MessageFilterMode.Exclude };
        var snapshot = rule.Compile();

        rule.Text = "heartbeat";
        rule.Mode = MessageFilterMode.Include;

        // The snapshot still describes the rule as the scan captured it…
        Assert.Equal("timeout", snapshot.Text);
        Assert.Equal(MessageFilterMode.Exclude, snapshot.Mode);
        Assert.True(snapshot.Matches("connection timeout"));
        Assert.False(snapshot.Matches("heartbeat ok"));

        // …while the rule itself follows the edit, recompiling once.
        Assert.True(rule.Matches("heartbeat ok"));
        Assert.NotSame(snapshot, rule.Compile());
        Assert.Same(rule.Compile(), rule.Compile());
    }

    [Fact]
    public void A_filter_snapshot_ignores_later_rule_edits()
    {
        var rule = new MessageRule { Text = "timeout" };
        var filter = new LogFilter();
        filter.MessageRules.Add(rule);
        var snapshot = filter.Snapshot();

        rule.Text = "heartbeat";
        filter.MessageRules.Add(new MessageRule { Text = "payment" });

        var entry = new LogEntry { Level = "INFO", Message = "connection timeout" };
        Assert.True(snapshot.Matches(entry));
        Assert.False(filter.Matches(entry));
    }

    [Fact]
    public async Task Concurrent_evaluation_survives_concurrent_rule_edits()
    {
        var rule = new MessageRule { Text = "timeout|heartbeat", UseRegex = true };
        var filter = new LogFilter();
        filter.MessageRules.Add(rule);
        var snapshot = filter.Snapshot();
        var entry = new LogEntry { Level = "INFO", Message = "connection timeout after 30s" };

        // Parallel scan chunks evaluating the snapshot while the "UI" keeps editing the
        // live rule: no crash, no torn pattern, and the snapshot's answer never changes.
        var editing = Task.Run(() =>
        {
            for (var i = 0; i < 2_000; i++)
            {
                rule.Text = i % 2 == 0 ? "heartbeat" : "timeout|heartbeat";
                rule.CaseSensitive = i % 3 == 0;
                rule.Mode = i % 2 == 0 ? MessageFilterMode.Exclude : MessageFilterMode.Include;
            }
        });
        var scanning = Task.Run(() =>
        {
            for (var i = 0; i < 2_000; i++)
                Assert.True(snapshot.Matches(entry));
        });

        await Task.WhenAll(editing, scanning);
    }
}
