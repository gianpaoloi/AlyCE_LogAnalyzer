using LogAnalyzer.Services;
using Xunit;

namespace LogAnalyzer.Tests;

public class LogAnonymizerTests
{
    private const string Schema = """
        {
          "literals": { "real-app-hosts": ["app-srv.example.test"], "realcustomers": ["acmegroup"] },
          "users": ["j.doe", "a.smith"],
          "ips": { "192.0.2.50": "203.0.113.10" },
          "regex": [ { "pattern": "(?i)\\bDOE JOHN\\b", "replacement": "ROSSI MARIO" } ],
          "keepEmails": "(?i)^maintainer@"
        }
        """;

    private static LogAnonymizer Build(bool literals = false, bool users = false, bool ips = false)
    {
        var config = AnonymizerConfig.Parse(Schema);
        foreach (var category in config.Literals.Keys) config.ReplaceAllLiterals[category] = literals;
        config.ReplaceAllUsers = users;
        config.ReplaceAllIps = ips;
        return LogAnonymizer.Create(config);
    }

    [Fact]
    public void ListedValuesAreReplaced_OthersKept_WhenReplaceAllIsOff()
    {
        var a = Build();
        var text = a.Text("call app-srv.example.test from 192.0.2.50 and 10.1.2.3 by j.doe, DOE JOHN, bob; mail maintainer@x.org and other@x.org")!;

        Assert.DoesNotContain("app-srv.example.test", text);
        Assert.Contains("app-hosts-1", text);
        Assert.Contains("203.0.113.10", text);
        Assert.Contains("10.1.2.3", text);
        Assert.Contains("user-1", text);
        Assert.Contains("ROSSI MARIO", text);
        Assert.Contains("bob", text);
        Assert.Contains("maintainer@x.org", text);
        Assert.DoesNotContain("other@x.org", text);
    }

    [Fact]
    public void ReplaceAll_ReplacesEveryIpAndUserConsistently()
    {
        var a = Build(literals: true, users: true, ips: true);

        var first = a.Text("from 10.1.2.3 to 192.0.2.50 and 10.1.2.3", knownUser: "bob")!;
        Assert.DoesNotContain("10.1.2.3", first);
        Assert.Contains("203.0.113.10", first);
        Assert.Equal(first.Split(' ')[1], first.Split(' ')[^1]);

        Assert.Equal("user-1", a.User("J.DOE"));
        var bob = a.User("bob");
        Assert.StartsWith("user-", bob);
        Assert.Equal(bob, a.User("bob"));
        Assert.Equal($"hi {bob}", a.Text("hi bob", knownUser: "bob"));

        Assert.Equal("xacmegroupy".Replace("acmegroup", "company-1"), a.Text("xACMEGROUPy"));
    }

    [Fact]
    public void LiteralsOff_MatchWholeWordsOnly()
    {
        var a = Build();
        Assert.Equal("xacmegroupy", a.Text("xacmegroupy"));
        Assert.Equal("company-1", a.Text("acmegroup"));
    }

    [Fact]
    public void InvalidRegexIsRejected()
    {
        var config = AnonymizerConfig.Parse("""{ "regex": [ { "pattern": "(", "replacement": "x" } ] }""");
        Assert.Throws<ArgumentException>(() => LogAnonymizer.Create(config));
    }

    [Fact]
    public void ParserAnonymizesWhenAssigned()
    {
        var parser = new LogParser { Anonymizer = Build(users: true) };
        var entry = parser.TryParse("""{"time":"2024-01-01 10:00:00","level":"INFO","username":"bob","message":"bob from 192.0.2.50"}""", "f.log")!;
        Assert.StartsWith("user-", entry.Username);
        Assert.DoesNotContain("bob", entry.Message);
        Assert.Contains("203.0.113.10", entry.Message);
    }

    [Fact]
    public void A_rule_timeout_does_not_skip_the_other_masking_and_is_counted()
    {
        // The lookahead forces the classic backtracking engine, and (a+)+$ on a long
        // non-matching run times out. The e-mail and IP after it must still be masked,
        // and the incomplete text must be counted, never silent.
        var config = new AnonymizerConfig
        {
            Regex = [new AnonymizerRegexRule(@"(?=a)(a+)+$", "X")],
        };
        var anonymizer = LogAnonymizer.Create(config);
        var text = new string('a', 60) + "b contact j.doe@example.com from 192.0.2.50";

        var result = anonymizer.Text(text);

        Assert.NotNull(result);
        Assert.DoesNotContain("j.doe@example.com", result);
        Assert.DoesNotContain("192.0.2.50", result);
        Assert.True(anonymizer.IncompleteCount > 0);
    }

    [Fact]
    public void Ordinary_rules_report_no_incomplete_texts()
    {
        var config = new AnonymizerConfig
        {
            Regex = [new AnonymizerRegexRule(@"\bDOE JOHN\b", "ROSSI MARIO")],
        };
        var anonymizer = LogAnonymizer.Create(config);

        Assert.Equal("ROSSI MARIO wrote", anonymizer.Text("DOE JOHN wrote"));
        Assert.Equal(0, anonymizer.IncompleteCount);
    }

    [Fact]
    public void CustomersReplaceAllPseudonymizesCompanyEvenWithEmptyList()
    {
        var config = AnonymizerConfig.Empty();
        var a = LogAnonymizer.Create(config);

        var first = a.Company("alyrbacmegroup3001");
        Assert.StartsWith("company-", first);
        Assert.Equal(first, a.Company("ALYRBACMEGROUP3001"));
        Assert.NotEqual(first, a.Company("alydemocorso1"));
        Assert.StartsWith("environment-", a.Environment("alyrbacmegroup3001"));

        config.ReplaceAllLiterals["realcustomers"] = false;
        Assert.Equal("alydemocorso1", LogAnonymizer.Create(config).Company("alydemocorso1"));
    }
}
