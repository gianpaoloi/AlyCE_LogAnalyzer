using System.Net;
using System.Text;
using LogAnalyzer.Models;
using LogAnalyzer.Models.Query;
using LogAnalyzer.Services;
using LogAnalyzer.Services.Ai;
using LogAnalyzer.Services.Storage;
using Microsoft.JSInterop;
using Xunit;

namespace LogAnalyzer.Tests;

/// <summary>
/// Phase 2 security, block B: regex timeout enforcement in Live/Explorer (R8), the extended
/// redactor and feedback masking (S4/S5), fallback-secret warning state and keyring orphan
/// deletion (S3/S7), credential headers on redirects (S8), and logging without userinfo or
/// secrets (S9). Secret-shaped test values are built, never real credentials.
/// </summary>
public class SecurityPhase2BlockBTests
{
    // ------------------------------------------------------------------ redactor (S4)

    [Fact]
    public void Redact_masks_a_bare_jwt()
    {
        var jwt = "eyJ" + new string('a', 20) + "." + new string('b', 20) + "." + new string('c', 20);

        var (text, count) = AiRedactor.Redact($"token {jwt} expired");

        Assert.Equal("token [jwt] expired", text);
        Assert.Equal(1, count);
    }

    [Fact]
    public void Redact_masks_provider_and_github_keys_wherever_they_appear()
    {
        var openAi = "sk-" + new string('A', 32);
        var anthropic = "sk-ant-" + new string('B', 32);
        var github = "ghp_" + new string('C', 36);
        var githubPat = "github_pat_" + new string('D', 40);

        var (text, _) = AiRedactor.Redact($"keys {openAi} {anthropic} {github} {githubPat} end");

        Assert.DoesNotContain(openAi, text);
        Assert.DoesNotContain(anthropic, text);
        Assert.DoesNotContain(github, text);
        Assert.DoesNotContain(githubPat, text);
        Assert.Contains("[api key]", text);
        Assert.Contains("[github token]", text);
    }

    [Fact]
    public void Redact_masks_a_pem_private_key_block_and_a_truncated_one()
    {
        var body = string.Join("\n", Enumerable.Repeat(new string('A', 64), 4));
        var pem = $"-----BEGIN RSA PRIVATE KEY-----\n{body}\n-----END RSA PRIVATE KEY-----";

        var (text, _) = AiRedactor.Redact($"before\n{pem}\nafter");
        Assert.Equal("before\n[private key]\nafter", text);

        var (truncated, _) = AiRedactor.Redact($"-----BEGIN PRIVATE KEY-----\n{body}");
        Assert.Equal("[private key]", truncated);
    }

    [Fact]
    public void Redact_masks_credentials_in_a_url_but_keeps_scheme_and_host()
    {
        var (text, _) = AiRedactor.Redact(
            "connect https://alice:s3cret-value@grafana.example:3000/d/abc and postgres://bob:pw@db.example/logs");

        Assert.Contains("https://[redacted]@grafana.example:3000/d/abc", text);
        Assert.Contains("postgres://[redacted]@db.example/logs", text);
        Assert.DoesNotContain("alice", text);
        Assert.DoesNotContain("s3cret-value", text);
        Assert.DoesNotContain("bob:pw", text);
    }

    [Fact]
    public void Redact_masks_quoted_passwords_with_spaces_basic_and_cookies()
    {
        var basic = Convert.ToBase64String(Encoding.UTF8.GetBytes("alice:s3cret-value"));
        var (text, _) = AiRedactor.Redact(
            $"\"password\": \"my pass phrase\" Authorization: Basic {basic}\n" +
            "Cookie: grafana_session=abc123; other=xyz\nnext line");

        Assert.DoesNotContain("my pass phrase", text);
        Assert.Contains("\"password\": \"[redacted]\"", text);
        Assert.DoesNotContain(basic, text);
        // The "authorization:" name rule masks the word Basic as well; either way it is gone.
        Assert.Contains("Authorization: [redacted]", text);
        Assert.DoesNotContain("abc123", text);
        Assert.Contains("Cookie: [redacted]", text);
        Assert.Contains("next line", text);
    }

    [Fact]
    public void Redact_masks_secret_query_parameters()
    {
        var (text, _) = AiRedactor.Redact("GET https://api.example/v1?access_token=abc123&model=x&api_key=def456");

        Assert.DoesNotContain("abc123", text);
        Assert.DoesNotContain("def456", text);
        Assert.Contains("model=x", text);
    }

    // ------------------------------------------------------------------ regex budget (R8)

    [Fact]
    public void A_message_rule_longer_than_the_query_limit_is_refused_explicitly()
    {
        var rule = new MessageRule { Text = new string('a', CompiledMessageRule.MaxTextLength + 1), UseRegex = true };

        Assert.NotNull(rule.Error);
        Assert.Contains("too long", rule.Error);
        Assert.False(rule.IsActive);

        var atLimit = new MessageRule { Text = new string('a', CompiledMessageRule.MaxTextLength), UseRegex = true };
        Assert.Null(atLimit.Error);
        Assert.True(atLimit.IsActive);
    }

    [Fact]
    public void The_timeout_budget_is_spent_once_and_then_refuses()
    {
        var stats = new QueryEvaluationStats(maxRegexTimeouts: 2);

        stats.NoteRegexTimeout();
        stats.NoteRegexTimeout();
        Assert.False(stats.IsTooSlow);
        stats.ThrowIfTooSlow();

        stats.NoteRegexTimeout();
        Assert.True(stats.IsTooSlow);
        Assert.Throws<QueryTooSlowException>(() => stats.ThrowIfTooSlow());
    }

    [Fact]
    public void The_live_text_query_is_suspended_after_its_timeout_budget_and_editing_lifts_it()
    {
        var buffer = new LiveEntryBuffer { TextFilter = "/(?=a)(a+)+$/" };
        var hostile = new string('a', 40) + "b";
        var batch = Enumerable.Range(0, 30)
            .Select(_ => new LogEntry { Level = "INFO", Message = hostile, Logger = "A.B" })
            .ToArray();

        buffer.Ingest(batch);

        // The first budget+1 entries timed out and did not match; once suspended, the rest
        // pass unfiltered instead of each burning another 100 ms on the producer thread.
        Assert.True(buffer.RegexFilterSuspended);
        Assert.Equal(LiveEntryBuffer.MaxLiveRegexTimeouts + 1, buffer.RegexTimeouts);
        Assert.Equal(30 - (LiveEntryBuffer.MaxLiveRegexTimeouts + 1), buffer.BufferedCount);

        buffer.TextFilter = "aaaa";
        Assert.False(buffer.RegexFilterSuspended);
        buffer.Ingest(new[] { new LogEntry { Level = "INFO", Message = hostile, Logger = "A.B" } });
        Assert.False(buffer.RegexFilterSuspended);
    }

    [Fact]
    public void Live_message_rules_share_the_budget_and_an_edit_lifts_the_suspension()
    {
        var buffer = new LiveEntryBuffer();
        var hostile = new string('a', 40) + "b";
        buffer.Ingest(Enumerable.Range(0, 30)
            .Select(_ => new LogEntry { Level = "INFO", Message = hostile, Logger = "A.B" })
            .ToArray());

        var rule = new MessageRule { Text = "(?=a)(a+)+$", UseRegex = true, Mode = MessageFilterMode.Include };
        var filter = new LiveDisplayFilter(
            Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>(), null, null,
            MessageRules: new[] { rule });
        buffer.Rebuild(filter);

        Assert.True(buffer.RegexFilterSuspended);
        Assert.Equal(30 - (LiveEntryBuffer.MaxLiveRegexTimeouts + 1), buffer.Snapshot.Count);

        // Rebuilding with the same rule does not retry it; editing the rule does.
        buffer.Rebuild(filter);
        Assert.True(buffer.RegexFilterSuspended);

        rule.Text = "aaaa";
        buffer.Rebuild(filter);
        Assert.False(buffer.RegexFilterSuspended);
        Assert.Equal(30, buffer.Snapshot.Count);
    }

    // ------------------------------------------------------------------ secrets (S3/S7)

    private sealed class FakeBackend : IKeyringBackend
    {
        public string Name => "Fake keyring";
        public bool Available = true;
        public readonly Dictionary<string, string> Items = [];

        public bool TryStore(string id, string secret)
        {
            if (!Available) return false;
            Items[id] = secret;
            return true;
        }

        public string? TryLookup(string id) =>
            Available && Items.TryGetValue(id, out var secret) ? secret : null;

        public bool TryDelete(string id)
        {
            if (!Available) return false;
            Items.Remove(id);
            return true;
        }
    }

    private sealed class FakeFallback : ISecretProtector
    {
        public string Protect(string plainText) => "sealed:" + plainText;
        public string? Unprotect(string protectedText) =>
            protectedText.StartsWith("sealed:", StringComparison.Ordinal) ? protectedText["sealed:".Length..] : null;
    }

    [Fact]
    public void Delete_removes_the_keyring_entry_behind_a_token()
    {
        var backend = new FakeBackend();
        var protector = new KeyringSecretProtector(backend, new FakeFallback());
        var token = protector.Protect("key-one");
        Assert.Single(backend.Items);

        Assert.True(protector.Delete(token));
        Assert.Empty(backend.Items);
        Assert.Null(protector.Unprotect(token));

        // Fallback values have no separate entry; nothing-to-delete is reported, not hidden.
        Assert.True(protector.Delete(KeyringSecretProtector.FallbackPrefix + "sealed:key"));
        Assert.False(protector.Delete(null));
        Assert.False(protector.Delete(""));
    }

    [Fact]
    public void Fallback_protection_is_exposed_as_state_not_only_logged()
    {
        var backend = new FakeBackend();
        var protector = new KeyringSecretProtector(backend, new FakeFallback());

        protector.Protect("key-one");
        Assert.False(protector.UsesFallbackProtection);

        // A successful re-seal into the keyring is not fallback use.
        Assert.NotNull(protector.TryReseal("sealed:old-key"));
        Assert.False(protector.UsesFallbackProtection);

        backend.Available = false;
        var token = protector.Protect("key-two");
        Assert.StartsWith(KeyringSecretProtector.FallbackPrefix, token);
        Assert.True(protector.UsesFallbackProtection);
    }

    [Fact]
    public void A_failed_reseal_marks_fallback_protection_in_use()
    {
        var backend = new FakeBackend { Available = false };
        var protector = new KeyringSecretProtector(backend, new FakeFallback());

        Assert.Null(protector.TryReseal(KeyringSecretProtector.FallbackPrefix + "sealed:old-key"));
        Assert.True(protector.UsesFallbackProtection);
    }

    /// <summary>Browser storage stand-in: the pathHistory helpers over a dictionary.</summary>
    private sealed class FakeJs : IJSRuntime
    {
        public readonly Dictionary<string, string[]> Storage = [];

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) =>
            InvokeAsync<TValue>(identifier, CancellationToken.None, args);

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args)
        {
            object? result = identifier switch
            {
                "pathHistoryLoad" => Storage.TryGetValue((string)args![0]!, out var values) ? values : Array.Empty<string>(),
                "pathHistorySave" => Save(args!),
                _ => null,
            };
            return ValueTask.FromResult((TValue)result!);
        }

        private object? Save(object?[] args)
        {
            var values = (string[])args[1]!;
            if (values.Length == 0) Storage.Remove((string)args[0]!);
            else Storage[(string)args[0]!] = values;
            return null;
        }
    }

    private sealed class TempDb : IDisposable
    {
        public readonly string Folder = Path.Combine(Path.GetTempPath(), "alyce-tests", Guid.NewGuid().ToString("N"));
        public AppDatabase Db => new(Path.Combine(Folder, "alyce.db"));

        public void Dispose()
        {
            try
            {
                if (Directory.Exists(Folder)) Directory.Delete(Folder, recursive: true);
            }
            catch (IOException)
            {
                // A locked file in the temp folder is left for the system to clean up.
            }
        }
    }

    [Fact]
    public async Task Rotating_and_removing_a_provider_deletes_its_old_keyring_secret()
    {
        using var temp = new TempDb();
        var backend = new FakeBackend();
        var protector = new KeyringSecretProtector(backend, new FakeFallback());
        var data = new AiDataRepository(temp.Db);
        var store = new AiSettingsStore(new AiLegacyImport(new FakeJs(), data), data, protector);
        AiProviderConfig Config(string key) => new("p1", "Provider",
            new AiSettings(AiProviderKind.Gateway, "http://localhost:4000", "model", key));

        Assert.True(await store.SaveAsync(Config("key-one")));
        Assert.Equal(["key-one"], backend.Items.Values);

        Assert.True(await store.SaveAsync(Config("key-two")));
        Assert.Equal(["key-two"], backend.Items.Values);

        await store.RemoveAsync("p1");
        Assert.Empty(backend.Items);
        Assert.False(store.UsesFallbackSecretProtection);
    }

    [Fact]
    public async Task Rotating_and_forgetting_grafana_sign_in_deletes_its_old_keyring_secrets()
    {
        using var temp = new TempDb();
        var backend = new FakeBackend();
        var protector = new KeyringSecretProtector(backend, new FakeFallback());
        var repo = new GrafanaRepository(temp.Db);
        var js = new FakeJs();
        var store = new GrafanaPresetStore(js, protector, repo, new GrafanaLegacyImport(js, protector, repo));

        Assert.True(await store.SaveSignInAsync(
            new GrafanaSignIn("https://grafana.example", "uid", "token-one", "cookie-one", UseToken: true)));
        Assert.Equal(2, backend.Items.Count);

        Assert.True(await store.SaveSignInAsync(
            new GrafanaSignIn("https://grafana.example", "uid", "token-two", "cookie-two", UseToken: true)));
        Assert.Equal(
            new[] { "cookie-two", "token-two" },
            backend.Items.Values.OrderBy(v => v, StringComparer.Ordinal));

        await store.ForgetSignInAsync();
        Assert.Empty(backend.Items);
    }

    // ------------------------------------------------------------------ redirects (S8)

    private sealed record CapturedRequest(Uri Uri, Dictionary<string, string> Headers, string? Body, HttpMethod Method);

    private sealed class StubHandler(Func<int, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public readonly List<CapturedRequest> Requests = [];

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(new CapturedRequest(
                request.RequestUri!,
                request.Headers.ToDictionary(h => h.Key, h => string.Join(",", h.Value), StringComparer.OrdinalIgnoreCase),
                request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken),
                request.Method));
            return respond(Requests.Count - 1);
        }
    }

    private static HttpResponseMessage Redirect(string location, HttpStatusCode status = HttpStatusCode.TemporaryRedirect)
    {
        var response = new HttpResponseMessage(status);
        response.Headers.Location = new Uri(location, UriKind.RelativeOrAbsolute);
        return response;
    }

    private static HttpRequestMessage KeyedRequest(string url)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent("{\"prompt\":\"hi\"}", Encoding.UTF8, "application/json"),
        };
        request.Headers.TryAddWithoutValidation("Authorization", "Bearer key-value");
        request.Headers.TryAddWithoutValidation("x-api-key", "key-value");
        request.Headers.TryAddWithoutValidation("x-goog-api-key", "key-value");
        request.Headers.TryAddWithoutValidation("X-Custom", "keep-me");
        return request;
    }

    [Fact]
    public async Task A_cross_host_redirect_strips_credential_headers_but_keeps_the_body()
    {
        var stub = new StubHandler(hop => hop == 0
            ? Redirect("https://other.example/v1/messages")
            : new HttpResponseMessage(HttpStatusCode.OK));
        using var http = new HttpClient(new AiRedirectHandler(stub));

        using var response = await http.SendAsync(KeyedRequest("https://api.example/v1/messages"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(2, stub.Requests.Count);
        var second = stub.Requests[1];
        Assert.False(second.Headers.ContainsKey("Authorization"));
        Assert.False(second.Headers.ContainsKey("x-api-key"));
        Assert.False(second.Headers.ContainsKey("x-goog-api-key"));
        Assert.Equal("keep-me", second.Headers["X-Custom"]);
        Assert.Equal("{\"prompt\":\"hi\"}", second.Body);
        Assert.Equal(HttpMethod.Post, second.Method);
    }

    [Fact]
    public async Task A_same_host_redirect_keeps_credential_headers()
    {
        var stub = new StubHandler(hop => hop == 0
            ? Redirect("/v2/messages")
            : new HttpResponseMessage(HttpStatusCode.OK));
        using var http = new HttpClient(new AiRedirectHandler(stub));

        using var response = await http.SendAsync(KeyedRequest("https://api.example/v1/messages"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("key-value", stub.Requests[1].Headers["x-api-key"]);
    }

    [Fact]
    public async Task An_https_to_http_downgrade_strips_credential_headers()
    {
        var stub = new StubHandler(hop => hop == 0
            ? Redirect("http://api.example/v1/messages")
            : new HttpResponseMessage(HttpStatusCode.OK));
        using var http = new HttpClient(new AiRedirectHandler(stub));

        using var response = await http.SendAsync(KeyedRequest("https://api.example/v1/messages"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False(stub.Requests[1].Headers.ContainsKey("x-api-key"));
        Assert.False(stub.Requests[1].Headers.ContainsKey("Authorization"));
    }

    [Fact]
    public async Task Too_many_redirects_is_an_explicit_error()
    {
        var stub = new StubHandler(_ => Redirect("https://api.example/loop"));
        using var http = new HttpClient(new AiRedirectHandler(stub));

        var error = await Assert.ThrowsAsync<HttpRequestException>(
            () => http.SendAsync(KeyedRequest("https://api.example/v1/messages")));
        Assert.Contains("redirected more than", error.Message);
        Assert.Equal(AiRedirectHandler.MaxRedirects + 1, stub.Requests.Count);
    }

    // ------------------------------------------------------------------ logging (S9)

    [Fact]
    public void Provider_settings_reject_credentials_in_the_address()
    {
        var settings = new AiSettings(
            AiProviderKind.Gateway, "https://alice:s3cret-value@gateway.example/v1", "model", "key-value");

        var problem = settings.Validate();

        Assert.NotNull(problem);
        Assert.Contains("user name and password", problem);
        Assert.DoesNotContain("s3cret-value", problem);
    }

    [Fact]
    public void Described_authorities_never_carry_userinfo()
    {
        Assert.Equal("https://gateway.example:8443",
            AiEndpoints.DescribeAuthority("https://alice:s3cret-value@gateway.example:8443/v1?token=abc"));
        Assert.Equal("(invalid address)", AiEndpoints.DescribeAuthority("not an address with s3cret-value"));
        Assert.Equal("https://grafana.example",
            GrafanaLokiClient.OriginOf("https://alice:s3cret-value@grafana.example/explore"));

        var link = GrafanaExploreLinkParser.TryParse(
            "https://alice:s3cret-value@grafana.example/explore?var-ds=uid&from=now-7d&to=now");
        Assert.NotNull(link);
        Assert.Equal("https://grafana.example", link.BaseUrl);
    }

    [Fact]
    public void Failure_messages_mask_the_key_userinfo_and_secret_shapes()
    {
        var key = "sk-" + new string('E', 32);
        var settings = new AiSettings(
            AiProviderKind.Gateway, "https://alice:s3cret-value@gateway.example/v1", "model", key);
        var cause = new HttpRequestException(
            $"POST https://alice:s3cret-value@gateway.example/v1 failed with key {key} and ghp_{new string('F', 36)}");

        var failure = AiFailure.FromNetwork(cause, settings);

        Assert.DoesNotContain("s3cret-value", failure.Message);
        Assert.DoesNotContain("alice", failure.Message);
        Assert.DoesNotContain(key, failure.Message);
        Assert.DoesNotContain("ghp_", failure.Message);
        Assert.Contains("https://gateway.example", failure.Message);
    }
}
