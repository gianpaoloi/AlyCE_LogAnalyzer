using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace LogAnalyzer.Services;

/// <summary>
/// The OS keyring behind <see cref="KeyringSecretProtector"/>: macOS Keychain or the Linux Secret
/// Service (libsecret). Implementations store the secret itself in the user's keyring, under an
/// opaque id, and never put it in a command line or a log.
/// </summary>
public interface IKeyringBackend
{
    /// <summary>Human name for logs and documentation, e.g. "macOS Keychain".</summary>
    string Name { get; }

    /// <summary>Stores (or replaces) the secret under <paramref name="id"/>. False when no keyring is reachable.</summary>
    bool TryStore(string id, string secret);

    /// <summary>The secret stored under <paramref name="id"/>, or null when absent or unreachable.</summary>
    string? TryLookup(string id);

    /// <summary>
    /// Removes the secret stored under <paramref name="id"/>. True when it is gone afterwards
    /// (including "was not there"); false when the keyring cannot be reached.
    /// </summary>
    bool TryDelete(string id) => false;
}

/// <summary>
/// Keeps secrets in the OS keyring instead of encrypting them with a key that sits on disk next to
/// them (ASP.NET Core Data Protection leaves its key ring unencrypted at rest on Linux/macOS).
/// What is stored in the app database / browser is only a reference token, <c>kr1:&lt;id&gt;</c>.
///
/// When the keyring is unavailable (headless Linux, no D-Bus session, locked keyring, missing
/// libsecret) it falls back to the host's previous protector and marks the value <c>dp1:</c>, logging
/// a warning once — degraded, never silently claimed as keyring-protected, never a crash. Values
/// written before this protector existed have no prefix; they still open through the fallback and
/// are re-sealed into the keyring on first read (see <see cref="ISecretProtector.TryReseal"/>).
/// </summary>
public sealed class KeyringSecretProtector : ISecretProtector
{
    /// <summary>Prefix of a stored reference to a secret held in the OS keyring.</summary>
    public const string KeyringPrefix = "kr1:";

    /// <summary>Prefix of a value sealed with the fallback protector because the keyring was unavailable.</summary>
    public const string FallbackPrefix = "dp1:";

    private readonly IKeyringBackend _backend;
    private readonly ISecretProtector _fallback;
    private readonly ILogger _log;
    private int _warnedUnavailable;
    private int _fallbackInUse;

    /// <summary>
    /// True once a secret had to be saved through the fallback — including a re-seal attempt
    /// that found the keyring still unavailable, which is how an existing fallback-held secret
    /// is noticed on read. A successful re-seal into the keyring does not set it. It stays true
    /// for the session, because other saved secrets may still be fallback-held.
    /// </summary>
    public bool UsesFallbackProtection => Volatile.Read(ref _fallbackInUse) == 1;

    public KeyringSecretProtector(IKeyringBackend backend, ISecretProtector fallback, ILogger? logger = null)
    {
        _backend = backend;
        _fallback = fallback;
        _log = logger ?? NullLogger.Instance;
    }

    public string Protect(string plainText)
    {
        var id = Guid.NewGuid().ToString("N");
        if (_backend.TryStore(id, plainText))
            return KeyringPrefix + id;

        Interlocked.Exchange(ref _fallbackInUse, 1);
        WarnUnavailableOnce();
        return FallbackPrefix + _fallback.Protect(plainText);
    }

    public string? Unprotect(string protectedText)
    {
        if (protectedText.StartsWith(KeyringPrefix, StringComparison.Ordinal))
        {
            var secret = _backend.TryLookup(protectedText[KeyringPrefix.Length..]);
            if (secret is null)
                _log.LogWarning("A saved secret could not be read from the {Keyring} (removed, locked, or another account); it will be asked for again.", _backend.Name);
            return secret;
        }

        // dp1: values and pre-keyring values (no prefix) were sealed by the fallback protector.
        var sealedText = protectedText.StartsWith(FallbackPrefix, StringComparison.Ordinal)
            ? protectedText[FallbackPrefix.Length..]
            : protectedText;
        return _fallback.Unprotect(sealedText);
    }

    /// <summary>
    /// Removes the keyring entry behind a <c>kr1:</c> token that is no longer referenced, so a
    /// rotated or removed secret does not stay in the keyring. Fallback/legacy values have no
    /// separate entry: deleting their stored text is the whole removal, reported as done.
    /// </summary>
    public bool Delete(string? protectedText)
    {
        if (string.IsNullOrEmpty(protectedText)) return false;
        if (!protectedText.StartsWith(KeyringPrefix, StringComparison.Ordinal)) return true;
        var id = protectedText[KeyringPrefix.Length..];
        if (id.Length == 0) return false;
        var deleted = _backend.TryDelete(id);
        if (!deleted)
            _log.LogWarning("A saved secret that is no longer used could not be removed from the {Keyring}; it may still be stored there.", _backend.Name);
        return deleted;
    }

    /// <summary>
    /// Re-seals a fallback/legacy value into the keyring. Returns the new <c>kr1:</c> token, or null
    /// when the value is already keyring-backed, cannot be opened, or the keyring is unavailable
    /// (the old value then stays as it is and migration retries on a later read).
    /// </summary>
    public string? TryReseal(string protectedText)
    {
        if (protectedText.StartsWith(KeyringPrefix, StringComparison.Ordinal)) return null;
        var plain = Unprotect(protectedText);
        if (plain is null) return null;
        var resealed = Protect(plain);
        return resealed.StartsWith(KeyringPrefix, StringComparison.Ordinal) ? resealed : null;
    }

    private void WarnUnavailableOnce()
    {
        if (Interlocked.Exchange(ref _warnedUnavailable, 1) == 0)
            // Error, not Warning: the default log level would otherwise swallow the one record
            // that a saved secret is not keyring-protected. The pages warn too (UsesFallbackProtection).
            _log.LogError(
                "The {Keyring} is unavailable (no desktop keyring/session?), so saved secrets fall back to " +
                "Data Protection, whose keys are not encrypted at rest on this OS. Start a desktop session " +
                "with a keyring (GNOME Keyring/KWallet on Linux) and re-save the secret to protect it.",
                _backend.Name);
    }
}

/// <summary>Picks the secret protector for the web host by operating system.</summary>
public static class SecretProtectorFactory
{
    /// <summary>
    /// macOS → Keychain, Linux → libsecret/Secret Service, anything else (Windows web host, where
    /// Data Protection keys are DPAPI-protected) → the fallback as before. The OS checks are
    /// parameters so tests can cover the selection without the host OS.
    /// </summary>
    public static ISecretProtector Create(ISecretProtector fallback, ILogger? logger = null) =>
        Create(fallback, OperatingSystem.IsMacOS(), OperatingSystem.IsLinux(), logger);

    internal static ISecretProtector Create(ISecretProtector fallback, bool isMacOS, bool isLinux, ILogger? logger = null)
    {
        if (isMacOS) return new KeyringSecretProtector(new KeychainKeyringBackend(), fallback, logger);
        if (isLinux) return new KeyringSecretProtector(new LibSecretKeyringBackend(), fallback, logger);
        return fallback;
    }
}
