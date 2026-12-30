using System.ClientModel;
using System.ClientModel.Primitives;
using Anthropic;
using Microsoft.Extensions.AI;
using OpenAI;
using OpenAI.Chat;
using OpenAI.Responses;

namespace LogAnalyzer.Services.Ai;

/// <summary>
/// The model abstraction. It turns the user's settings into a Microsoft.Extensions.AI <see cref="IChatClient"/>,
/// and everything above it (the Agent Framework agent, the explain flow) only sees that interface. Adding a
/// model means adding a case here; the callers do not change.
/// </summary>
public interface IAiChatClientFactory
{
    /// <param name="http">The HTTP client every request goes through. Tests pass a fake; the app passes <see cref="AiChatClientFactory.SharedHttp"/>.</param>
    IChatClient Create(AiSettings settings, HttpClient http);
}

/// <summary>
/// The vendor SDKs behind <see cref="IChatClient"/>: the Anthropic SDK for Claude, and the OpenAI SDK for
/// ChatGPT and other OpenAI-format servers (local models and gateways).
/// </summary>
public sealed class AiChatClientFactory : IAiChatClientFactory
{
    /// Ceiling on a provider answer read through <see cref="SharedHttp"/>, the same bound the
    /// Gemini client applies to its own reading. Answers are capped at about a thousand output
    /// tokens, so this only refuses a body no real answer could need.
    /// </summary>
    public const long MaxResponseBytes = GeminiChatClient.MaxResponseBytes;

    /// <summary>
    /// The app's one HTTP client. A client per request would exhaust sockets. Every answer through
    /// it is byte-capped in the handler, because the vendor SDKs do their own reading and would
    /// otherwise buffer whatever a provider or gateway chose to send. Redirects go through
    /// <see cref="AiRedirectHandler"/>, so a provider endpoint cannot bounce the API key to
    /// another host in a custom header.
    /// </summary>
    public static readonly HttpClient SharedHttp = new(
        new CappedResponseHandler(MaxResponseBytes, "The AI provider's answer",
            new AiRedirectHandler(new SocketsHttpHandler { AllowAutoRedirect = false })))
    {
        Timeout = TimeSpan.FromMinutes(2),
    };

    /// <summary>Claude requires an output cap. Explanations are short, so this is ample.</summary>
    public const int AnthropicMaxTokens = 1024;

    public static readonly AiChatClientFactory Default = new();

    public IChatClient Create(AiSettings settings, HttpClient http) => settings.Kind switch
    {
        AiProviderKind.Anthropic => CreateAnthropic(settings, http),
        AiProviderKind.GeminiNative => new GeminiChatClient(http, settings.BaseUrl, settings.Model, settings.ApiKey ?? ""),
        AiProviderKind.ResponsesApi => CreateResponsesApi(settings, http),
        _ => CreateOpenAiFormat(settings, http),
    };

    private static IChatClient CreateAnthropic(AiSettings settings, HttpClient http)
    {
        var client = new AnthropicClient
        {
            ApiKey = settings.ApiKey!.Trim(),
            BaseUrl = AiEndpoints.Root(settings.BaseUrl),
            HttpClient = http,
        };
        return client.AsIChatClient(settings.Model.Trim(), AnthropicMaxTokens);
    }

    private static IChatClient CreateOpenAiFormat(AiSettings settings, HttpClient http)
    {
        // The OpenAI SDK always needs a credential object. A local server without auth ignores the placeholder.
        var credential = new ApiKeyCredential(settings.HasKey ? settings.ApiKey!.Trim() : "no-key");
        var options = new OpenAIClientOptions
        {
            Endpoint = new Uri(AiEndpoints.V1(settings.BaseUrl)),
            Transport = new HttpClientPipelineTransport(http),
        };
        return new ChatClient(settings.Model.Trim(), credential, options).AsIChatClient();
    }

    /// <summary>The OpenAI Responses API (<c>/v1/responses</c>), which newer OpenAI models and some gateways serve instead of chat-completions.</summary>
#pragma warning disable OPENAI001 // The Responses client is marked experimental by the SDK; the adapter is the supported way to use it here.
    private static IChatClient CreateResponsesApi(AiSettings settings, HttpClient http)
    {
        var credential = new ApiKeyCredential(settings.HasKey ? settings.ApiKey!.Trim() : "no-key");
        var options = new ResponsesClientOptions
        {
            Endpoint = new Uri(AiEndpoints.V1(settings.BaseUrl)),
            Transport = new HttpClientPipelineTransport(http),
        };
        return new ResponsesClient(credential, options).AsIChatClient(settings.Model.Trim());
    }
#pragma warning restore OPENAI001
}

/// <summary>
/// Follows redirects for AI provider calls without handing the API key to the redirect target.
/// The default handler strips <c>Authorization</c> on a cross-host redirect but keeps custom
/// key headers (<c>x-api-key</c>, <c>x-goog-api-key</c>, …), so a compromised or hostile
/// endpoint answering 307/308 towards a third party would receive the key there. This handler
/// follows redirects itself (the inner handler must not), and when the host changes — or the
/// scheme downgrades from https to http — every credential-shaped header is removed from the
/// redirected request. Same-host redirects keep their headers, so a gateway that canonicalises
/// its own path keeps working. More than <see cref="MaxRedirects"/> hops is an explicit error,
/// never a silent stop.
/// </summary>
public sealed class AiRedirectHandler : DelegatingHandler
{
    /// <summary>Redirect hops followed before the call is refused.</summary>
    public const int MaxRedirects = 5;

    public AiRedirectHandler(HttpMessageHandler innerHandler) : base(innerHandler)
    {
    }

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request, CancellationToken cancellationToken)
    {
        // The body is buffered once so a 307/308 hop can resend it; AI request bodies are the
        // prompt the user already approved, bounded by the preview builders.
        var body = request.Content is null
            ? null
            : await request.Content.ReadAsByteArrayAsync(cancellationToken);

        var current = request;
        for (var hop = 0; ; hop++)
        {
            var response = await base.SendAsync(current, cancellationToken);
            if (!IsRedirect(response.StatusCode) || response.Headers.Location is not { } location)
                return response;

            if (hop >= MaxRedirects)
            {
                response.Dispose();
                throw new HttpRequestException(
                    $"The provider redirected more than {MaxRedirects} times; check the provider address.");
            }

            var target = new Uri(current.RequestUri!, location);
            var next = CloneForRedirect(current, target, response.StatusCode, body);
            response.Dispose();
            if (!ReferenceEquals(current, request))
                current.Dispose();
            current = next;
        }
    }

    private static bool IsRedirect(System.Net.HttpStatusCode status) =>
        (int)status is 301 or 302 or 303 or 307 or 308;

    private static HttpRequestMessage CloneForRedirect(
        HttpRequestMessage request, Uri target, System.Net.HttpStatusCode status, byte[]? body)
    {
        // 301/302/303 turn the request into a GET without a body (except HEAD); 307/308 keep
        // method and body exactly.
        var dropBody = (int)status is 301 or 302 or 303 && request.Method != HttpMethod.Head;
        var clone = new HttpRequestMessage(
            dropBody ? HttpMethod.Get : request.Method, target)
        {
            Version = request.Version,
            VersionPolicy = request.VersionPolicy,
        };

        var stripCredentials = !string.Equals(
                request.RequestUri!.Host, target.Host, StringComparison.OrdinalIgnoreCase)
            || request.RequestUri.Port != target.Port
            || (request.RequestUri.Scheme == Uri.UriSchemeHttps
                && target.Scheme == Uri.UriSchemeHttp);
        foreach (var header in request.Headers)
        {
            if (stripCredentials && IsCredentialHeader(header.Key)) continue;
            clone.Headers.TryAddWithoutValidation(header.Key, header.Value);
        }

        if (!dropBody && body is not null)
        {
            clone.Content = new ByteArrayContent(body);
            if (request.Content is not null)
            {
                foreach (var header in request.Content.Headers)
                    clone.Content.Headers.TryAddWithoutValidation(header.Key, header.Value);
            }
        }

        foreach (var option in request.Options)
            clone.Options.Set(new HttpRequestOptionsKey<object?>(option.Key), option.Value);

        return clone;
    }

    /// <summary>Headers that carry a credential, by name — known ones and anything shaped like one.</summary>
    internal static bool IsCredentialHeader(string name) =>
        name.Equals("Authorization", StringComparison.OrdinalIgnoreCase)
        || name.Equals("Cookie", StringComparison.OrdinalIgnoreCase)
        || name.Contains("api-key", StringComparison.OrdinalIgnoreCase)
        || name.Contains("apikey", StringComparison.OrdinalIgnoreCase)
        || name.Contains("auth", StringComparison.OrdinalIgnoreCase)
        || name.Contains("token", StringComparison.OrdinalIgnoreCase)
        || name.Contains("secret", StringComparison.OrdinalIgnoreCase)
        || name.Contains("key", StringComparison.OrdinalIgnoreCase);
}
