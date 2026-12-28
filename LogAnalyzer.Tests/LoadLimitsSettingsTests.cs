using LogAnalyzer.Services;
using Xunit;

namespace LogAnalyzer.Tests;

public class LoadLimitsSettingsTests
{
    [Fact]
    public void SaveKeepsThresholdsOrderedAndResetReturnsDefaults()
    {
        var settings = new LoadLimitsSettings();

        var saved = settings.Save(new LoadGuardrailOptions { WarnFraction = 0.7, ConfirmFraction = 0.2, BlockFraction = 0.1, WarnEntries = -5 });

        Assert.Equal(0.7, saved.WarnFraction);
        Assert.Equal(0.7, saved.ConfirmFraction);
        Assert.Equal(0.7, saved.BlockFraction);
        Assert.Equal(0, saved.WarnEntries);
        Assert.Same(saved, settings.Current);

        Assert.Equal(settings.Defaults, settings.Reset());
    }
}
