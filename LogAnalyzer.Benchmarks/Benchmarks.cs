using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Engines;
using LogAnalyzer.Models;
using LogAnalyzer.Services;

namespace LogAnalyzer.Benchmarks;

/// <summary>
/// Whole-load cost as the log grows, with the anonymizer off and on. The rules are built once in setup, so a
/// run measures reading and anonymizing, not compiling the regexes.
/// </summary>
[MemoryDiagnoser]
[SimpleJob(RunStrategy.Monitoring, launchCount: 1, warmupCount: 1, iterationCount: 4)]
public class LoadScalingBenchmarks
{
    [Params(10_000, 100_000, 500_000, 1_000_000)]
    public int Lines { get; set; }

    [Params(false, true)]
    public bool Anonymize { get; set; }

    private string _file = "";
    private AnonymizerSettings _settings = null!;

    [GlobalSetup]
    public void Setup()
    {
        _file = LogGenerator.EnsureFile(Lines);
        _settings = new AnonymizerSettings();
        _settings.Save(LogGenerator.Config(example: true));
        _settings.GetAnonymizer();
    }

    [Benchmark]
    public async Task<int> Load()
    {
        var store = new LogStore(null, null, _settings) { AnonymizeOnLoad = Anonymize };
        await store.LoadFromPathsAsync(new[] { _file }, true, CancellationToken.None);
        return store.Entries.Count;
    }
}

/// <summary>Load cost by file size in MB (what the user sees on disk), with the anonymizer off and on.</summary>
[MemoryDiagnoser]
[SimpleJob(RunStrategy.Monitoring, launchCount: 1, warmupCount: 1, iterationCount: 3)]
public class FileSizeLoadBenchmarks
{
    [Params(1, 10, 50, 100, 250, 500)]
    public int SizeMb { get; set; }

    [Params(false, true)]
    public bool Anonymize { get; set; }

    private string _file = "";
    private AnonymizerSettings _settings = null!;

    [GlobalSetup]
    public void Setup()
    {
        _file = LogGenerator.EnsureFileMb(SizeMb);
        _settings = new AnonymizerSettings();
        _settings.Save(LogGenerator.Config(example: true));
        _settings.GetAnonymizer();
    }

    [Benchmark]
    public async Task<int> Load()
    {
        var store = new LogStore(null, null, _settings) { AnonymizeOnLoad = Anonymize };
        await store.LoadFromPathsAsync(new[] { _file }, true, CancellationToken.None);
        return store.Entries.Count;
    }
}

/// <summary>Operations on an already loaded log (filter, triage, export), by file size in MB. Load itself is not measured.</summary>
[MemoryDiagnoser]
[SimpleJob(RunStrategy.Monitoring, launchCount: 1, warmupCount: 1, iterationCount: 5)]
public class FileSizeOperationBenchmarks
{
    [Params(1, 10, 50, 100, 250, 500)]
    public int SizeMb { get; set; }

    private LogStore _store = null!;

    [GlobalSetup]
    public void Setup()
    {
        _store = new LogStore(null, null, new AnonymizerSettings());
        _store.LoadFromPathsAsync(new[] { LogGenerator.EnsureFileMb(SizeMb) }, true, CancellationToken.None).GetAwaiter().GetResult();
    }

    /// <summary>Level + free text, the typical Explorer search.</summary>
    [Benchmark]
    public async Task<int> Query()
    {
        var filter = new LogFilter { Text = "Connection" };
        filter.Levels.Add("Information");
        return (await _store.QueryAsync(filter, CancellationToken.None)).Entries.Count;
    }

    [Benchmark]
    public int Triage() => _store.Triage(new[] { "Warning", "Information" }, null).Count;

    [Benchmark]
    public int ExportCsv() => LogExport.ToCsv(_store.Entries).Length;

    [Benchmark]
    public int ExportJsonLines() => LogExport.ToJsonLines(_store.Entries).Length;
}

/// <summary>Cost of anonymizing one piece of text, by kind of message.</summary>
[MemoryDiagnoser]
public class AnonymizerBenchmarks
{
    [Params(false, true)]
    public bool ExampleRules { get; set; }

    private LogAnonymizer _anonymizer = null!;

    private const string Plain = "Processed request 1234 in 842ms with status 200";
    private const string WithIp = "Connection from 10.2.115.94 established, session 3f2c9a7d1b8e4c5d9a0b6e7f1c2d3e4f";
    private const string WithEmail = "Notification sent to u123@corp.example about order 5678";
    private const string WithHost = "Connected to app-srv.example.test database DemoDatabase for customer acmegroup in 842ms";
    private const string WithUser = "User user42 opened document 99 from 192.0.2.17";
    private const string Exception = "System.InvalidOperationException: Sequence contains no elements at Demo.Orders.OrderService.Load(Int32 id) " +
        "in C:\\src\\Orders\\OrderService.cs:line 120 at Demo.Web.Controllers.OrdersController.Get(Int32 id) requested by user7@corp.example from 203.0.113.9 --- End of inner exception stack trace ---";

    [GlobalSetup]
    public void Setup() => _anonymizer = LogAnonymizer.Create(LogGenerator.Config(ExampleRules));

    [Benchmark(Baseline = true)] public string? PlainMessage() => _anonymizer.Text(Plain, LogGenerator.SampleUser);
    [Benchmark] public string? MessageWithIp() => _anonymizer.Text(WithIp, LogGenerator.SampleUser);
    [Benchmark] public string? MessageWithEmail() => _anonymizer.Text(WithEmail, LogGenerator.SampleUser);
    [Benchmark] public string? MessageWithHost() => _anonymizer.Text(WithHost, LogGenerator.SampleUser);
    [Benchmark] public string? MessageWithUser() => _anonymizer.Text(WithUser, LogGenerator.SampleUser);
    [Benchmark] public string? LongException() => _anonymizer.Text(Exception, LogGenerator.SampleUser);
    [Benchmark] public string? RepeatedField() => _anonymizer.Field("Demo.Service7");
}

/// <summary>Cost of parsing one JSON line, with and without the anonymizer attached.</summary>
[MemoryDiagnoser]
public class ParserBenchmarks
{
    [Params(false, true)]
    public bool Anonymize { get; set; }

    private LogParser _parser = null!;
    private byte[] _line = null!;

    [GlobalSetup]
    public void Setup()
    {
        _parser = new LogParser { Anonymizer = Anonymize ? LogAnonymizer.Create(LogGenerator.Config(example: true)) : null };
        _line = System.Text.Encoding.UTF8.GetBytes(
            "{\"time\":\"2024-05-01T10:00:00.0000000Z\",\"level\":\"Information\",\"threadid\":\"12\",\"environment\":\"env3\"," +
            "\"username\":\"user42\",\"company\":\"co7\",\"cid\":\"345\",\"logger\":\"Demo.Service7\"," +
            "\"message\":\"Connection from 10.2.115.94 for u123@corp.example in 842ms\"}");
    }

    [Benchmark]
    public LogEntry? ParseLine() => _parser.TryParse(_line, "a.log");
}
