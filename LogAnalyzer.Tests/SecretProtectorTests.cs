using LogAnalyzer.Services;
using Xunit;

namespace LogAnalyzer.Tests;

/// <summary>Keyring-backed secret protection: token format, fallback, and migration of older values.</summary>
public class SecretProtectorTests
{
    private sealed class FakeBackend : IKeyringBackend
    {
        public string Name => "Fake keyring";
        public bool Available = true;
        public readonly Dictionary<string, string> Items = [];

        public bool TryStore(string id, string secret)
        {
            if (!Available) return false;
            Items[id] = secret;
            return true;
        }

        public string? TryLookup(string id) =>
            Available && Items.TryGetValue(id, out var secret) ? secret : null;
    }

    /// <summary>Stands in for Data Protection: reversible, recognisable, null on foreign text.</summary>
    private sealed class FakeFallback : ISecretProtector
    {
        public string Protect(string plainText) => "sealed:" + plainText;
        public string? Unprotect(string protectedText) =>
            protectedText.StartsWith("sealed:", StringComparison.Ordinal) ? protectedText["sealed:".Length..] : null;
    }

    [Fact]
    public void ProtectStoresInKeyringAndReturnsOnlyAReference()
    {
        var backend = new FakeBackend();
        var protector = new KeyringSecretProtector(backend, new FakeFallback());

        var token = protector.Protect("sk-secret");

        Assert.StartsWith(KeyringSecretProtector.KeyringPrefix, token);
        Assert.DoesNotContain("sk-secret", token);
        Assert.Equal("sk-secret", Assert.Single(backend.Items.Values));
        Assert.Equal("sk-secret", protector.Unprotect(token));
    }

    [Fact]
    public void UnprotectReturnsNullWhenKeyringItemIsGone()
    {
        var protector = new KeyringSecretProtector(new FakeBackend(), new FakeFallback());
        Assert.Null(protector.Unprotect(KeyringSecretProtector.KeyringPrefix + "missing"));
    }

    [Fact]
    public void UnavailableKeyringFallsBackWithMarkedToken()
    {
        var backend = new FakeBackend { Available = false };
        var protector = new KeyringSecretProtector(backend, new FakeFallback());

        var token = protector.Protect("sk-secret");

        Assert.StartsWith(KeyringSecretProtector.FallbackPrefix, token);
        Assert.Equal("sk-secret", protector.Unprotect(token));
        Assert.Empty(backend.Items);
    }

    [Fact]
    public void LegacyValueWithoutPrefixStillOpensThroughFallback()
    {
        var protector = new KeyringSecretProtector(new FakeBackend(), new FakeFallback());
        Assert.Equal("old-key", protector.Unprotect("sealed:old-key"));
        Assert.Null(protector.Unprotect("damaged"));
    }

    [Fact]
    public void LegacyAndFallbackValuesResealIntoKeyring()
    {
        var backend = new FakeBackend();
        var protector = new KeyringSecretProtector(backend, new FakeFallback());

        foreach (var old in new[] { "sealed:old-key", KeyringSecretProtector.FallbackPrefix + "sealed:old-key" })
        {
            var resealed = protector.TryReseal(old);
            Assert.NotNull(resealed);
            Assert.StartsWith(KeyringSecretProtector.KeyringPrefix, resealed);
            Assert.Equal("old-key", protector.Unprotect(resealed!));
        }
    }

    [Fact]
    public void ResealIsNullWhenAlreadyKeyringBackedOrKeyringUnavailable()
    {
        var backend = new FakeBackend();
        var protector = new KeyringSecretProtector(backend, new FakeFallback());
        var token = protector.Protect("sk-secret");
        Assert.Null(protector.TryReseal(token));

        backend.Available = false;
        Assert.Null(protector.TryReseal("sealed:old-key"));
        Assert.Null(protector.TryReseal("damaged"));
    }

    [Fact]
    public void FactorySelectsByOperatingSystem()
    {
        var fallback = new FakeFallback();
        Assert.IsType<KeyringSecretProtector>(SecretProtectorFactory.Create(fallback, isMacOS: true, isLinux: false));
        Assert.IsType<KeyringSecretProtector>(SecretProtectorFactory.Create(fallback, isMacOS: false, isLinux: true));
        Assert.Same(fallback, SecretProtectorFactory.Create(fallback, isMacOS: false, isLinux: false));
    }

    [Fact]
    public void RealBackendsReportUnavailableInsteadOfThrowingOffPlatform()
    {
        // In CI/sandbox there may be no libsecret and certainly no macOS Keychain: the contract is
        // "false/null", never an exception escaping into a save.
        if (!OperatingSystem.IsLinux())
            Assert.False(new LibSecretKeyringBackend().TryStore("probe", "x"));
        if (!OperatingSystem.IsMacOS())
        {
            Assert.False(new KeychainKeyringBackend().TryStore("probe", "x"));
            Assert.Null(new KeychainKeyringBackend().TryLookup("probe"));
        }
    }
}
