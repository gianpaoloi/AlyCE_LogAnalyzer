using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.Json;
using LogAnalyzer.Services;
using LogAnalyzer.Services.Ai;
using LogAnalyzer.Services.Cli;
using LogAnalyzer.Services.Updates;
using Xunit;

namespace LogAnalyzer.Tests;

/// <summary>
/// The Phase 2 byte/time/entry ceilings (audit R4, R5, R6, R9, R13, R14, S10, D12): every cap
/// refuses loudly instead of truncating, and the legitimate path next to each cap still works.
/// </summary>
public class SecurityCapsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "alyce-caps-" + Guid.NewGuid().ToString("N"));

    public SecurityCapsTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    // ---------------------------------------------------------------- ByteCaps

    [Fact]
    public async Task Capped_read_refuses_a_declared_oversized_body()
    {
        using var content = new StringContent(new string('x', 10_000));
        await Assert.ThrowsAsync<InvalidDataException>(
            () => ByteCaps.ReadStringCappedAsync(content, 1_000, "The body", CancellationToken.None));
    }

    [Fact]
    public async Task Capped_read_refuses_a_chunked_body_past_the_ceiling()
    {
        // StreamContent over a non-seekable stream declares no length: the running count must catch it.
        using var content = new StreamContent(new NonSeekableStream(new byte[10_000]));
        await Assert.ThrowsAsync<InvalidDataException>(
            () => ByteCaps.ReadStringCappedAsync(content, 1_000, "The body", CancellationToken.None));
    }

    [Fact]
    public async Task Capped_response_handler_bounds_what_an_sdk_can_buffer()
    {
        var inner = new StubHandler(new string('x', 10_000));
        using var http = new HttpClient(new CappedResponseHandler(1_000, "The answer", inner));

        using var response = await http.GetAsync("https://provider.example/v1",
                                               HttpCompletionOption.ResponseHeadersRead);
        await Assert.ThrowsAsync<InvalidDataException>(
            () => response.Content.ReadAsStringAsync());
    }

    private sealed class NonSeekableStream(byte[] data) : MemoryStream(data)
    {
        public override bool CanSeek => false;
        public override long Length => throw new NotSupportedException();
    }

    private sealed class StubHandler(string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StreamContent(new NonSeekableStream(Encoding.UTF8.GetBytes(body))),
            });
    }

    // ---------------------------------------------------------------- R4 Grafana Loki

    private static readonly DateTimeOffset Now = new(2026, 11, 5, 12, 0, 0, TimeSpan.Zero);

    private static LokiQuery Query() => new("https://grafana.example", "uid1", "tse", "svc", "dev",
                                            TimeSpan.FromHours(1));

    private static HttpResponseMessage LokiPage(IEnumerable<(long Ns, string Line)> entries)
    {
        var body = JsonSerializer.Serialize(new
        {
            status = "success",
            data = new
            {
                resultType = "streams",
                result = new[]
                {
                    new
                    {
                        stream = new Dictionary<string, string> { ["team"] = "tse" },
                        values = entries.Select(e => new[] { e.Ns.ToString(), e.Line }).ToArray(),
                    },
                },
            },
        });
        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };
    }

    private sealed class QueueHandler(params HttpResponseMessage[] responses) : HttpMessageHandler
    {
        private readonly Queue<HttpResponseMessage> _responses = new(responses);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(_responses.Count > 0 ? _responses.Dequeue() : LokiPage([]));
    }

    private sealed class SlowHandler : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken ct)
        {
            await Task.Delay(TimeSpan.FromSeconds(30), ct);
            return LokiPage([]);
        }
    }

    private static async Task DownloadAsync(GrafanaLokiClient client) =>
        await client.DownloadAsync(Query(), new GrafanaCredential(Token: "tok"),
                                   Stream.Null, Now, CancellationToken.None);

    [Fact]
    public async Task Grafana_page_past_the_byte_ceiling_is_refused()
    {
        var handler = new QueueHandler(LokiPage([(1L, new string('a', 5_000))]));
        using var client = new GrafanaLokiClient(handler, maxPageBytes: 1_000,
                                                 maxTotalBytes: long.MaxValue, maxDuration: TimeSpan.FromMinutes(1));

        var ex = await Assert.ThrowsAsync<InvalidDataException>(() => DownloadAsync(client));
        Assert.Contains("One page of the Grafana answer", ex.Message);
    }

    [Fact]
    public async Task Grafana_total_byte_ceiling_stops_paging()
    {
        // Two full pages; the total ceiling admits the first and refuses the second.
        var full = Enumerable.Range(0, GrafanaLokiClient.PageSize)
                             .Select(i => ((long)i, "line " + i)).ToList();
        var handler = new QueueHandler(LokiPage(full), LokiPage(full));
        using var client = new GrafanaLokiClient(handler, maxPageBytes: long.MaxValue,
                                                 maxTotalBytes: 200_000, maxDuration: TimeSpan.FromMinutes(1));

        var ex = await Assert.ThrowsAsync<InvalidDataException>(() => DownloadAsync(client));
        Assert.Contains("all pages together", ex.Message);
    }

    [Fact]
    public async Task Grafana_page_with_more_entries_than_asked_is_refused()
    {
        var entries = Enumerable.Range(0, GrafanaLokiClient.PageSize + 1)
                                .Select(i => ((long)i, "x")).ToList();
        using var client = new GrafanaLokiClient(new QueueHandler(LokiPage(entries)));

        var ex = await Assert.ThrowsAsync<InvalidDataException>(() => DownloadAsync(client));
        Assert.Contains("more than", ex.Message);
    }

    [Fact]
    public async Task Grafana_line_past_the_length_ceiling_is_refused()
    {
        var handler = new QueueHandler(LokiPage([(1L, new string('a', GrafanaLokiClient.MaxLineChars + 1))]));
        using var client = new GrafanaLokiClient(handler);

        var ex = await Assert.ThrowsAsync<InvalidDataException>(() => DownloadAsync(client));
        Assert.Contains("longer than", ex.Message);
    }

    [Fact]
    public async Task Grafana_download_has_a_total_deadline()
    {
        using var client = new GrafanaLokiClient(new SlowHandler(), maxPageBytes: long.MaxValue,
                                                 maxTotalBytes: long.MaxValue,
                                                 maxDuration: TimeSpan.FromMilliseconds(200));

        var ex = await Assert.ThrowsAsync<InvalidDataException>(() => DownloadAsync(client));
        Assert.Contains("did not finish within", ex.Message);
    }

    // ---------------------------------------------------------------- R5 UDP

    [Fact]
    public void Rate_limiter_admits_a_burst_then_refuses_until_refilled()
    {
        long tick = 0;
        var limiter = new UdpRateLimiter(bytesPerSecond: 1_000, datagramsPerSecond: 2, () => tick);

        Assert.True(limiter.TryConsume(600));
        Assert.True(limiter.TryConsume(400));
        Assert.False(limiter.TryConsume(1));      // byte bucket empty
        Assert.False(limiter.TryConsume(1));      // datagram bucket empty too

        tick = 500;                                // half a second: 500 bytes, 1 datagram back
        Assert.True(limiter.TryConsume(500));
        Assert.False(limiter.TryConsume(1));
    }

    [Fact]
    public void Rate_limiter_refusal_does_not_charge_the_other_bucket()
    {
        long tick = 0;
        var limiter = new UdpRateLimiter(bytesPerSecond: 100, datagramsPerSecond: 10, () => tick);

        Assert.False(limiter.TryConsume(101));     // too big for the byte bucket
        Assert.True(limiter.TryConsume(100));      // …and the datagram was not charged for it
    }

    [Fact]
    public void Splitter_reassembles_a_large_event_arriving_in_small_pieces()
    {
        var message = new string('m', 100_000);
        var whole = $"<log4j:event logger=\"A\" level=\"INFO\" timestamp=\"0\">" +
                    $"<log4j:message>{message}</log4j:message></log4j:event>";
        var bytes = Encoding.UTF8.GetBytes(whole);
        var splitter = new Log4JEventSplitter();

        for (var at = 0; at < bytes.Length; at += 64)
        {
            splitter.Append(bytes.AsSpan(at, Math.Min(64, bytes.Length - at)));
            if (at + 64 < bytes.Length)
                Assert.False(splitter.TryTake(out _));
        }

        Assert.True(splitter.TryTake(out var taken));
        Assert.Equal(whole, taken);
        Assert.Equal(0, splitter.BufferedChars);
    }

    [Fact]
    public void Splitter_keeps_garbage_with_a_partial_tag_from_hiding_the_event()
    {
        var splitter = new Log4JEventSplitter();
        // Garbage ending in half an opening tag stays buffered; the event after it must still split.
        splitter.Append(Encoding.UTF8.GetBytes("noise noise <log4j:ev"));
        Assert.False(splitter.TryTake(out _));
        splitter.Append(Encoding.UTF8.GetBytes(
            "ent logger=\"A\" level=\"INFO\" timestamp=\"0\"><log4j:message>hi</log4j:message></log4j:event>"));

        Assert.True(splitter.TryTake(out var taken));
        Assert.Contains("<log4j:message>hi</log4j:message>", taken);
    }

    // ---------------------------------------------------------------- R6 upload / ZIP

    private static string LogLine(string message) =>
        $$"""{"time":"2026-07-08 10:00:00.0000","level":"INFO","message":"{{message}}"}""" + "\n";

    private MemoryStream ZipOf(params (string Name, string Content)[] entries)
    {
        var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, content) in entries)
            {
                using var writer = new StreamWriter(zip.CreateEntry(name).Open());
                writer.Write(content);
            }
        }

        stream.Position = 0;
        return stream;
    }

    [Fact]
    public async Task Zip_with_duplicate_log_names_is_refused_by_name()
    {
        var store = new LogStore();
        using var zip = ZipOf(("a.log", LogLine("one")), ("a.log", LogLine("two")));

        await store.LoadFromZipAsync(zip, "logs.zip", includeDebug: false, CancellationToken.None);

        Assert.False(store.IsLoaded);
        Assert.Contains("more than one entry named 'a.log'", store.LoadError);
    }

    [Fact]
    public async Task Zip_past_the_entry_ceiling_is_refused()
    {
        var store = new LogStore();
        using var zip = ZipOf(("a.log", LogLine("one")), ("b.txt", "x"), ("c.txt", "x"));

        await store.LoadFromZipAsync(zip, "logs.zip", includeDebug: false, CancellationToken.None,
                                     maxZipBytes: long.MaxValue, maxEntries: 2,
                                     maxDecompressedBytes: long.MaxValue);

        Assert.False(store.IsLoaded);
        Assert.Contains("over the 2", store.LoadError);
    }

    [Fact]
    public async Task Zip_expanding_past_the_decompressed_ceiling_is_refused()
    {
        var store = new LogStore();
        using var zip = ZipOf(("a.log", new string('x', 10_000)));

        await store.LoadFromZipAsync(zip, "logs.zip", includeDebug: false, CancellationToken.None,
                                     maxZipBytes: long.MaxValue, maxEntries: 100,
                                     maxDecompressedBytes: 1_000);

        Assert.False(store.IsLoaded);
        Assert.Contains("expand to", store.LoadError);
    }

    [Fact]
    public async Task Zip_upload_past_the_spool_ceiling_is_refused()
    {
        var store = new LogStore();
        using var zip = ZipOf(("a.log", new string('x', 10_000)));

        await store.LoadFromZipAsync(zip, "logs.zip", includeDebug: false, CancellationToken.None,
                                     maxZipBytes: 100, maxEntries: 100,
                                     maxDecompressedBytes: long.MaxValue);

        Assert.False(store.IsLoaded);
        Assert.Contains("larger than the", store.LoadError);
    }

    [Fact]
    public async Task Upload_spool_quota_aborts_the_drop()
    {
        var store = new LogStore();
        var big = Encoding.UTF8.GetBytes(new string('x', 5_000));
        var files = new (string, long, Func<Stream>)[]
        {
            ("a.log", -1, () => new MemoryStream(big)),
            ("b.log", -1, () => new MemoryStream(big)),
        };

        await store.EnqueueFromStreamsAsync(files, includeDebug: false, CancellationToken.None,
                                            maxSpoolBytes: 6_000);

        Assert.False(store.IsLoaded);
        Assert.Contains("larger than the", store.LoadError);
    }

    private static LoadGuardrailOptions ConfirmEverything() => new()
    {
        WarnFraction = 0,
        ConfirmFraction = 0,
        BlockFraction = 1,
        WarnEntries = 0,
    };

    [Fact]
    public async Task Declared_sizes_are_judged_before_anything_is_spooled()
    {
        var store = new LogStore(guardrail: ConfirmEverything())
        {
            ConfirmLargeLoad = _ => Task.FromResult(false),
        };
        var opened = false;
        var files = new (string, long, Func<Stream>)[]
        {
            ("big.log", 10L * 1024 * 1024, () =>
            {
                opened = true;
                return new MemoryStream(Encoding.UTF8.GetBytes(LogLine("hi")));
            }),
        };

        await store.EnqueueFromStreamsAsync(files, includeDebug: false, CancellationToken.None);

        Assert.False(opened);   // refused on the declared size: the stream was never even opened
        Assert.False(store.IsLoaded);
        Assert.Contains("cancelled by user (size guardrail)", store.LoadError);
    }

    [Fact]
    public async Task A_pre_spool_yes_is_not_asked_again_by_the_load()
    {
        var asks = 0;
        var store = new LogStore(guardrail: ConfirmEverything())
        {
            ConfirmLargeLoad = _ =>
            {
                asks++;
                return Task.FromResult(true);
            },
        };
        var files = new (string, long, Func<Stream>)[]
        {
            ("big.log", 10L * 1024 * 1024,
             () => new MemoryStream(Encoding.UTF8.GetBytes(LogLine("hi")))),
        };

        await store.EnqueueFromStreamsAsync(files, includeDebug: false, CancellationToken.None);

        Assert.Equal(1, asks);
        Assert.Null(store.LoadError);
        Assert.Single(store.Entries);
    }

    // ---------------------------------------------------------------- R13 / R14 / S10

    [Fact]
    public async Task Gemini_answer_past_the_ceiling_is_refused()
    {
        var handler = new StubHandler(new string('x', (int)GeminiChatClient.MaxResponseBytes + 1));
        var client = new GeminiChatClient(new HttpClient(handler),
                                          "https://generativelanguage.googleapis.com", "m", "k");

        await Assert.ThrowsAsync<InvalidDataException>(() => client.GetResponseAsync(
            [new Microsoft.Extensions.AI.ChatMessage(Microsoft.Extensions.AI.ChatRole.User, "hi")]));
    }

    [Fact]
    public async Task Update_check_answer_past_the_ceiling_fails_quietly()
    {
        var handler = new StubHandler(new string('x', (int)UpdateChecker.MaxResponseBytes + 1));
        using var checker = new UpdateChecker(new UpdateOptions(), handler, "1.2.3");

        var result = await checker.CheckAsync();

        Assert.Equal(UpdateStatus.Failed, result.Status);
        Assert.Contains("larger than the", result.Message);
    }

    [Theory]
    [InlineData(null, UpdateDownload.MaxInstallerBytes)]
    [InlineData(0L, UpdateDownload.MaxInstallerBytes)]
    [InlineData(80L * 1024 * 1024, 100L * 1024 * 1024)]          // declared + 25%
    [InlineData(10L * 1024 * 1024, 26L * 1024 * 1024)]           // declared + 16 MB floor
    [InlineData(long.MaxValue, UpdateDownload.MaxInstallerBytes)] // never past the absolute cap
    public void Installer_download_cap_follows_the_declared_size(long? declared, long expected) =>
        Assert.Equal(expected, UpdateDownload.DownloadCapBytes(declared));

    // ---------------------------------------------------------------- R9 / D12 CLI

    private (int Code, string Out, string Err) RunCli(params string[] args)
    {
        var stdout = new StringWriter();
        var stderr = new StringWriter();
        return (CliHost.Run(["anonymize", .. args], stdout, stderr), stdout.ToString(), stderr.ToString());
    }

    private string WriteZip(string name, params (string Entry, string Content)[] entries)
    {
        var path = Path.Combine(_dir, name);
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var (entry, content) in entries)
        {
            using var writer = new StreamWriter(zip.CreateEntry(entry).Open());
            writer.Write(content);
        }

        return path;
    }

    [Theory]
    [InlineData("../evil.log", "evil.log")]
    [InlineData("a/../../evil.log", "a/evil.log")]
    [InlineData("/abs/evil.log", "abs/evil.log")]
    [InlineData("C:/evil.log", "C_/evil.log")]
    [InlineData(@"a\b\evil.log", "a/b/evil.log")]
    [InlineData("a/./b.log", "a/b.log")]
    [InlineData("normal/name.log", "normal/name.log")]
    public void Zip_entry_names_are_made_safe(string given, string expected) =>
        Assert.Equal(expected, AnonymizeCommand.SafeEntryName(given, isDirectory: false));

    [Fact]
    public void Nested_zip_is_named_and_fails_the_run()
    {
        var zip = WriteZip("logs.zip", ("app.log", "bob@x.test"), ("inner.zip", "bob@x.test"));

        var (code, _, err) = RunCli(zip);

        Assert.Equal(1, code);
        Assert.Contains("'inner.zip' was copied unchanged", err);
        Assert.Contains("nested ZIP", err);
        Assert.Contains("NOT", err);
    }

    [Fact]
    public void Copied_entries_are_named_in_a_warning()
    {
        var zip = WriteZip("logs.zip", ("app.log", "bob@x.test"), ("data.bin", "bob@x.test"));

        var (code, _, err) = RunCli(zip);

        Assert.Equal(0, code);
        Assert.Contains("'data.bin' was copied unchanged", err);
        Assert.Contains("still holds its original data", err);
    }

    [Fact]
    public void Traversal_and_duplicate_entry_names_are_renamed_and_reported()
    {
        var zip = WriteZip("logs.zip",
                           ("../evil.log", "bob@x.test"),
                           ("a.log", "one@x.test"),
                           ("a.log", "two@x.test"));

        var (code, _, err) = RunCli(zip);

        Assert.Equal(0, code);
        Assert.Contains("'../evil.log' -> 'evil.log'", err);
        Assert.Contains("duplicate name", err);
        using var result = ZipFile.OpenRead(Path.Combine(_dir, "logs.anonymized.zip"));
        Assert.Equal(["evil.log", "a.log", "a (2).log"],
                     result.Entries.Select(e => e.FullName).ToArray());
    }

    [Fact]
    public void A_line_past_the_ceiling_fails_the_file_and_writes_nothing()
    {
        var src = Path.Combine(_dir, "long.log");
        File.WriteAllText(src, new string('x', AnonymizeCommand.MaxLineChars + 1));

        var (code, _, err) = RunCli(src);

        Assert.Equal(1, code);
        Assert.Contains("longer than", err);
        Assert.False(File.Exists(Path.Combine(_dir, "long.anonymized.log")));
    }

    [Fact]
    public void An_oversized_rules_file_is_refused()
    {
        var config = Path.Combine(_dir, "rules.json");
        File.WriteAllText(config, new string(' ', (int)AnonymizeCommand.MaxConfigBytes + 1));
        var src = Path.Combine(_dir, "a.log");
        File.WriteAllText(src, "bob@x.test");

        var (code, _, err) = RunCli(src, "-c", config);

        Assert.Equal(2, code);
        Assert.Contains("limit for a rules file", err);
    }
}
