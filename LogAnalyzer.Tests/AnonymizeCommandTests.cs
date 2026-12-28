using System.IO.Compression;
using System.Text;
using LogAnalyzer.Services.Cli;
using Xunit;

namespace LogAnalyzer.Tests;

public sealed class AnonymizeCommandTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "alyce-cli-" + Guid.NewGuid().ToString("N"));

    public AnonymizeCommandTests() => Directory.CreateDirectory(_root);

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Write(string relative, string content, Encoding? encoding = null)
    {
        var path = Path.Combine(_root, relative.Replace('\\', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content, encoding ?? new UTF8Encoding(false));
        return path;
    }

    private string Config() => Write("rules.json", """{ "literals": { "real-app-hosts": ["app-srv.example.test"] } }""");

    private static (int Code, string Out, string Err) Run(params string[] args)
    {
        var o = new StringWriter();
        var e = new StringWriter();
        return (CliHost.Run(["anonymize", .. args], o, e), o.ToString(), e.ToString());
    }

    [Fact]
    public void DefaultOutput_IsASiblingFile_AndTheSourceIsUntouched()
    {
        var src = Write("a.log", "mail bob@corp.test from 10.1.2.3\r\nsecond line\r\nno newline");
        var (code, _, _) = Run(src);

        Assert.Equal(0, code);
        Assert.Equal("mail bob@corp.test from 10.1.2.3\r\nsecond line\r\nno newline", File.ReadAllText(src));
        var text = File.ReadAllText(Path.Combine(_root, "a.anonymized.log"));
        Assert.DoesNotContain("bob@corp.test", text);
        Assert.DoesNotContain("10.1.2.3", text);
        Assert.EndsWith("second line\r\nno newline", text);
    }

    [Fact]
    public void ExistingOutput_IsRefusedWithoutForce_AndNothingIsWritten()
    {
        var a = Write("a.log", "x@y.test");
        var b = Write("b.log", "x@y.test");
        Write("b.anonymized.log", "old");

        var (code, _, err) = Run(a, b);

        Assert.Equal(2, code);
        Assert.Contains("--force", err);
        Assert.False(File.Exists(Path.Combine(_root, "a.anonymized.log")));

        Assert.Equal(0, Run(a, b, "--force").Code);
        Assert.NotEqual("old", File.ReadAllText(Path.Combine(_root, "b.anonymized.log")));
    }

    [Fact]
    public void InPlace_OverwritesAndKeepsBackup()
    {
        var src = Write("a.log", "call app-srv.example.test now");
        var (code, _, _) = Run(src, "--in-place", "--backup", "-c", Config());

        Assert.Equal(0, code);
        Assert.DoesNotContain("app-srv.example.test", File.ReadAllText(src));
        Assert.Equal("call app-srv.example.test now", File.ReadAllText(src + ".bak"));
        Assert.Empty(Directory.GetFiles(_root, "*.tmp"));
    }

    [Fact]
    public void Folder_IsRecursive_KeepsStructure_AndSkipsOtherFiles()
    {
        Write(@"in\top.log", "u@x.test");
        Write(@"in\sub\deep.txt", "u@x.test");
        Write(@"in\sub\image.bin", "u@x.test");

        Assert.Equal(0, Run(Path.Combine(_root, "in"), "-o", Path.Combine(_root, "out")).Code);
        Assert.False(File.Exists(Path.Combine(_root, "out", "sub", "deep.txt")));

        Assert.Equal(0, Run(Path.Combine(_root, "in"), "-r", "-f", "-o", Path.Combine(_root, "out")).Code);
        Assert.DoesNotContain("u@x.test", File.ReadAllText(Path.Combine(_root, "out", "top.log")));
        Assert.DoesNotContain("u@x.test", File.ReadAllText(Path.Combine(_root, "out", "sub", "deep.txt")));
        Assert.False(File.Exists(Path.Combine(_root, "out", "sub", "image.bin")));
    }

    [Fact]
    public void SameValue_GetsSameStandIn_AcrossFiles()
    {
        Write(@"in\a.log", "who: carol@x.test");
        Write(@"in\b.log", "who: carol@x.test");
        Run(Path.Combine(_root, "in"), "-o", Path.Combine(_root, "out"));

        Assert.Equal(File.ReadAllText(Path.Combine(_root, "out", "a.log")), File.ReadAllText(Path.Combine(_root, "out", "b.log")));
    }

    [Fact]
    public void Utf8Bom_IsPreserved()
    {
        var src = Write("a.log", "bob@x.test", new UTF8Encoding(true));
        Run(src, "-o", Path.Combine(_root, "b.log"));

        var bytes = File.ReadAllBytes(Path.Combine(_root, "b.log"));
        Assert.Equal([0xEF, 0xBB, 0xBF], bytes[..3]);
    }

    [Fact]
    public void Zip_EntriesAreAnonymized_OthersCopied()
    {
        var zip = Path.Combine(_root, "logs.zip");
        using (var z = ZipFile.Open(zip, ZipArchiveMode.Create))
        {
            using (var w = new StreamWriter(z.CreateEntry("d/app.log").Open())) w.Write("bob@x.test");
            using (var w = new StreamWriter(z.CreateEntry("d/data.bin").Open())) w.Write("bob@x.test");
        }

        Assert.Equal(0, Run(zip).Code);

        using var result = ZipFile.OpenRead(Path.Combine(_root, "logs.anonymized.zip"));
        Assert.DoesNotContain("bob@x.test", new StreamReader(result.GetEntry("d/app.log")!.Open()).ReadToEnd());
        Assert.Equal("bob@x.test", new StreamReader(result.GetEntry("d/data.bin")!.Open()).ReadToEnd());
    }

    [Fact]
    public void ConfigPageJson_IsAcceptedAsIs_AndExactLiteralsMatchesTheSwitch()
    {
        // The Config page's own example, with its comments and trailing commas tolerated by the app.
        var rules = Write("ui.json", """
            {
              // as pasted from the Config page
              "literals": { "real-app-hosts": ["app-srv.example.test"], },
              "users": ["j.doe"],
              "ips": { "192.0.2.50": "203.0.113.10" },
              "regex": [ { "pattern": "(?i)\\bDOE JOHN\\b", "replacement": "ROSSI MARIO" } ],
              "keepEmails": "(?i)^maintainer@"
            }
            """);
        var src = Write("a.log", "APP-SRV.EXAMPLE.TEST x-app-srv.example.test 192.0.2.50 j.doe DOE JOHN maintainer@x.org o@x.org");

        Assert.Equal(0, Run(src, "-c", rules, "-o", Path.Combine(_root, "all.log")).Code);
        var all = File.ReadAllText(Path.Combine(_root, "all.log"));
        Assert.DoesNotContain("srv.example", all, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("203.0.113.10", all);
        Assert.Contains("user-1", all);
        Assert.Contains("ROSSI MARIO", all);
        Assert.Contains("maintainer@x.org", all);
        Assert.DoesNotContain("o@x.org", all);

        Assert.Equal(0, Run(src, "-c", rules, "--exact-literals", "-o", Path.Combine(_root, "exact.log")).Code);
        var exact = File.ReadAllText(Path.Combine(_root, "exact.log"));
        Assert.Contains("APP-SRV.EXAMPLE.TEST", exact);
    }

    [Fact]
    public void Host_ListsCommands_AndRejectsUnknownOnes()
    {
        var o = new StringWriter();
        Assert.Equal(0, CliHost.Run(["--help"], o, new StringWriter()));
        Assert.Contains("anonymize", o.ToString());
        Assert.Equal(2, CliHost.Run(["nope"], new StringWriter(), new StringWriter()));
        Assert.Equal(2, CliHost.Run([], new StringWriter(), new StringWriter()));
    }

    [Fact]
    public void DryRun_WritesNothing()
    {
        var src = Write("a.log", "bob@x.test");
        var (code, output, _) = Run(src, "--dry-run");

        Assert.Equal(0, code);
        Assert.Contains("would anonymize", output);
        Assert.False(File.Exists(Path.Combine(_root, "a.anonymized.log")));
    }

    [Theory]
    [InlineData("--in-place", "-o", "x")]
    [InlineData("--backup")]
    [InlineData("--bogus")]
    public void BadArguments_ExitWithTwo(params string[] extra)
    {
        var src = Write("a.log", "x");
        Assert.Equal(2, Run([src, .. extra]).Code);
    }
}
