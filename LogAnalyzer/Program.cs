using LogAnalyzer.Components;
using LogAnalyzer.Services;
using LogAnalyzer.Services.Ai;
using LogAnalyzer.Services.Storage;
using LogAnalyzer.Services.Updates;
using Radzen;

var builder = WebApplication.CreateBuilder(args);

// This host exposes local log and AI configuration data, so it is only permitted to bind to loopback.
var bindUrl = builder.Configuration["LogAnalyzer:BindUrl"] ?? "http://127.0.0.1:5000";
var bindUri = Uri.TryCreate(bindUrl, UriKind.Absolute, out var configuredUri) ? configuredUri : null;
var isLoopback = bindUri is not null &&
                 (bindUri.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
                  System.Net.IPAddress.TryParse(bindUri.Host, out var address) && System.Net.IPAddress.IsLoopback(address));
if (!isLoopback || bindUri!.Scheme != Uri.UriSchemeHttp)
{
    throw new InvalidOperationException(
        "LogAnalyzer only permits loopback binds because this host has no authentication. " +
        "Set LogAnalyzer:BindUrl to an HTTP localhost or loopback address.");
}
var bindAddress = bindUri.Host.Equals("::1", StringComparison.Ordinal)
    ? System.Net.IPAddress.IPv6Loopback
    : System.Net.IPAddress.Loopback;
builder.WebHost.ConfigureKestrel(options =>
    options.Listen(bindAddress, bindUri.Port));

// Standard logging: the console and the daily app log file are both providers of the same ILogger pipeline.
// The file log reads its settings from appsettings.json, which the builder has just loaded.
var logSettings = LogSettings.FromConfiguration(builder.Configuration);
builder.Logging.AddAppFileLog(logSettings);

// Add services to the container.
builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents(options =>
    {
        // Bounded circuit state: each circuit holds its own dataset, watcher and listener,
        // so retained disconnected circuits are capped well below the framework default.
        options.DisconnectedCircuitMaxRetained = WebHostSecurity.MaxRetainedDisconnectedCircuits;
        options.DisconnectedCircuitRetentionPeriod = WebHostSecurity.DisconnectedCircuitRetention;
        options.MaxBufferedUnacknowledgedRenderBatches = 10;
    });
// A generous ceiling on concurrent circuits, enforced by LimitedCircuitHandler below.
builder.Services.AddSingleton<CircuitLimiter>();
builder.Services.AddScoped<Microsoft.AspNetCore.Components.Server.Circuits.CircuitHandler, LimitedCircuitHandler>();

// Radzen Blazor component services (dialogs, notifications, tooltips, context menus).
builder.Services.AddRadzenComponents();

// Log-analysis services. LogStore holds the loaded dataset; LogWatcher tails a live file.
//
// Scoped, not singleton: in this host a scope is one user's SignalR circuit. As singletons, every
// visitor shared one dataset and one tail — whoever loaded a folder showed their logs to everybody
// else on the server, the "include DEBUG" checkbox was global, and either user could stop the
// other's watch. Scoped still outlives page navigation, which is all the pages rely on.
//
// NOTE: this host has no authentication, and both the file browser and the watcher will read any
// path the machine can reach. Startup below rejects non-loopback binds.
builder.Services.AddSingleton(LoadGuardrailOptions.FromConfiguration(builder.Configuration));
builder.Services.AddScoped<LogStore>();
builder.Services.AddScoped<LogWatcher>();
// Receives NLogViewer events over UDP. Scoped for the same reason as the watcher — but note that
// the port is a machine-wide resource: a second circuit that starts the listener on the same port
// gets "already in use" rather than a share of the events, which is reported on the page.
builder.Services.AddScoped<NetworkLogListener>();
// Per-circuit UI state so filters persist across page navigation.
builder.Services.AddScoped<SessionState>();
// Recently used paths, persisted in the browser's localStorage.
builder.Services.AddScoped<PathHistory>();
// Saved Grafana import presets (same localStorage mechanism).
builder.Services.AddSingleton<GrafanaRepository>();
builder.Services.AddScoped<GrafanaLegacyImport>();
builder.Services.AddScoped<GrafanaPresetStore>();
// Saved app skins (colour themes) and the active one, in the browser's localStorage.
builder.Services.AddSingleton<SkinRepository>();
builder.Services.AddScoped<SkinLegacyImport>();
builder.Services.AddScoped<SkinStore>();
// Interface languages (built-in and the user's own) and the active one.
builder.Services.AddSingleton<LanguageRepository>();
builder.Services.AddScoped<LanguageLegacyImport>();
builder.Services.AddScoped<LanguageStore>();
builder.Services.AddScoped<Localizer>();
// AI provider settings (the key is encrypted before it reaches the browser's storage).
// The app database. The built-in text and prompts are copied into it here, before anything reads them.
var database = new AppDatabase();
BuiltInText.Apply(database);
builder.Services.AddSingleton(database);
builder.Services.AddSingleton<AnonymizerSettings>();
builder.Services.AddSingleton<LoadLimitsSettings>();
builder.Services.AddSingleton<PreferencesSettings>();
builder.Services.AddSingleton<SavedViewsSettings>();
builder.Services.AddSingleton<LogAnalyzer.Services.Analysis.ReportTemplateSettings>();
builder.Services.AddSingleton<LogAnalyzer.Services.Analysis.SavedPrompts>();
builder.Services.AddSingleton<LogAnalyzer.Services.Analysis.HtmlTemplateStore>();
builder.Services.AddSingleton<AiDataRepository>();
builder.Services.AddScoped<AiLegacyImport>();
builder.Services.AddScoped<AiSettingsStore>();
builder.Services.AddScoped<AiUsageStore>();
// Saved secrets (AI key, Grafana token/cookie): on macOS/Linux they live in the OS keyring
// (Keychain / Secret Service), because Data Protection keys are not encrypted at rest there;
// Data Protection remains the fallback when no keyring is reachable, and on Windows, where its
// keys are DPAPI-protected. Existing values migrate on first read (see KeyringSecretProtector).
builder.Services.AddSingleton<ISecretProtector>(sp => SecretProtectorFactory.Create(
    new DataProtectionSecretProtector(sp.GetRequiredService<Microsoft.AspNetCore.DataProtection.IDataProtectionProvider>()),
    sp.GetRequiredService<ILoggerFactory>().CreateLogger("SecretProtector")));

// Update check against this project's GitHub releases. Singleton so one server asks GitHub once per
// interval rather than once per visitor — anonymous API calls are rate limited per IP address.
builder.Services.AddSingleton(sp => new UpdateChecker(
    UpdateOptions.FromConfiguration(sp.GetRequiredService<IConfiguration>()),
    db: sp.GetRequiredService<LogAnalyzer.Services.Storage.AppDatabase>()));
// Nothing here can install anything: this host is a published folder someone replaces, and the
// browser showing the UI is usually not even on the machine running it.
builder.Services.AddSingleton<IUpdateInstaller>(_ => new UnsupportedUpdateInstaller(
    "This is the self-hosted web build, which cannot update itself. Download the new version from " +
    "GitHub and replace the published folder."));

// The browser cannot start its file picker in a folder, so the feedback page uses the browser's picker here.
builder.Services.AddSingleton<ILogFileDialog>(new UnsupportedLogFileDialog());

// Declares this host so feedback can name the installation mode (Linux/macOS web archive vs a
// hand-copied publish folder) next to the OS, in the preview and in the GitHub issue body.
builder.Services.AddSingleton(new InstallInfo(HostKind.Web));

// SignalR payloads: generous for a pasted log excerpt and the chunked file uploads, bounded
// so a client cannot make the process buffer arbitrarily large messages (see WebHostSecurity).
builder.Services.Configure<Microsoft.AspNetCore.SignalR.HubOptions>(o =>
{
    o.MaximumReceiveMessageSize = WebHostSecurity.MaxSignalRMessageBytes;
    o.KeepAliveInterval = TimeSpan.FromSeconds(15);
    o.ClientTimeoutInterval = TimeSpan.FromSeconds(60);
    o.StreamBufferCapacity = 10;
});

var app = builder.Build();
app.Urls.Clear();
app.Urls.Add(bindUrl);

var startup = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Startup");
startup.LogInformation("Starting AlyCE Log Analyzer {Version} ({Commit}) on {OS}; log settings: {Settings}",
    AppVersion.Display, AppVersion.ShortCommit ?? "no commit", Environment.OSVersion, logSettings);

AppDomain.CurrentDomain.UnhandledException += (_, e) =>
    startup.LogCritical(e.ExceptionObject as Exception, "Unhandled exception, the server is stopping");

// Security headers on every response, errors and refusals included: a CSP compatible with
// Blazor/Radzen (no inline script, inline styles only), no MIME sniffing, no referrer leaking
// the loopback address to external links, and no framing. See WebHostSecurity for the policy.
app.Use(async (context, next) =>
{
    foreach (var (name, value) in WebHostSecurity.Headers)
        context.Response.Headers[name] = value;
    // Blazor appends its own "frame-ancestors 'self'" CSP to component responses; replace
    // the header set at send time so exactly the declared policy above is what browsers get.
    context.Response.OnStarting(() =>
    {
        foreach (var (name, value) in WebHostSecurity.Headers)
            context.Response.Headers[name] = value;
        return Task.CompletedTask;
    });
    await next();
});

// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
}

// No authentication, so every request is checked before anything is served (see WebHostGuard):
// a loopback Host header against DNS rebinding, same-origin against cross-site WebSocket
// hijacking of the Blazor hub, and the launcher's per-launch token when one is set, against
// other local users. In code, not only in AllowedHosts configuration, so widening that
// setting cannot reopen the hole.
var accessToken = Environment.GetEnvironmentVariable(WebHostGuard.TokenEnvironmentVariable);
app.Use(async (context, next) =>
{
    var request = context.Request;
    if (!WebHostGuard.IsLoopbackHostHeader(request.Host.Value))
    {
        context.Response.StatusCode = StatusCodes.Status400BadRequest;
        await context.Response.WriteAsync("Bad host.");
        return;
    }

    if (WebHostGuard.IsCrossSiteRequest(
            request.Headers.Origin.ToString(),
            request.Headers["Sec-Fetch-Site"].ToString(),
            request.Host.Value))
    {
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        await context.Response.WriteAsync("Cross-site requests are not accepted.");
        return;
    }

    if (!string.IsNullOrEmpty(accessToken))
    {
        if (WebHostGuard.TokenMatches(request.Cookies[WebHostGuard.TokenCookieName], accessToken))
        {
            await next();
            return;
        }

        // First navigation from the launcher carries the token once; exchange it for a
        // SameSite=Strict cookie and redirect to the same address without it, so the token
        // does not linger in the address bar, history or logs.
        if (HttpMethods.IsGet(request.Method) &&
            WebHostGuard.TokenMatches(request.Query[WebHostGuard.TokenQueryParameter], accessToken))
        {
            context.Response.Cookies.Append(WebHostGuard.TokenCookieName, accessToken, new CookieOptions
            {
                HttpOnly = true,
                SameSite = SameSiteMode.Strict,
                Path = "/",
            });
            var query = string.Join("&", request.Query
                .Where(pair => pair.Key != WebHostGuard.TokenQueryParameter)
                .SelectMany(pair => pair.Value.Select(value =>
                    $"{Uri.EscapeDataString(pair.Key)}={Uri.EscapeDataString(value ?? "")}")));
            context.Response.Redirect(request.Path + (query.Length > 0 ? "?" + query : ""));
            return;
        }

        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        await context.Response.WriteAsync(
            "This AlyCE Log Analyzer instance needs its launch token. Open it from the launcher.");
        return;
    }

    await next();
});

app.UseStaticFiles();
app.UseAntiforgery();

app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode()
    .AddAdditionalAssemblies(typeof(LogAnalyzer.Services.LogStore).Assembly);

app.Run();

/// <summary>
/// Admits Blazor circuits up to <see cref="WebHostSecurity.MaxConcurrentCircuits"/> and refuses
/// the rest, so a local client cannot allocate a dataset per circuit without bound. This is a
/// single-user app; the ceiling is far above a few tabs and reconnects.
/// </summary>
internal sealed class LimitedCircuitHandler(CircuitLimiter limiter)
    : Microsoft.AspNetCore.Components.Server.Circuits.CircuitHandler
{
    private bool _admitted;

    public override Task OnCircuitOpenedAsync(
        Microsoft.AspNetCore.Components.Server.Circuits.Circuit circuit, CancellationToken cancellationToken)
    {
        _admitted = limiter.TryAcquire();
        if (!_admitted)
            throw new InvalidOperationException(
                $"Too many concurrent sessions (limit {WebHostSecurity.MaxConcurrentCircuits}). " +
                "Close another AlyCE Log Analyzer tab and try again.");
        return Task.CompletedTask;
    }

    public override Task OnCircuitClosedAsync(
        Microsoft.AspNetCore.Components.Server.Circuits.Circuit circuit, CancellationToken cancellationToken)
    {
        if (_admitted)
        {
            _admitted = false;
            limiter.Release();
        }
        return Task.CompletedTask;
    }
}
