namespace LogAnalyzer.Services;

/// <summary>
/// Restrictive permissions for files that hold configuration, credentials (even sealed ones) or log
/// content. On Unix the data directory is <c>0700</c> and files are <c>0600</c>, so other local users
/// cannot read them whatever the umask says. On Windows this is a no-op: the per-user ACLs of
/// <c>%LOCALAPPDATA%</c> and the temp folder already give the same guarantee, and forcing Unix modes
/// there would only break.
/// </summary>
/// <remarks>
/// Best effort by design: a file system that refuses the mode (a network share, an exotic mount)
/// must not stop the app from saving its configuration. The mode is applied at creation time where
/// possible (<see cref="Create"/>), so there is no window in which the file exists world-readable.
/// </remarks>
public static class PrivateFiles
{
    private const UnixFileMode FileMode0600 =
        UnixFileMode.UserRead | UnixFileMode.UserWrite;

    private const UnixFileMode DirectoryMode0700 =
        UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    /// <summary>Creates the directory if needed and restricts it to the current user on Unix.</summary>
    public static void EnsurePrivateDirectory(string path)
    {
        Directory.CreateDirectory(path);
        RestrictDirectory(path);
    }

    /// <summary>Restricts an existing directory to the current user on Unix; no-op on Windows.</summary>
    public static void RestrictDirectory(string path)
    {
        if (OperatingSystem.IsWindows()) return;
        try { File.SetUnixFileMode(path, DirectoryMode0700); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException) { }
    }

    /// <summary>Restricts an existing file to the current user on Unix; no-op on Windows.</summary>
    public static void RestrictFile(string path)
    {
        if (OperatingSystem.IsWindows()) return;
        try { File.SetUnixFileMode(path, FileMode0600); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException) { }
    }

    /// <summary>
    /// Creates a new file that only the current user can read, from the moment it exists.
    /// Throws if the file already exists, like <see cref="FileMode.CreateNew"/>.
    /// </summary>
    public static FileStream Create(string path, int bufferSize = 64 * 1024, bool useAsync = false)
    {
        var options = new FileStreamOptions
        {
            Mode = FileMode.CreateNew,
            Access = FileAccess.Write,
            Share = FileShare.None,
            BufferSize = bufferSize,
            Options = useAsync ? FileOptions.Asynchronous : FileOptions.None,
        };
        if (!OperatingSystem.IsWindows()) options.UnixCreateMode = FileMode0600;
        return new FileStream(path, options);
    }
}
