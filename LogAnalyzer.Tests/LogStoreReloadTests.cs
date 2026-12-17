using System.Text;
using LogAnalyzer.Services;
using Xunit;

namespace LogAnalyzer.Tests;

public class LogStoreReloadTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"alyce-reload-{Guid.NewGuid():N}");

    public LogStoreReloadTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { /* best effort */ }
    }

    private static string Line(string message) =>
        $$"""{ "time": "2026-07-08 10:00:00.0000", "level": "INFO", "message": "{{message}}", "logger": "A.B" }""";

    private string WriteLog(string name, params string[] lines)
    {
        var path = Path.Combine(_dir, name);
        File.WriteAllLines(path, lines, new UTF8Encoding(false));
        return path;
    }

    [Fact]
    public async Task Reload_rereads_a_file_that_changed_on_disk()
    {
        var path = WriteLog("a.log", Line("first"));
        var store = new LogStore();
        await store.LoadFromPathsAsync(new[] { path }, includeDebug: false, CancellationToken.None);
        Assert.True(store.CanReload);

        File.WriteAllLines(path, new[] { Line("first"), Line("second") }, new UTF8Encoding(false));
        await store.ReloadAsync(CancellationToken.None);

        Assert.Equal(2, store.Stats!.TotalEntries);
        Assert.True(store.CanReload);
    }

    [Fact]
    public async Task Reload_of_a_folder_picks_up_new_files()
    {
        WriteLog("a.log", Line("one"));
        var store = new LogStore();
        await store.LoadAsync(_dir, includeDebug: false, CancellationToken.None);

        WriteLog("b.log", Line("two"));
        await store.ReloadAsync(CancellationToken.None);

        Assert.Equal(2, store.Stats!.TotalEntries);
    }

    [Fact]
    public async Task Data_that_did_not_come_from_disk_cannot_be_reloaded()
    {
        var store = new LogStore();
        await store.LoadFromTextAsync(Line("pasted"), "clipboard-120000", includeDebug: false, CancellationToken.None);

        Assert.True(store.IsLoaded);
        Assert.False(store.CanReload);
    }

    [Fact]
    public async Task Clear_forgets_the_disk_source()
    {
        var path = WriteLog("a.log", Line("one"));
        var store = new LogStore();
        await store.LoadFromPathsAsync(new[] { path }, includeDebug: false, CancellationToken.None);

        store.Clear();

        Assert.False(store.IsLoaded);
        Assert.False(store.CanReload);
    }
}
