using LogAnalyzer.Models;
using LogAnalyzer.Models.Query;
using Xunit;

namespace LogAnalyzer.Tests;

/// <summary>
/// The search-box query language. The compatibility cases matter most: text without syntax
/// must keep behaving exactly as the box always has — one phrase in the message.
/// </summary>
public class LogQueryParserTests
{
    private static LogEntry Entry(
        string message = "disk full on volume C",
        string level = "ERROR",
        string? env = "PROD",
        string? company = "ACME",
        string logger = "App.Payments",
        string? cid = "abc123") => new()
        {
            Time = new DateTime(2026, 7, 8, 10, 0, 0),
            Level = level,
            Environment = env,
            Company = company,
            Logger = logger,
            Cid = cid,
            Message = message,
            SourceFile = "all_2026-07-08.log",
        };

    private static bool Matches(string query, LogEntry? entry = null)
    {
        var parsed = LogQueryParser.Parse(query);
        Assert.True(parsed.IsValid, parsed.Error);
        return parsed.Root is null || QueryEvaluator.Matches(parsed.Root, entry ?? Entry());
    }

    // ------------------------------------------------------------- compatibility

    [Theory]
    [InlineData("disk full")]                 // spaces: still one phrase, not AND of words
    [InlineData("timeout and retry")]         // lowercase and/or are words
    [InlineData("error: something broke")]    // colon + space is not field syntax
    [InlineData("path/to/file.log")]          // slashes inside a word are not a regex
    [InlineData("C:\\logs\\app.log")]
    public void Plain_text_stays_one_phrase_term(string query)
    {
        var parsed = LogQueryParser.Parse(query);
        Assert.True(parsed.IsValid, parsed.Error);
        var term = Assert.IsType<TermNode>(parsed.Root);
        Assert.Equal(QueryField.Message, term.Field);
        Assert.Equal(query, term.Text);
    }

    [Fact]
    public void Empty_query_is_no_constraint()
    {
        Assert.Null(LogQueryParser.Parse(null).Root);
        Assert.Null(LogQueryParser.Parse("   ").Root);
        Assert.True(LogQueryParser.Parse("").IsValid);
    }

    [Fact]
    public void Phrase_matches_as_substring_case_insensitively()
    {
        Assert.True(Matches("DISK FULL"));
        Assert.False(Matches("full disk"));
    }

    // ------------------------------------------------------------- operators

    [Fact]
    public void And_or_not_and_parentheses()
    {
        Assert.True(Matches("disk AND full"));
        Assert.True(Matches("disk full AND volume"));        // juxtaposition is AND once syntax appears
        Assert.False(Matches("disk AND missing"));
        Assert.True(Matches("missing OR full"));
        Assert.False(Matches("missing OR absent"));
        Assert.True(Matches("NOT missing"));
        Assert.True(Matches("-missing AND disk"));
        Assert.False(Matches("-disk"));
        Assert.True(Matches("(missing OR disk) AND full"));
        Assert.False(Matches("(missing OR absent) AND full"));
    }

    [Fact]
    public void Precedence_is_not_then_and_then_or()
    {
        // disk OR (missing AND absent): true via disk. (disk OR missing) AND absent: false.
        Assert.True(Matches("disk OR missing AND absent"));
        // (NOT disk) AND full is false; NOT (disk AND full) is also false here, so use:
        // NOT missing AND full -> (NOT missing) AND full = true.
        Assert.True(Matches("NOT missing AND full"));
    }

    [Fact]
    public void Quoted_phrase_inside_syntax()
    {
        Assert.True(Matches("\"disk full\" AND volume"));
        Assert.False(Matches("\"full disk\" OR absent"));
    }

    // ------------------------------------------------------------- fields

    [Fact]
    public void Facet_fields_match_exactly()
    {
        Assert.True(Matches("level:ERROR"));
        Assert.True(Matches("level:error"));
        Assert.False(Matches("level:ERR"));            // exact, not substring
        Assert.True(Matches("level:ERR*"));            // trailing * is a prefix
        Assert.True(Matches("env:PROD AND company:ACME"));
        Assert.False(Matches("env:PRODUCTION"));
    }

    [Fact]
    public void Text_fields_match_as_substring()
    {
        Assert.True(Matches("logger:Payments"));
        Assert.True(Matches("logger:app.pay"));
        Assert.False(Matches("logger:HealthCheck"));
        Assert.True(Matches("cid:abc"));
        Assert.True(Matches("msg:volume"));
        Assert.True(Matches("source:2026-07-08"));
        Assert.True(Matches("logger:\"App.Payments\""));
    }

    [Fact]
    public void Null_field_never_matches()
    {
        Assert.False(Matches("company:ACME", Entry(company: null)));
        Assert.True(Matches("-company:ACME", Entry(company: null)));
    }

    [Fact]
    public void Combined_example_from_the_plan()
    {
        Assert.True(Matches("level:ERROR AND (disk OR \"connection reset\") NOT logger:HealthCheck"));
        Assert.False(Matches("level:ERROR AND (disk OR \"connection reset\") NOT logger:Payments"));
        Assert.False(Matches("level:INFO AND disk"));
    }

    // ------------------------------------------------------------- regex

    [Fact]
    public void Regex_terms()
    {
        Assert.True(Matches("/disk (full|empty)/"));
        Assert.False(Matches("/^full/"));
        Assert.True(Matches("msg:/volume [A-Z]/"));
        Assert.True(Matches("/DISK/"));                 // case-insensitive by default
        Assert.False(Matches("/(?-i)DISK/"));           // explicit case sensitivity
        Assert.True(Matches("/disk\\/full/", Entry(message: "disk/full")));
        Assert.True(Matches("/[/]/", Entry(message: "a/b")));
    }

    [Fact]
    public void Regex_uses_nonbacktracking_by_default()
    {
        var parsed = LogQueryParser.Parse("/disk (full|empty)/");
        var node = Assert.IsType<RegexNode>(parsed.Root);
        Assert.False(node.UsedFallbackEngine);
        Assert.True(node.Pattern.Options.HasFlag(System.Text.RegularExpressions.RegexOptions.NonBacktracking));
    }

    [Fact]
    public void Lookaround_falls_back_to_the_classic_engine_with_timeout()
    {
        var parsed = LogQueryParser.Parse("/disk (?=full)/");
        Assert.True(parsed.IsValid, parsed.Error);
        var node = Assert.IsType<RegexNode>(parsed.Root);
        Assert.True(node.UsedFallbackEngine);
        Assert.Equal(LogQueryParser.RegexMatchTimeout, node.Pattern.MatchTimeout);
        Assert.True(QueryEvaluator.Matches(node, Entry()));
    }

    // ------------------------------------------------------------- errors

    [Theory]
    [InlineData("(disk OR full")]               // unclosed parenthesis
    [InlineData("disk AND")]                    // trailing operator
    [InlineData("foo:bar")]                     // unknown field
    [InlineData("\"disk full")]                 // unclosed quote
    [InlineData("level:")]                      // field without value (syntax via AND below)
    [InlineData("/[/ AND disk")]                // unclosed regex
    [InlineData("disk OR (full AND)")]          // operator before )
    public void Invalid_queries_report_an_error(string query)
    {
        // "level:" alone has no syntax element by the compatibility rule, so give it one.
        if (query == "level:") query = "level: AND disk";
        var parsed = LogQueryParser.Parse(query);
        Assert.False(parsed.IsValid);
        Assert.NotNull(parsed.Error);
    }

    [Fact]
    public void Unknown_field_error_lists_known_fields()
    {
        var parsed = LogQueryParser.Parse("foo:bar");
        Assert.Contains("level", parsed.Error);
        Assert.Equal(0, parsed.ErrorPosition);
    }

    [Fact]
    public void Limits_are_enforced()
    {
        Assert.False(LogQueryParser.Parse(new string('a', LogQueryParser.MaxQueryLength + 1)).IsValid);
        var deep = string.Concat(Enumerable.Repeat("(", 40)) + "disk" + string.Concat(Enumerable.Repeat(")", 40));
        Assert.False(LogQueryParser.Parse(deep).IsValid);
    }

    // ------------------------------------------------------------- facet extraction

    [Fact]
    public void Facet_constraints_come_only_from_the_positive_and_spine()
    {
        var parsed = LogQueryParser.Parse(
            "level:ERROR AND (env:PROD OR env:TEST) AND NOT company:ACME AND company:GLOBEX AND logger:App");
        var (levels, envs, companies) = QueryEvaluator.ExtractFacetConstraints(parsed.Root);
        Assert.Equal(["ERROR"], levels);
        Assert.Empty(envs);                       // under OR: not necessary
        Assert.Equal(["GLOBEX"], companies);      // ACME is under NOT: not necessary
    }

    [Fact]
    public void Prefix_and_regex_facets_are_not_pushed_down()
    {
        var parsed = LogQueryParser.Parse("level:ERR* AND company:/ACM./");
        var (levels, _, companies) = QueryEvaluator.ExtractFacetConstraints(parsed.Root);
        Assert.Empty(levels);
        Assert.Empty(companies);
    }
}
