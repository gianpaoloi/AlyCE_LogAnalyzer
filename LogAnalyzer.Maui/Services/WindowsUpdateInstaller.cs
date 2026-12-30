using System.Diagnostics;
using System.Security.Cryptography;
using LogAnalyzer.Services;
using LogAnalyzer.Services.Updates;

namespace LogAnalyzer.Maui.Services;

/// <summary>
/// Updates an installed copy of the desktop app by downloading the release's Inno Setup package and
/// handing over to it.
/// <para>
/// There is no in-place file replacement here, and deliberately so: the app is running from the
/// directory that has to be overwritten, and the setup package already knows how to do that, how to
/// keep the Start-menu entries, and how to add the WebView2 runtime. Re-running it with
/// <c>/SILENT</c> is a supported upgrade path — the install is per-user, so no elevation is involved
/// either.
/// </para>
/// <para>
/// The one thing the setup package needed for this is the <c>/UPDATED=1</c> switch: a silent install
/// skips the "launch the app" step, so without it the app would download an update, close, and never
/// come back. See <c>installer/setup.iss</c>.
/// </para>
/// </summary>
public sealed class WindowsUpdateInstaller : IUpdateInstaller
{
    /// <summary>
    /// <c>/SILENT</c> shows only a progress window — not <c>/VERYSILENT</c>, because a self-update
    /// that gives no sign of running looks like a crash. <c>/NORESTARTAPPLICATIONS</c> leaves
    /// restarting the app to the <c>/UPDATED=1</c> entry, so it cannot be started twice.
    /// </summary>
    private const string InstallerArguments =
        "/SILENT /NOCANCEL /NORESTART /NORESTARTAPPLICATIONS /UPDATED=1";

    /// <summary>Big enough that the progress callback is not the bottleneck on a fast connection.</summary>
    private const int DownloadBufferSize = 128 * 1024;

    /// <summary>
    /// Long: this is an ~80 MB self-contained package, possibly over a corporate link. The user is
    /// watching a progress bar and can cancel.
    /// </summary>
    private static readonly TimeSpan DownloadTimeout = TimeSpan.FromMinutes(30);

    /// <summary>
    /// A fresh, unpredictable directory per download. The old fixed name could be pre-planted by
    /// another process of the same user — a junction there would have redirected the recursive
    /// clear and the installer write wherever it pointed. A name nobody can guess, created new
    /// and refused if it somehow already exists, leaves nothing to plant.
    /// </summary>
    private static string NewDownloadDirectory() =>
        Path.Combine(Path.GetTempPath(), $"AlyCE-LogAnalyzer-update-{Guid.NewGuid():N}");

    private const string DownloadDirectoryPrefix = "AlyCE-LogAnalyzer-update-";

    public WindowsUpdateInstaller()
    {
        // Evaluated once, at startup: the answer cannot change while the app runs, and the UI asks
        // for it on every render of the update dialog.
        UnavailableReason = InstallLocation.IsSetupInstall(AppContext.BaseDirectory)
            ? null
            : "This copy was not installed by the AlyCE Log Analyzer setup — it is a portable or " +
              "development build. Installing over it would leave this copy behind, still on the old " +
              "version, so download the new one from GitHub instead.";
    }

    public bool CanInstall => UnavailableReason is null;

    public string? UnavailableReason { get; }

    public async Task InstallAsync(UpdateInfo update, IProgress<UpdateDownloadProgress>? progress,
                                   CancellationToken cancellationToken = default,
                                   bool allowUnpinnedRepository = false)
    {
        if (!CanInstall) throw new InvalidOperationException(UnavailableReason);

        // Anti-downgrade rechecked here, not only in the checker: this is the step that runs
        // code, so it must not trust that every caller compared versions first.
        if (!ReleaseVersion.TryParse(AppVersion.Display, out var current) || !update.Version.IsNewerThan(current))
            throw new InvalidOperationException(
                $"Release {update.TagName} is not newer than the running version {AppVersion.Display}, " +
                "so it will not be installed.");

        // Pinned install source: hash and URL come from the same GitHub answer, so a custom
        // (or imported) repository must not silently become the code that runs.
        if (!allowUnpinnedRepository &&
            !(UpdateDownload.IsPinnedRepository(update.Repository) && UpdateDownload.IsFromPinnedRepository(update.InstallerUrl)))
            throw new InvalidOperationException(
                $"Release {update.TagName} comes from {update.Repository}, not from " +
                $"{UpdateOptions.DefaultRepository}, so it will not be installed without explicit confirmation.");

        if (!update.HasInstaller)
            throw new InvalidOperationException(
                $"Release {update.TagName} has no installer attached, so it cannot be installed automatically.");

        // The URL came from a JSON document off the network. It decides what gets executed in a
        // moment, so it is checked rather than trusted.
        if (!UpdateDownload.IsTrustedUrl(update.InstallerUrl))
            throw new InvalidOperationException(
                $"The installer for {update.TagName} is not hosted on GitHub ({update.InstallerUrl}); " +
                "it will not be downloaded.");

        // Refused before anything is downloaded: an installer that cannot be checked is not run.
        if (!UpdateDownload.IsValidSha256(update.InstallerSha256))
            throw new InvalidOperationException(
                $"Release {update.TagName} publishes no SHA256 for its installer, so it cannot be verified " +
                "and will not be downloaded. Download it from GitHub instead.");

        var file = await DownloadAsync(update, progress, cancellationToken).ConfigureAwait(false);

        // Held open until the installer has started. The hash is taken from this same handle, and other
        // processes can read the file but not write to or delete it meanwhile, so nothing can swap it in
        // between the check and the launch.
        await using var verified = await OpenVerifiedAsync(file, update.InstallerSha256!, cancellationToken)
            .ConfigureAwait(false);

        await StartAsync(file, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<string> DownloadAsync(UpdateInfo update,
                                                    IProgress<UpdateDownloadProgress>? progress,
                                                    CancellationToken cancellationToken)
    {
        var directory = NewDownloadDirectory();
        if (Directory.Exists(directory) || File.Exists(directory))
            throw new InvalidOperationException(
                "The update download directory already exists, so the download was refused.");
        Directory.CreateDirectory(directory);
        TryClearOldDownloads(directory);

        var file = Path.Combine(directory, UpdateDownload.SafeFileName(update.InstallerName));

        using var http = new HttpClient { Timeout = DownloadTimeout };
        using var response = await http
            .GetAsync(update.InstallerUrl, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);

        response.EnsureSuccessStatusCode();

        // HttpClient follows redirects by itself, so the URL checked above is only the first hop. The
        // address the bytes really come from must be GitHub too; checked before any of them are read.
        if (!UpdateDownload.IsTrustedUrl(response.RequestMessage?.RequestUri?.ToString()))
            throw new InvalidOperationException(
                $"The download for {update.TagName} was redirected away from GitHub, so it will not be run.");

        // Content-Length is normally present; fall back to the size the API reported so the progress
        // bar still has a total.
        var total = response.Content.Headers.ContentLength ?? update.InstallerSize;

        try
        {
            await using var source = await response.Content
                .ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            await using var destination = new FileStream(file, FileMode.CreateNew, FileAccess.Write,
                                                         FileShare.None, DownloadBufferSize, useAsync: true);

            var buffer = new byte[DownloadBufferSize];
            long received = 0;
            int read;

            // The declared size was only ever a progress-bar total; it is also the ceiling now
            // (with headroom, and an absolute bound), so an oversized answer is refused while it
            // downloads instead of after it has filled the disk. The partial file is deleted by
            // the catch below, like any failed download.
            var cap = UpdateDownload.DownloadCapBytes(update.InstallerSize);

            progress?.Report(new UpdateDownloadProgress(0, total));

            while ((read = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
            {
                received += read;
                if (received > cap)
                    throw new InvalidDataException(
                        $"The installer download for {update.TagName} passed " +
                        $"{cap / (1024 * 1024)} MB, more than the release declares, so it was " +
                        "stopped and deleted rather than run.");
                await destination.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                progress?.Report(new UpdateDownloadProgress(received, total));
            }
        }
        catch
        {
            // A half-written installer must not be left where the next attempt might run it.
            TryDelete(file);
            throw;
        }

        return file;
    }

    /// <summary>
    /// Checks the download against the SHA256 published with the release. Returns the file open for
    /// reading with <see cref="FileShare.Read"/> only, so other processes cannot write to it or delete it
    /// while the caller holds the stream. A mismatch deletes the file and throws, so it is never run.
    /// </summary>
    private static async Task<FileStream> OpenVerifiedAsync(string file, string expected, CancellationToken cancellationToken)
    {
        var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read,
                                    DownloadBufferSize, useAsync: true);
        string actual;
        try
        {
            var hash = await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false);
            actual = Convert.ToHexString(hash);
        }
        catch
        {
            await stream.DisposeAsync().ConfigureAwait(false);
            throw;
        }

        if (string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase)) return stream;

        await stream.DisposeAsync().ConfigureAwait(false);
        TryDelete(file);

        throw new InvalidDataException(
            "The downloaded installer does not match the SHA256 published with the release, so it " +
            $"has been deleted rather than run.{Environment.NewLine}" +
            $"Expected {expected}{Environment.NewLine}Received {actual}");
    }

    /// <summary>
    /// How long to give the installer to fail before assuming it is running. Long enough to catch an
    /// immediate refusal — blocked by policy, or a corrupt download — and short enough not to look
    /// like a hang. A user still deciding at a SmartScreen prompt keeps the process alive, so this
    /// does not wait for them.
    /// </summary>
    private static readonly TimeSpan FailFastWindow = TimeSpan.FromSeconds(3);

    /// <summary>
    /// Starts the installer and closes the app, because the installer has to replace this
    /// executable. Setup restarts the new build afterwards, via <c>/UPDATED=1</c>.
    /// </summary>
    private static async Task StartAsync(string file, CancellationToken cancellationToken)
    {
        using var setup = Process.Start(new ProcessStartInfo(file)
        {
            Arguments = InstallerArguments,
            // Required for a .exe to be launched by the shell; also what surfaces a SmartScreen
            // prompt to the user rather than failing silently.
            UseShellExecute = true,
        }) ?? throw new InvalidOperationException($"The installer at {file} could not be started.");

        // Quitting the app is not undoable, so give an installer that refuses to run a moment to say
        // so — otherwise the app would simply vanish and come back still on the old version, with
        // nothing on screen to explain why.
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(FailFastWindow);

        try
        {
            await setup.WaitForExitAsync(timeout.Token).ConfigureAwait(false);

            // It exited already, so it never got as far as installing anything.
            throw new InvalidOperationException(
                $"The installer exited immediately with code {setup.ExitCode} without installing the update.");
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // Still running after the window elapsed, which is the normal case.
        }

        // Quit rather than Environment.Exit so MAUI shuts the window and the WebView down cleanly.
        // Setup also closes applications still holding files in the install directory, so a slow
        // exit delays the update rather than breaking it.
        MainThread.BeginInvokeOnMainThread(() => Application.Current?.Quit());
    }

    /// <summary>
    /// Removes download directories from earlier attempts, a day old or more, so the per-download
    /// names do not accumulate installers in the temp folder. Best effort and conservative: only
    /// this app's own prefixed names, never a reparse point (a junction planted under a guessed
    /// name must not turn the cleanup into a delete somewhere else), and anything locked or
    /// unreadable is simply left for the next attempt.
    /// </summary>
    private static void TryClearOldDownloads(string current)
    {
        try
        {
            foreach (var directory in Directory.EnumerateDirectories(
                         Path.GetTempPath(), DownloadDirectoryPrefix + "*"))
            {
                try
                {
                    if (string.Equals(directory, current, StringComparison.OrdinalIgnoreCase)) continue;
                    var info = new DirectoryInfo(directory);
                    if ((info.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                    if (info.LastWriteTimeUtc > DateTime.UtcNow.AddDays(-1)) continue;
                    Directory.Delete(directory, recursive: true);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Still locked by a running setup, or not ours to delete; left alone.
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The temp folder could not even be listed; the download itself is unaffected.
        }
    }

    private static void TryDelete(string file)
    {
        try
        {
            if (File.Exists(file)) File.Delete(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Nothing useful to do — the caller is already reporting a failure.
        }
    }
}
