using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace CompleteGit.Shell;

/// <summary>
/// Gives the app one fixed taskbar identity and tells Explorer how to relaunch it. The app runs from a throwaway copy
/// under %LOCALAPPDATA%\CompleteGit\run (see <see cref="Updater"/>), so without this a taskbar pin made from the running
/// window points at that copy's exe, which is deleted on the next launch.
/// </summary>
public static class TaskbarIdentity
{
    private const string AppId = "TenTonCat.CompleteGit";

    // propkey.h: PKEY_AppUserModel_*
    private static readonly Guid AppUserModelFmtid = new("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3");
    private static readonly PropertyKey RelaunchCommand = new(AppUserModelFmtid, 2);
    private static readonly PropertyKey RelaunchIconResource = new(AppUserModelFmtid, 3);
    private static readonly PropertyKey RelaunchDisplayNameResource = new(AppUserModelFmtid, 4);
    private static readonly PropertyKey Id = new(AppUserModelFmtid, 5);

    /// <summary>Sets the process-wide app ID. Call before any window is shown.</summary>
    public static void ApplyToProcess()
    {
        try { SetCurrentProcessExplicitAppUserModelID(AppId); } catch { /* non-fatal */ }
    }

    /// <summary>Makes a pin of <paramref name="w"/> launch the stable published exe rather than the running copy.</summary>
    public static void Apply(Window w)
    {
        w.SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(w).Handle;
            var exe = Path.Combine(Updater.SourceDir ?? Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory), "CompleteGit.exe");
            SetAll(hwnd, AppId, $"\"{exe}\"", "CompleteGit", $"{exe},0");
            // The shell asks for these to be cleared before the window goes away.
            w.Closed += (_, _) => SetAll(hwnd, null, null, null, null);
        };
    }

    private static void SetAll(IntPtr hwnd, string? id, string? command, string? name, string? icon)
    {
        try
        {
            var iid = typeof(IPropertyStore).GUID;
            if (SHGetPropertyStoreForWindow(hwnd, ref iid, out var store) != 0) return;
            try
            {
                // RelaunchCommand and its name/icon are only honoured when the window's own ID is set.
                Set(store, Id, id);
                Set(store, RelaunchCommand, command);
                Set(store, RelaunchDisplayNameResource, name);
                Set(store, RelaunchIconResource, icon);
                store.Commit();
            }
            finally { Marshal.ReleaseComObject(store); }
        }
        catch { /* non-fatal: pinning just falls back to the running exe */ }
    }

    private static void Set(IPropertyStore store, PropertyKey key, string? value)
    {
        var pv = new PropVariant();
        if (value != null) { pv.vt = 31 /* VT_LPWSTR */; pv.p = Marshal.StringToCoTaskMemUni(value); }
        try { store.SetValue(ref key, ref pv); }
        finally { PropVariantClear(ref pv); }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PropertyKey(Guid fmtid, uint pid)
    {
        public Guid fmtid = fmtid;
        public uint pid = pid;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PropVariant
    {
        public ushort vt;
        public ushort r1, r2, r3;
        public IntPtr p;
        public IntPtr p2;
    }

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        void GetCount(out uint count);
        void GetAt(uint index, out PropertyKey key);
        void GetValue(ref PropertyKey key, out PropVariant value);
        void SetValue(ref PropertyKey key, ref PropVariant value);
        void Commit();
    }

    [DllImport("shell32.dll")]
    private static extern int SHGetPropertyStoreForWindow(IntPtr hwnd, ref Guid riid, out IPropertyStore store);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    private static extern void SetCurrentProcessExplicitAppUserModelID(string appId);

    [DllImport("ole32.dll")]
    private static extern int PropVariantClear(ref PropVariant pv);
}
