using System.Runtime.InteropServices;
using LogAnalyzer.Services.Updates;

namespace LogAnalyzer.Services;

/// <summary>Which host is running the shared UI, as declared by that host at startup.</summary>
public enum HostKind
{
    /// <summary>The Windows desktop app (MAUI / Blazor Hybrid).</summary>
    WindowsDesktop,

    /// <summary>The self-hosted web host, on any OS.</summary>
    Web,
}

/// <summary>
/// How this copy of the app got onto the machine, and on which OS — the two facts that decide
/// whether a report can be reproduced at all now that the app ships as a Windows installer, a
/// portable ZIP and Linux/macOS web archives.
/// <para>
/// Only what can be told apart honestly is claimed. A winget install runs the very same Inno
/// Setup package, into the same folder, with the same Apps &amp; Features entry as a manual
/// installer run, so Setup records the channel in <c>install-channel.txt</c> (the winget manifest
/// passes <c>/WINGET=1</c>; the in-app update preserves the marker). Installs made before the
/// marker existed report the channel as unknown rather than guessing. No user name, machine
/// name or path is ever included.
/// </para>
/// </summary>
public sealed class InstallInfo(HostKind host)
{
    /// <summary>The host this instance was registered by.</summary>
    public HostKind Host { get; } = host;

    /// <summary>Installation mode of the running copy, e.g. "Windows (winget)", "Linux web archive".</summary>
    public string Mode => DetectMode(
        Host,
        CurrentPlatform(),
        AppContext.BaseDirectory,
        InstallLocation.IsSetupInstall(AppContext.BaseDirectory),
        File.Exists(Path.Combine(AppContext.BaseDirectory, "AlyCE-LogAnalyzer.sh")),
        ReadChannelMarker(AppContext.BaseDirectory));

    /// <summary>The channel Setup recorded beside the executable, or null for a pre-marker install.</summary>
    public static string? ReadChannelMarker(string? baseDirectory)
    {
        if (string.IsNullOrWhiteSpace(baseDirectory)) return null;
        try
        {
            var path = Path.Combine(baseDirectory, "install-channel.txt");
            return File.Exists(path) ? ParseChannelMarker(File.ReadAllText(path)) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Only the two channels Setup writes are recognised; anything else is unknown.</summary>
    public static string? ParseChannelMarker(string? content) =>
        content?.Trim().ToLowerInvariant() switch
        {
            "winget" => "winget",
            "installer" => "installer",
            _ => null,
        };

    /// <summary>Operating system name and version, e.g. "Windows 11 (10.0.26100)", "Ubuntu 24.04 LTS (Linux 6.8.0)".</summary>
    public string Os => DescribeOs(
        CurrentPlatform(),
        RuntimeInformation.OSDescription,
        Environment.OSVersion.Version,
        ReadOsReleasePrettyName());

    private static string CurrentPlatform() =>
        OperatingSystem.IsWindows() ? "windows"
        : OperatingSystem.IsMacOS() ? "macos"
        : OperatingSystem.IsLinux() ? "linux"
        : "other";

    /// <summary>
    /// The mode from facts a caller can inject, so every category is testable on any OS.
    /// <paramref name="hasWebLauncher"/> is the archive marker: the Linux/macOS archives ship
    /// <c>AlyCE-LogAnalyzer.sh</c> beside the binary, a development build or a hand-copied
    /// publish folder does not.
    /// </summary>
    public static string DetectMode(
        HostKind host, string platform, string? baseDirectory, bool isSetupInstall, bool hasWebLauncher,
        string? channel = null)
    {
        if (IsDevelopmentBuild(baseDirectory)) return "Development build";

        return host switch
        {
            // The channel Setup recorded: winget passes /WINGET=1, a plain run records
            // "installer", the in-app update preserves the marker. No marker = installed
            // before it existed, and the channel is honestly unknown.
            HostKind.WindowsDesktop when isSetupInstall && channel == "winget" => "Windows (winget)",
            HostKind.WindowsDesktop when isSetupInstall && channel == "installer" => "Windows installer",
            HostKind.WindowsDesktop when isSetupInstall => "Windows installer (channel unknown)",
            HostKind.WindowsDesktop => "Windows portable (ZIP)",
            HostKind.Web when platform == "linux" && hasWebLauncher => "Linux web archive",
            HostKind.Web when platform == "macos" && hasWebLauncher => "macOS web archive",
            HostKind.Web when platform == "windows" => "Windows web host (self-hosted folder)",
            _ => "Web host (self-hosted folder)",
        };
    }

    /// <summary>A build-output folder (<c>bin/Debug</c>, <c>bin/Release</c>) is a developer run, not an install.</summary>
    public static bool IsDevelopmentBuild(string? baseDirectory)
    {
        if (string.IsNullOrWhiteSpace(baseDirectory)) return false;
        var parts = baseDirectory.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i + 1 < parts.Length; i++)
            if (parts[i].Equals("bin", StringComparison.OrdinalIgnoreCase)
                && (parts[i + 1].Equals("Debug", StringComparison.OrdinalIgnoreCase)
                    || parts[i + 1].Equals("Release", StringComparison.OrdinalIgnoreCase)))
                return true;
        return false;
    }

    /// <summary>
    /// A readable OS name from injected facts. <paramref name="osReleasePrettyName"/> is Linux's
    /// <c>PRETTY_NAME</c> from <c>/etc/os-release</c> when readable.
    /// </summary>
    public static string DescribeOs(
        string platform, string osDescription, Version osVersion, string? osReleasePrettyName)
    {
        switch (platform)
        {
            case "windows":
                // Windows 11 is still 10.0.x; the build number is what tells it from Windows 10.
                var name = osVersion.Build >= 22000 ? "Windows 11" : "Windows 10";
                return $"{name} ({osVersion})";
            case "macos":
                var mac = MacOsVersion(osVersion);
                return mac is null ? osDescription : $"macOS {mac} ({osDescription})";
            case "linux":
                return string.IsNullOrWhiteSpace(osReleasePrettyName)
                    ? osDescription
                    : $"{osReleasePrettyName.Trim()} ({osDescription})";
            default:
                return osDescription;
        }
    }

    /// <summary>Darwin major → macOS release: Darwin 20 is macOS 11, and each year adds one to both.</summary>
    public static string? MacOsVersion(Version darwin) =>
        darwin.Major >= 20 ? $"{darwin.Major - 9}.{darwin.Minor}" : null;

    private static string? ReadOsReleasePrettyName()
    {
        if (!OperatingSystem.IsLinux()) return null;
        try
        {
            foreach (var line in File.ReadLines("/etc/os-release"))
                if (line.StartsWith("PRETTY_NAME=", StringComparison.Ordinal))
                    return line["PRETTY_NAME=".Length..].Trim().Trim('"');
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // No readable os-release: the kernel description alone still identifies the OS family.
        }
        return null;
    }
}
