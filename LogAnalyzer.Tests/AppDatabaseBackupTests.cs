using LogAnalyzer.Services.Storage;
using Xunit;

namespace LogAnalyzer.Tests;

public class AppDatabaseBackupTests
{
    [Fact]
    public void ExportThenImportRestoresTheValues()
    {
        var dir = Path.Combine(Path.GetTempPath(), "alyce-backup-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var source = new AppDatabase(Path.Combine(dir, "a.db"));
            source.SetMeta("k", "from-source");
            var exported = Path.Combine(dir, "export.db");
            source.ExportTo(exported);

            var target = new AppDatabase(Path.Combine(dir, "b.db"));
            target.SetMeta("k", "old");
            target.SetMeta("only-target", "x");
            var replaced = 0;
            target.Replaced += () => replaced++;

            target.ImportFrom(exported);

            Assert.Equal("from-source", target.GetMeta("k"));
            Assert.Null(target.GetMeta("only-target"));
            Assert.Equal(1, replaced);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void ImportRejectsAFileThatIsNotADatabaseAndKeepsTheContent()
    {
        var dir = Path.Combine(Path.GetTempPath(), "alyce-backup-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var target = new AppDatabase(Path.Combine(dir, "b.db"));
            target.SetMeta("k", "keep");
            var bogus = Path.Combine(dir, "bogus.db");
            File.WriteAllText(bogus, "this is not sqlite, just some text that is long enough to be read as a header");

            Assert.Throws<InvalidDataException>(() => target.ImportFrom(bogus));
            Assert.Equal("keep", target.GetMeta("k"));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }
}
