namespace LogAnalyzer.Services;

/// <summary>
/// Asks the user to choose a log file in the operating system's own Open dialog, so the dialog can start in a given
/// folder. A browser's file picker cannot be told where to start, which is why only the desktop app implements this.
/// </summary>
public interface ILogFileDialog
{
    /// <summary>True when <see cref="PickAsync"/> shows a real dialog. False means the page uses the browser's picker.</summary>
    bool CanOpen { get; }

    /// <summary>
    /// Shows the dialog starting in <paramref name="initialFolder"/> (when it exists) and returns the chosen path, or
    /// <c>null</c> when the user cancels.
    /// </summary>
    Task<string?> PickAsync(string? initialFolder);
}

/// <summary>Used by hosts that have no native dialog, such as the browser-hosted build. The page then uses the browser's picker.</summary>
public sealed class UnsupportedLogFileDialog : ILogFileDialog
{
    public bool CanOpen => false;

    public Task<string?> PickAsync(string? initialFolder) => Task.FromResult<string?>(null);
}
