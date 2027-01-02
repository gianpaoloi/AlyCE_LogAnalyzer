using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Radzen;
using LogAnalyzer.Services;
using LogAnalyzer.Services.Ai;
using LogAnalyzer.Services.Storage;
using LogAnalyzer.Services.Updates;
using LogAnalyzer.Maui.Services;
using System.Diagnostics;

namespace LogAnalyzer.Maui;

public static class MauiProgram
{
	public static MauiApp CreateMauiApp()
	{
		// The file log's settings. Read from appsettings.json once the builder has it; until then, the defaults.
		var logSettings = new LogSettings();

		try
		{
			var builder = MauiApp.CreateBuilder();
			builder
				.UseMauiApp<App>()
				.ConfigureFonts(fonts =>
				{
					fonts.AddFont("OpenSans-Regular.ttf", "OpenSansRegular");
				});

			builder.Services.AddMauiBlazorWebView();

			// Radzen UI services (DialogService, NotificationService, etc.)
			builder.Services.AddRadzenComponents();

			// Same log-analysis services as the server app, but singletons here: the desktop app is
			// one user with one window, and the loaded dataset should survive a WebView reload.
			builder.Services.AddSingleton(sp =>
				LoadGuardrailOptions.FromConfiguration(sp.GetService<IConfiguration>()));
			builder.Services.AddSingleton<LogStore>();
			builder.Services.AddSingleton<LogWatcher>();
			// Receives NLogViewer events over UDP; singleton so a capture survives a WebView reload,
			// and so only one socket per run can be bound to the port.
			builder.Services.AddSingleton<NetworkLogListener>();
			builder.Services.AddScoped<SessionState>();
			// Recently used paths, persisted in the WebView's localStorage.
			builder.Services.AddScoped<PathHistory>();
			// Saved Grafana import presets (same localStorage mechanism).
			builder.Services.AddSingleton<GrafanaRepository>();
			builder.Services.AddScoped<GrafanaLegacyImport>();
			builder.Services.AddScoped<GrafanaPresetStore>();
			// Saved app skins (colour themes) and the active one.
			builder.Services.AddSingleton<SkinRepository>();
			builder.Services.AddScoped<SkinLegacyImport>();
			builder.Services.AddScoped<SkinStore>();
			// Interface languages (built-in and the user's own) and the active one.
			builder.Services.AddSingleton<LanguageRepository>();
			builder.Services.AddScoped<LanguageLegacyImport>();
			builder.Services.AddScoped<LanguageStore>();
			builder.Services.AddScoped<Localizer>();
			// AI provider settings; the key is encrypted with DPAPI before it reaches localStorage.
			// Apply the built-in text before the database can be read by any service.
			var database = new AppDatabase();
			BuiltInText.Apply(database);
			builder.Services.AddSingleton<AppDatabase>(database);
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
			// Encrypts the remembered Grafana token and cookie for this Windows account (DPAPI).
			builder.Services.AddSingleton<ISecretProtector, DpapiSecretProtector>();

			// Update check against this project's GitHub releases.
			//
			// Singleton so GitHub is asked once per run and every page shares the answer — the
			// sidebar asks on each render, and anonymous API calls are rate limited per IP address.
			// Built by a factory rather than by constructor injection because UpdateChecker's other
			// parameters exist for tests and are not registered services.
			builder.Services.AddSingleton(sp => new UpdateChecker(
				UpdateOptions.FromConfiguration(sp.GetRequiredService<IConfiguration>()),
				db: sp.GetRequiredService<AppDatabase>()));
			// This host is the one that can actually update itself: it ships as a per-user Inno Setup
			// package, and re-running that package silently is a supported upgrade.
			builder.Services.AddSingleton<IUpdateInstaller, WindowsUpdateInstaller>();
			// The desktop app can start the Windows Open dialog in the log folder; the browser build cannot.
			builder.Services.AddSingleton<ILogFileDialog, LogAnalyzer.Maui.Services.WindowsLogFileDialog>();
			// Declares this host so feedback can name the installation mode (Inno/winget installer
			// vs portable ZIP) next to the OS, in the preview and in the GitHub issue body.
			builder.Services.AddSingleton(new InstallInfo(HostKind.WindowsDesktop));

			// Built-in defaults first, then appsettings.json beside the executable, read after them so that any key it sets wins.
			// A missing file is fine: the defaults stand.
			// Default log folder - use user's Documents for portability
			string defaultLogFolder = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
			defaultLogFolder = Path.Combine(defaultLogFolder, "AlyCE Logs");

			builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
			{
				["LogAnalyzer:DefaultLogFolder"] = defaultLogFolder,
			});
			builder.Configuration.AddJsonFile(
				Path.Combine(AppContext.BaseDirectory, "appsettings.json"), optional: true, reloadOnChange: false);

			// Read after the defaults and the settings file, so their values win. Failures before this point are
			// written only to the debugger.
			logSettings = LogSettings.FromConfiguration(builder.Configuration);

			// Standard logging: the debugger and the daily app log file are both providers of the same ILogger pipeline.
			builder.Logging.ClearProviders();
			builder.Logging.AddDebug();
			builder.Logging.AddAppFileLog(logSettings);

#if DEBUG
			builder.Services.AddBlazorWebViewDeveloperTools();
#endif

			var app = builder.Build();

			var startup = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Startup");
			startup.LogInformation("Starting AlyCE Log Analyzer {Version} ({Commit}) on {OS}; log settings: {Settings}",
				AppVersion.Display, AppVersion.ShortCommit ?? "no commit", Environment.OSVersion, logSettings);

			AppDomain.CurrentDomain.UnhandledException += (_, e) =>
			{
				if (e.ExceptionObject is Exception exception)
					startup.LogCritical(exception, "Unhandled exception; process terminating: {IsTerminating}", e.IsTerminating);
				else
					startup.LogCritical("Unhandled non-exception object {ExceptionObject}; process terminating: {IsTerminating}",
						e.ExceptionObject, e.IsTerminating);
			};
			TaskScheduler.UnobservedTaskException += (_, e) =>
			{
				try
				{
					startup.LogError(e.Exception, "Unobserved task exception");
				}
				catch (Exception loggingException)
				{
					Debug.WriteLine($"ERROR logging unobserved task exception: {loggingException}");
				}
				finally
				{
					e.SetObserved();
				}
			};

			Debug.WriteLine("MauiApp created successfully");
			return app;
		}
		catch (Exception ex)
		{
			Debug.WriteLine($"ERROR creating MauiApp: {ex}");
			try
			{
				using var provider = new FileLoggerProvider(logSettings);
				provider.CreateLogger("Startup").LogCritical(ex, "The app could not be built");
			}
			catch (Exception loggingException)
			{
				// Preserve the startup exception if diagnostics themselves fail.
				Debug.WriteLine($"ERROR logging startup failure: {loggingException}");
			}
			throw;
		}
	}
}
