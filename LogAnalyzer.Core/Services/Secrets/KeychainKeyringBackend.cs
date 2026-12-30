using System.Runtime.InteropServices;
using System.Text;

namespace LogAnalyzer.Services;

/// <summary>
/// macOS Keychain through the Security framework: a generic-password item per secret, service
/// <c>com.teamsystem.alyce.loganalyzer</c>, account = the opaque id in the stored token. The secret
/// travels only through the framework call — never a command line. Every failure (locked keychain,
/// item removed, framework unavailable) is "unavailable"/null so the caller can fall back.
/// </summary>
public sealed class KeychainKeyringBackend : IKeyringBackend
{
    public string Name => "macOS Keychain";

    private const string Service = "com.teamsystem.alyce.loganalyzer";
    private const int ErrSecSuccess = 0;
    private const int ErrSecItemNotFound = -25300;
    private const uint KCFStringEncodingUtf8 = 0x08000100;

    public bool TryStore(string id, string secret)
    {
        try
        {
            // Replace any previous item for this id, then add. A fresh id each Protect makes the
            // delete a no-op in practice, but keeps retries idempotent.
            using var query = new Query(id);
            SecItemDelete(query.Ptr);

            using var attributes = new Query(id, secret);
            return SecItemAdd(attributes.Ptr, IntPtr.Zero) == ErrSecSuccess;
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            return false;
        }
    }

    public string? TryLookup(string id)
    {
        try
        {
            using var query = new Query(id, returnData: true);
            var status = SecItemCopyMatching(query.Ptr, out var result);
            if (status != ErrSecSuccess || result == IntPtr.Zero) return null;
            try
            {
                var length = CFDataGetLength(result).ToInt64();
                var bytes = CFDataGetBytePtr(result);
                if (bytes == IntPtr.Zero || length < 0) return null;
                var buffer = new byte[length];
                Marshal.Copy(bytes, buffer, 0, buffer.Length);
                return Encoding.UTF8.GetString(buffer);
            }
            finally
            {
                CFRelease(result);
            }
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            return null;
        }
    }

    public bool TryDelete(string id)
    {
        try
        {
            using var query = new Query(id);
            var status = SecItemDelete(query.Ptr);
            // Already gone is the state the caller asked for.
            return status is ErrSecSuccess or ErrSecItemNotFound;
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            return false;
        }
    }

    /// <summary>Builds the CFDictionary query/attributes for one item; owns and releases its CF objects.</summary>
    private sealed class Query : IDisposable
    {
        private readonly List<IntPtr> _owned = [];

        public IntPtr Ptr { get; }

        public Query(string account, string? secret = null, bool returnData = false)
        {
            var keys = new List<IntPtr>
            {
                Constant("kSecClass"),
                Constant("kSecAttrService"),
                Constant("kSecAttrAccount"),
            };
            var values = new List<IntPtr>
            {
                Constant("kSecClassGenericPassword"),
                Track(CFString(Service)),
                Track(CFString(account)),
            };
            if (secret is not null)
            {
                keys.Add(Constant("kSecValueData"));
                var bytes = Encoding.UTF8.GetBytes(secret);
                values.Add(Track(CFDataCreate(IntPtr.Zero, bytes, new IntPtr(bytes.Length))));
                // Explicit accessibility instead of the system default: readable only while this
                // device is unlocked, and never synced or restored onto another device.
                keys.Add(Constant("kSecAttrAccessible"));
                values.Add(Constant("kSecAttrAccessibleWhenUnlockedThisDeviceOnly"));
            }
            if (returnData)
            {
                keys.Add(Constant("kSecReturnData"));
                values.Add(Constant("kCFBooleanTrue"));
                keys.Add(Constant("kSecMatchLimit"));
                values.Add(Constant("kSecMatchLimitOne"));
            }

            Ptr = CFDictionaryCreate(IntPtr.Zero, keys.ToArray(), values.ToArray(),
                new IntPtr(keys.Count), IntPtr.Zero, IntPtr.Zero);
        }

        private IntPtr Track(IntPtr cf)
        {
            _owned.Add(cf);
            return cf;
        }

        public void Dispose()
        {
            if (Ptr != IntPtr.Zero) CFRelease(Ptr);
            foreach (var cf in _owned)
                if (cf != IntPtr.Zero) CFRelease(cf);
        }
    }

    private static IntPtr CFString(string value) =>
        CFStringCreateWithCString(IntPtr.Zero, value, KCFStringEncodingUtf8);

    /// <summary>Reads an exported CFStringRef constant (kSecClass, …) from Security/CoreFoundation.</summary>
    private static IntPtr Constant(string name)
    {
        foreach (var library in new[] { Security, CoreFoundation })
        {
            if (NativeLibrary.TryLoad(library, out var handle) &&
                NativeLibrary.TryGetExport(handle, name, out var symbol))
                return Marshal.ReadIntPtr(symbol);
        }
        throw new EntryPointNotFoundException(name);
    }

    private const string Security = "/System/Library/Frameworks/Security.framework/Security";
    private const string CoreFoundation = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";

    [DllImport(Security)]
    private static extern int SecItemAdd(IntPtr attributes, IntPtr result);

    [DllImport(Security)]
    private static extern int SecItemCopyMatching(IntPtr query, out IntPtr result);

    [DllImport(Security)]
    private static extern int SecItemDelete(IntPtr query);

    [DllImport(CoreFoundation, CharSet = CharSet.Ansi)]
    private static extern IntPtr CFStringCreateWithCString(IntPtr allocator, string value, uint encoding);

    [DllImport(CoreFoundation)]
    private static extern IntPtr CFDataCreate(IntPtr allocator, byte[] bytes, IntPtr length);

    [DllImport(CoreFoundation)]
    private static extern IntPtr CFDataGetLength(IntPtr data);

    [DllImport(CoreFoundation)]
    private static extern IntPtr CFDataGetBytePtr(IntPtr data);

    [DllImport(CoreFoundation)]
    private static extern IntPtr CFDictionaryCreate(
        IntPtr allocator, IntPtr[] keys, IntPtr[] values, IntPtr count, IntPtr keyCallbacks, IntPtr valueCallbacks);

    [DllImport(CoreFoundation)]
    private static extern void CFRelease(IntPtr cf);
}
