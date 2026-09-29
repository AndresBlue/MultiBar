using System.Runtime.InteropServices;
using static ManagedShell.Interop.NativeMethods;

namespace MultiBar.Core.Tasks;

/// <summary>
/// Reads what the taskbar needs from a shortcut: its AppUserModelID and target.
/// </summary>
public static class ShortcutInfo
{
    private static readonly PROPERTYKEY PKEY_AppUserModel_ID = new() { fmtid = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), pid = 5 };
    private static readonly PROPERTYKEY PKEY_Link_TargetParsingPath = new() { fmtid = new Guid("B9B4B3FC-2B51-4A42-B5D8-324146AFCF25"), pid = 2 };

    public static (string? AppUserModelId, string? TargetPath) Read(string shortcutPath)
    {
        Guid iid = typeof(IPropertyStore).GUID;
        if (SHGetPropertyStoreFromParsingName(shortcutPath, IntPtr.Zero, 0 /* GPS_DEFAULT */, ref iid, out IPropertyStore? store) != 0 || store == null)
        {
            return (null, null);
        }

        try
        {
            return (GetString(store, PKEY_AppUserModel_ID), GetString(store, PKEY_Link_TargetParsingPath));
        }
        finally
        {
            Marshal.ReleaseComObject(store);
        }
    }

    private static string? GetString(IPropertyStore store, PROPERTYKEY key)
    {
        try
        {
            store.GetValue(ref key, out PropVariant value);
            try
            {
                return value.Value as string is { Length: > 0 } s ? s : null;
            }
            finally
            {
                value.Clear();
            }
        }
        catch (COMException)
        {
            return null;
        }
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHGetPropertyStoreFromParsingName(string path, IntPtr bindContext, int flags, ref Guid riid,
        [MarshalAs(UnmanagedType.Interface)] out IPropertyStore? store);
}
