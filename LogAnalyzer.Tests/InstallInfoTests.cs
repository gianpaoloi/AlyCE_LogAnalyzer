using LogAnalyzer.Services;
using Xunit;

namespace LogAnalyzer.Tests;

public class InstallInfoTests
{
    [Theory]
    // Setup records the channel (winget manifest passes /WINGET=1, in-app update preserves it);
    // a pre-marker install has none and says so instead of guessing.
    [InlineData(HostKind.WindowsDesktop, "windows", @"C:\Users\x\AppData\Local\TeamSystem\AlyCE Log Analyzer", true, false,
        "Windows installer (channel unknown)")]
    [InlineData(HostKind.WindowsDesktop, "windows", @"D:\Tools\AlyCE", false, false,
        "Windows portable (ZIP)")]
    [InlineData(HostKind.Web, "linux", "/home/x/alyce", false, true, "Linux web archive")]
    [InlineData(HostKind.Web, "macos", "/Users/x/alyce", false, true, "macOS web archive")]
    [InlineData(HostKind.Web, "linux", "/srv/alyce", false, false, "Web host (self-hosted folder)")]
    [InlineData(HostKind.Web, "windows", @"C:\alyce", false, false, "Windows web host (self-hosted folder)")]
    [InlineData(HostKind.Web, "linux", "/home/x/repo/LogAnalyzer/bin/Release/net10.0", false, false,
        "Development build")]
    [InlineData(HostKind.WindowsDesktop, "windows", @"C:\repo\LogAnalyzer.Maui\bin\Debug\net10.0-windows", false, false,
        "Development build")]
    public void Mode_names_only_what_can_be_told_apart(
        HostKind host, string platform, string baseDirectory, bool setup, bool launcher, string expected) =>
        Assert.Equal(expected, InstallInfo.DetectMode(host, platform, baseDirectory, setup, launcher));

    [Theory]
    [InlineData(10, 0, 19045, "Windows 10 (10.0.19045)")]
    [InlineData(10, 0, 26100, "Windows 11 (10.0.26100)")]
    public void Windows_is_named_by_build(int major, int minor, int build, string expected) =>
        Assert.Equal(expected, InstallInfo.DescribeOs(
            "windows", "Microsoft Windows 10.0", new Version(major, minor, build), null));

    [Fact]
    public void Linux_uses_the_distribution_name_when_readable()
    {
        Assert.Equal(
            "Ubuntu 24.04.1 LTS (Linux 6.8.0)",
            InstallInfo.DescribeOs("linux", "Linux 6.8.0", new Version(6, 8, 0), "Ubuntu 24.04.1 LTS"));
        Assert.Equal(
            "Linux 6.8.0",
            InstallInfo.DescribeOs("linux", "Linux 6.8.0", new Version(6, 8, 0), null));
    }

    [Theory]
    [InlineData(23, 6, "macOS 14.6 (Darwin 23.6.0)")]
    [InlineData(24, 1, "macOS 15.1 (Darwin 24.1.0)")]
    public void MacOs_is_named_from_the_darwin_version(int major, int minor, string expected) =>
        Assert.Equal(expected, InstallInfo.DescribeOs(
            "macos", $"Darwin {major}.{minor}.0", new Version(major, minor, 0), null));

    [Theory]
    [InlineData("winget", "Windows (winget)")]
    [InlineData("installer", "Windows installer")]
    [InlineData(null, "Windows installer (channel unknown)")]
    public void Channel_marker_distinguishes_winget_from_manual_installer(string? channel, string expected) =>
        Assert.Equal(expected, InstallInfo.DetectMode(
            HostKind.WindowsDesktop, "windows", @"C:\Apps\AlyCE", true, false, channel));

    [Theory]
    [InlineData("winget\r\n", "winget")]
    [InlineData(" Installer ", "installer")]
    [InlineData("something-else", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void Only_known_channels_are_recognised(string? content, string? expected) =>
        Assert.Equal(expected, InstallInfo.ParseChannelMarker(content));

    [Fact]
    public void Environment_block_carries_os_and_installation_mode()
    {
        var text = MachineInfo.Describe("1.2.3", includeMachine: true, install: new InstallInfo(HostKind.Web));

        Assert.Contains("- OS: ", text);
        Assert.Contains("- Installation: ", text);
        // No path of the running copy leaks into the report through the mode.
        Assert.DoesNotContain(AppContext.BaseDirectory, text);
    }
}
