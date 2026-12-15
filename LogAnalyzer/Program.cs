using LogAnalyzer.Components;
using LogAnalyzer.Services;
using LogAnalyzer.Services.Ai;
using LogAnalyzer.Services.Storage;
using LogAnalyzer.Services.Updates;
using Radzen;

var builder = WebApplication.CreateBuilder(args);

// Standard logging: the console and the daily app log file are both providers of the same ILogger pipeline.
// The file log reads its settings from appsettings.json, which the builder has just loaded.
var logSettings = LogSettings.FromConfiguration(builder.Configuration);
builder.Logging.AddAppFileLog(logSettings);

// Add services to the container.
builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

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
// path the machine can reach. Bind it to localhost, or put it behind auth before exposing it.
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
builder.Services.AddSingleton<AiDataRepository>();
builder.Services.AddScoped<AiLegacyImport>();
builder.Services.AddScoped<AiSettingsStore>();
builder.Services.AddScoped<AiUsageStore>();
// Encrypts the remembered Grafana token and cookie before they reach the browser's storage.
builder.Services.AddSingleton<ISecretProtector, DataProtectionSecretProtector>();

// Update check against this project's GitHub releases. Singleton so one server asks GitHub once per
// interval rather than once per visitor — anonymous API calls are rate limited per IP address.
builder.Services.AddSingleton(sp => new UpdateChecker(
    UpdateOptions.FromConfiguration(sp.GetRequiredService<IConfiguration>())));
// Nothing here can install anything: this host is a published folder someone replaces, and the
// browser showing the UI is usually not even on the machine running it.
builder.Services.AddSingleton<IUpdateInstaller>(_ => new UnsupportedUpdateInstaller(
    "This is the self-hosted web build, which cannot update itself. Download the new version from " +
    "GitHub and replace the published folder."));

// The browser cannot start its file picker in a folder, so the feedback page uses the browser's picker here.
builder.Services.AddSingleton<ILogFileDialog>(new UnsupportedLogFileDialog());

// Allow big SignalR payloads (large filtered tables pushed to the browser).
builder.Services.Configure<Microsoft.AspNetCore.SignalR.HubOptions>(o =>
{
    o.MaximumReceiveMessageSize = 10 * 1024 * 1024;
});

var app = builder.Build();

var startup = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Startup");
startup.LogInformation("Starting AlyCE Log Analyzer {Version} ({Commit}) on {OS}; log settings: {Settings}",
    AppVersion.Display, AppVersion.ShortCommit ?? "no commit", Environment.OSVersion, logSettings);

AppDomain.CurrentDomain.UnhandledException += (_, e) =>
    startup.LogCritical(e.ExceptionObject as Exception, "Unhandled exception, the server is stopping");

// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
}

app.UseStaticFiles();
app.UseAntiforgery();

app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode()
    .AddAdditionalAssemblies(typeof(LogAnalyzer.Services.LogStore).Assembly);

app.Run();
