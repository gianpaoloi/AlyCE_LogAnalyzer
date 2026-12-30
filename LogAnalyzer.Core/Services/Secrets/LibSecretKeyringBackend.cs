using System.Runtime.InteropServices;

namespace LogAnalyzer.Services;

/// <summary>
/// Linux Secret Service through libsecret (GNOME Keyring, KWallet, …). The secret travels only
/// through the library call — never a command line. Every failure (library missing, no D-Bus
/// session, no keyring, locked collection) is reported as "unavailable" so the caller can fall
/// back instead of crashing.
/// </summary>
public sealed class LibSecretKeyringBackend : IKeyringBackend
{
    public string Name => "Linux Secret Service (libsecret)";

    private const string SchemaName = "com.teamsystem.alyce.loganalyzer.secret";
    private const string Label = "AlyCE Log Analyzer secret";

    public bool TryStore(string id, string secret)
    {
        try
        {
            using var schema = new Schema();
            var ok = secret_password_store_sync(schema.Ptr, IntPtr.Zero, Label, secret, IntPtr.Zero,
                out var error, "account", id, IntPtr.Zero);
            FreeError(error);
            return ok;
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
            using var schema = new Schema();
            var ptr = secret_password_lookup_sync(schema.Ptr, IntPtr.Zero, out var error, "account", id, IntPtr.Zero);
            FreeError(error);
            if (ptr == IntPtr.Zero) return null;
            try
            {
                return Marshal.PtrToStringUTF8(ptr);
            }
            finally
            {
                secret_password_free(ptr);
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
            using var schema = new Schema();
            var ok = secret_password_clear_sync(schema.Ptr, IntPtr.Zero,
                out var error, "account", id, IntPtr.Zero);
            FreeError(error);
            return ok;
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            return false;
        }
    }

    private static void FreeError(IntPtr error)
    {
        if (error != IntPtr.Zero) g_error_free(error);
    }

    /// <summary>
    /// A SecretSchema built in unmanaged memory: name, flags, then 32 attribute slots
    /// (name + type), the first being the string attribute "account" the id is stored under.
    /// </summary>
    private sealed class Schema : IDisposable
    {
        // SecretSchema: const gchar *name; SecretSchemaFlags flags; SecretSchemaAttribute attributes[32];
        // SecretSchemaAttribute: const gchar *name; SecretSchemaAttributeType type; (padded to pointer size)
        private const int AttributeCount = 32;
        private readonly IntPtr _name;
        private readonly IntPtr _attributeName;

        public IntPtr Ptr { get; }

        public Schema()
        {
            var attributeSize = IntPtr.Size + sizeof(int);
            attributeSize = (attributeSize + IntPtr.Size - 1) / IntPtr.Size * IntPtr.Size;
            Ptr = Marshal.AllocHGlobal(IntPtr.Size + sizeof(int) + AttributeCount * attributeSize + IntPtr.Size);
            for (var i = 0; i < IntPtr.Size + sizeof(int) + AttributeCount * attributeSize + IntPtr.Size; i++)
                Marshal.WriteByte(Ptr, i, 0);

            _name = Marshal.StringToCoTaskMemUTF8(SchemaName);
            _attributeName = Marshal.StringToCoTaskMemUTF8("account");
            Marshal.WriteIntPtr(Ptr, 0, _name);
            // flags at offset IntPtr.Size stay 0 (SECRET_SCHEMA_NONE); attributes start after alignment.
            var attributes = Ptr + IntPtr.Size * 2;
            Marshal.WriteIntPtr(attributes, 0, _attributeName);
            Marshal.WriteInt32(attributes, IntPtr.Size, 0); // SECRET_SCHEMA_ATTRIBUTE_STRING
        }

        public void Dispose()
        {
            Marshal.FreeHGlobal(Ptr);
            Marshal.FreeCoTaskMem(_name);
            Marshal.FreeCoTaskMem(_attributeName);
        }
    }

    [DllImport("libsecret-1.so.0", CharSet = CharSet.Ansi)]
    [return: MarshalAs(UnmanagedType.I1)]
    private static extern bool secret_password_store_sync(
        IntPtr schema, IntPtr collection, string label, string password, IntPtr cancellable,
        out IntPtr error, string attributeName, string attributeValue, IntPtr terminator);

    [DllImport("libsecret-1.so.0", CharSet = CharSet.Ansi)]
    private static extern IntPtr secret_password_lookup_sync(
        IntPtr schema, IntPtr cancellable, out IntPtr error,
        string attributeName, string attributeValue, IntPtr terminator);

    [DllImport("libsecret-1.so.0", CharSet = CharSet.Ansi)]
    [return: MarshalAs(UnmanagedType.I1)]
    private static extern bool secret_password_clear_sync(
        IntPtr schema, IntPtr cancellable, out IntPtr error,
        string attributeName, string attributeValue, IntPtr terminator);

    [DllImport("libsecret-1.so.0")]
    private static extern void secret_password_free(IntPtr password);

    [DllImport("libglib-2.0.so.0")]
    private static extern void g_error_free(IntPtr error);
}
