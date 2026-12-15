using System.Runtime.InteropServices;
using LogAnalyzer.Services;

namespace LogAnalyzer.Maui.Services;

/// <summary>
/// The Windows Open dialog for choosing a log file, starting in the app's log folder. It is owned by the app window, so
/// it opens on top of the app. Cancelling returns <c>null</c> and changes nothing.
/// <para>
/// The dialog is the system's <c>IFileOpenDialog</c>, called directly: its <c>SetFolder</c> is the only way to start the
/// Open dialog in a chosen folder from a WinUI window, and a WinUI app cannot use the WPF or Windows Forms dialogs.
/// </para>
/// </summary>
public sealed class WindowsLogFileDialog : ILogFileDialog
{
    private static readonly Guid FileOpenDialogClsid = new("DC1C5A9C-E88A-4DDE-A5A1-60F82A20AEF7");
    private static readonly Guid ShellItemIid = new("43826D1E-E718-42EE-BC55-A1E261C37BFE");

    private const uint FosPathMustExist = 0x00000800;
    private const uint FosFileMustExist = 0x00001000;
    private const uint FosForceFileSystem = 0x00000040;
    private const uint SigdnFileSystemPath = 0x80058000;

    /// <summary>HRESULT returned when the user closes the dialog without choosing: ERROR_CANCELLED.</summary>
    private const int HResultCancelled = unchecked((int)0x800704C7);

    public bool CanOpen => true;

    public Task<string?> PickAsync(string? initialFolder)
    {
        var dialog = (IFileOpenDialog)Activator.CreateInstance(Type.GetTypeFromCLSID(FileOpenDialogClsid)!)!;
        var filterMemory = IntPtr.Zero;
        var allocated = new List<IntPtr>();
        try
        {
            dialog.SetOptions(FosForceFileSystem | FosPathMustExist | FosFileMustExist);

            // The filter list is passed as raw memory: a COMDLG_FILTERSPEC array marshalled as a struct array fails
            // inside the runtime ("type library is not registered"), before the dialog is shown.
            var filters = new[]
            {
                ("Log files (*.log;*.txt)", "*.log;*.txt"),
                ("All files (*.*)", "*.*"),
            };
            filterMemory = Marshal.AllocHGlobal(2 * filters.Length * IntPtr.Size);
            for (var i = 0; i < filters.Length; i++)
            {
                var name = Marshal.StringToHGlobalUni(filters[i].Item1);
                var spec = Marshal.StringToHGlobalUni(filters[i].Item2);
                allocated.Add(name);
                allocated.Add(spec);
                Marshal.WriteIntPtr(filterMemory, 2 * i * IntPtr.Size, name);
                Marshal.WriteIntPtr(filterMemory, (2 * i + 1) * IntPtr.Size, spec);
            }
            Marshal.ThrowExceptionForHR(dialog.SetFileTypes((uint)filters.Length, filterMemory));
            dialog.SetFileTypeIndex(1);

            // Only a folder that exists: a missing one would make the dialog start somewhere else without saying so.
            if (!string.IsNullOrWhiteSpace(initialFolder) && Directory.Exists(initialFolder))
            {
                var shellItemIid = ShellItemIid;
                var hr = SHCreateItemFromParsingName(initialFolder, IntPtr.Zero, ref shellItemIid, out var folder);
                if (hr >= 0) dialog.SetFolder(folder);
            }

            // Modal: Show returns once the user has chosen or cancelled.
            var shown = dialog.Show(OwnerHandle());
            if (shown == HResultCancelled) return Task.FromResult<string?>(null);
            Marshal.ThrowExceptionForHR(shown);

            dialog.GetResult(out var result);
            result.GetDisplayName(SigdnFileSystemPath, out var namePointer);
            try
            {
                return Task.FromResult(Marshal.PtrToStringUni(namePointer));
            }
            finally
            {
                Marshal.FreeCoTaskMem(namePointer);
            }
        }
        finally
        {
            Marshal.ReleaseComObject(dialog);
            foreach (var pointer in allocated) Marshal.FreeHGlobal(pointer);
            if (filterMemory != IntPtr.Zero) Marshal.FreeHGlobal(filterMemory);
        }
    }

    private static IntPtr OwnerHandle()
    {
        var window = Microsoft.Maui.Controls.Application.Current?.Windows.FirstOrDefault();
        return window?.Handler?.PlatformView is Microsoft.UI.Xaml.Window nativeWindow
            ? WinRT.Interop.WindowNative.GetWindowHandle(nativeWindow)
            : IntPtr.Zero;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHCreateItemFromParsingName(
        string path, IntPtr bindContext, ref Guid riid, out IShellItem item);

    [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItem
    {
        // Only GetDisplayName is used; the methods before it are declared so the vtable slot matches.
        void BindToHandler(IntPtr bindContext, ref Guid handler, ref Guid riid, out IntPtr value);
        void GetParent(out IShellItem parent);
        void GetDisplayName(uint sigdnName, out IntPtr name);
    }

    [ComImport, Guid("D57C7288-D4AD-4768-BE02-9D969532D960"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFileOpenDialog
    {
        // The vtable order follows IModalWindow and IFileDialog; the slots this file does not call are declared
        // with the same signatures only to keep the calls below in the right place.
        [PreserveSig] int Show(IntPtr parent);
        // The COMDLG_FILTERSPEC array is passed as a pointer (see PickAsync).
        [PreserveSig] int SetFileTypes(uint count, IntPtr filters);
        [PreserveSig] int SetFileTypeIndex(uint index);
        [PreserveSig] int GetFileTypeIndex(out uint index);
        [PreserveSig] int Advise(IntPtr events, out uint cookie);
        [PreserveSig] int Unadvise(uint cookie);
        [PreserveSig] int SetOptions(uint options);
        [PreserveSig] int GetOptions(out uint options);
        [PreserveSig] int SetDefaultFolder(IShellItem item);
        [PreserveSig] int SetFolder(IShellItem item);
        [PreserveSig] int GetFolder(out IShellItem item);
        [PreserveSig] int GetCurrentSelection(out IShellItem item);
        [PreserveSig] int SetFileName([MarshalAs(UnmanagedType.LPWStr)] string name);
        [PreserveSig] int GetFileName(out IntPtr name);
        [PreserveSig] int SetTitle([MarshalAs(UnmanagedType.LPWStr)] string title);
        [PreserveSig] int SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)] string text);
        [PreserveSig] int SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)] string text);
        [PreserveSig] int GetResult(out IShellItem item);
        [PreserveSig] int AddPlace(IShellItem item, uint placement);
        [PreserveSig] int SetDefaultExtension([MarshalAs(UnmanagedType.LPWStr)] string extension);
        [PreserveSig] int Close(int hresult);
        [PreserveSig] int SetClientGuid(ref Guid guid);
        [PreserveSig] int ClearClientData();
        [PreserveSig] int SetFilter(IntPtr filter);
        [PreserveSig] int GetResults(out IntPtr items);
        [PreserveSig] int GetSelectedItems(out IntPtr items);
    }
}
