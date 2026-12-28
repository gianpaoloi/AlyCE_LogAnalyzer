using LogAnalyzer.Services;
using Xunit;

namespace LogAnalyzer.Tests;

public class PreferencesTests
{
    [Fact]
    public void SaveBringsValuesIntoRange()
    {
        var prefs = new PreferencesSettings();

        var saved = prefs.Save(new Preferences
        {
            ExplorerPageSize = 77,
            LiveBufferSize = 5,
            NetworkPort = 70000,
            DefaultColumns = ["Logger", "Nope", "Logger"],
        });

        Assert.Equal(50, saved.ExplorerPageSize);
        Assert.Equal(LiveEntryBuffer.MinKeptLimit, saved.LiveBufferSize);
        Assert.Equal(65535, saved.NetworkPort);
        Assert.Equal(["Logger"], saved.DefaultColumns);
    }

    [Fact]
    public void NewSessionStartsFromThePreferences()
    {
        var prefs = new PreferencesSettings();
        prefs.Save(new Preferences { ExplorerPageSize = 100, NetworkPort = 1234, DefaultColumns = ["Cid"] });

        var state = new SessionState(prefs);

        Assert.Equal(100, state.ExplorerPageSize);
        Assert.Equal(1234, state.NetworkPort);
        Assert.Equal(["Cid"], state.ExplorerColumns);
    }

    [Fact]
    public void BufferKeepsOnlyTheConfiguredNumberOfEntries()
    {
        var buffer = new LiveEntryBuffer(200);
        var entries = Enumerable.Range(1, 500).Select(i => new LogAnalyzer.Models.LogEntry { Message = $"m{i}" }).ToArray();

        buffer.Ingest(entries);

        Assert.Equal(200, buffer.BufferedCount);
    }
}
