namespace LogAnalyzer.Services.Updates;

/// <summary>
/// Checks applied to a download before the app runs it.
/// <para>
/// This is the one place in the app where a file arrives from the internet and is then *executed*,
/// so the URL and the file name are both treated as untrusted input even though they came from the
/// GitHub API over TLS. Pure functions, in Core, so the rules are covered by tests rather than only
/// exercised by an actual update.
/// </para>
/// </summary>
public static class UpdateDownload
{
    /// <summary>Where GitHub serves releases and their assets from.</summary>
    private static readonly string[] AllowedHostSuffixes =
    {
        "github.com",
        "githubusercontent.com",
    };

    /// <summary>
    /// True for an <c>https</c> URL on a GitHub host. Anything else is refused: a compromised or
    /// spoofed API response could otherwise point the installer step at an arbitrary executable.
    /// </summary>
    public static bool IsTrustedUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return false;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return false;
        if (uri.Scheme != Uri.UriSchemeHttps) return false;

        var host = uri.Host;

        return AllowedHostSuffixes.Any(suffix =>
            // The suffix must be a whole label, so "evil-github.com" does not pass as "github.com".
            host.Equals(suffix, StringComparison.OrdinalIgnoreCase) ||
            host.EndsWith("." + suffix, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Absolute ceiling on an installer download. The package is about 80 MB; this is several
    /// times that, and exists so a compromised release cannot fill the disk before the hash
    /// check ever runs.
    /// </summary>
    public const long MaxInstallerBytes = 512L * 1024 * 1024;

    /// <summary>
    /// The byte ceiling for one installer download: the size the API declared, with headroom for
    /// a stale or rounded figure, but never past <see cref="MaxInstallerBytes"/>. An undeclared
    /// size gets the absolute ceiling. Pure, so the rule is testable without a download.
    /// </summary>
    public static long DownloadCapBytes(long? declaredSize)
    {
        if (declaredSize is not > 0 || declaredSize.Value >= MaxInstallerBytes) return MaxInstallerBytes;
        var withHeadroom = declaredSize.Value + Math.Max(declaredSize.Value / 4, 16L * 1024 * 1024);
        return Math.Min(withHeadroom, MaxInstallerBytes);
    }

    /// <summary>True when <paramref name="repository"/> is this project's own, the pinned install source.</summary>
    public static bool IsPinnedRepository(string? repository) =>
        string.Equals(repository?.Trim(), UpdateOptions.DefaultRepository, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// True when the installer URL is a release download of the pinned repository. The hash and
    /// the URL arrive from the same GitHub answer, so without pinning whoever controls the
    /// configured repository — or an imported configuration naming one — controls the code the
    /// updater runs. A custom repository may still be *checked*; installing from it needs the
    /// user's explicit confirmation in the dialog.
    /// </summary>
    public static bool IsFromPinnedRepository(string? url)
    {
        if (!IsTrustedUrl(url)) return false;
        var uri = new Uri(url!);
        if (!uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase)) return false;
        return uri.AbsolutePath.StartsWith(
            $"/{UpdateOptions.DefaultRepository}/releases/download/", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// True for a SHA256 written as 64 hexadecimal digits. Anything else cannot be checked a download
    /// against, so the updater refuses to run a release that does not publish one.
    /// </summary>
    public static bool IsValidSha256(string? hash) =>
        hash is { Length: 64 } && hash.All(Uri.IsHexDigit);

    /// <summary>
    /// Reduces an asset name to something safe to write into a temporary directory: no directory
    /// components, no invalid characters, and never empty. An asset name is chosen by whoever
    /// published the release, so it cannot be concatenated into a path as-is.
    /// </summary>
    public static string SafeFileName(string? assetName, string fallback = "AlyCE-LogAnalyzer-Setup.exe")
    {
        // Strip anything that looks like a path, including "..\" traversal. Both separators are
        // honoured on every OS: Path.GetFileName alone would leave backslashes in place on
        // Linux/macOS, where they are ordinary file-name characters — and an asset name is
        // untrusted input regardless of which OS happens to be running.
        var trimmed = assetName?.Trim() ?? "";
        var name = trimmed[(trimmed.LastIndexOfAny(new[] { '/', '\\' }) + 1)..];

        if (name.Length > 0)
        {
            // The Windows-invalid set, applied everywhere for the same reason: a name that is
            // safe on one OS must stay safe if the file is later moved to another.
            var cleaned = new string(name
                .Where(c => c >= ' ' && !"<>:\"/\\|?*".Contains(c))
                .ToArray());

            // "." and ".." survive the filter above but are not file names.
            if (cleaned.Trim('.', ' ').Length > 0) return cleaned;
        }

        return fallback;
    }
}
