using System.Runtime.InteropServices;
using ManagedShell.Common.Logging;

namespace MultiBar.Core.Tasks;

/// <summary>
/// Asks the shell for a window's AppUserModelID the way Explorer's taskbar gets it, including IDs apps set
/// process-wide (SetCurrentProcessExplicitAppUserModelID, used by Electron apps) that aren't visible as a
/// window property. Undocumented interface (see https://gist.github.com/m417z/451dfc2dad88d7ba88ed1814779a26b4);
/// callers must fall back when it is unavailable.
/// </summary>
public static class ApplicationResolver
{
    private static readonly Guid CLSID_StartMenuCacheAndAppResolver = new("660b90c8-73a9-4b58-8cae-355b7f55341b");
    private static IAppResolver8? _resolver;
    private static bool _unavailable;

    /// <summary>
    /// Returns the app ID Explorer would group the window under, or null if it can't be determined.
    /// </summary>
    public static string? GetAppIdForWindow(IntPtr hwnd)
    {
        IAppResolver8? resolver = GetResolver();
        if (resolver == null)
        {
            return null;
        }

        try
        {
            if (resolver.GetAppIDForWindow(hwnd, out IntPtr appId, out _, out _, out _) != 0 || appId == IntPtr.Zero)
            {
                return null;
            }

            try
            {
                return Marshal.PtrToStringUni(appId);
            }
            finally
            {
                Marshal.FreeCoTaskMem(appId);
            }
        }
        catch (Exception e) when (e is COMException or InvalidCastException)
        {
            ShellLogger.Debug($"ApplicationResolver: GetAppIDForWindow failed for {hwnd}: {e.Message}");
            return null;
        }
    }

    private static IAppResolver8? GetResolver()
    {
        if (_resolver != null || _unavailable)
        {
            return _resolver;
        }

        try
        {
            Type? type = Type.GetTypeFromCLSID(CLSID_StartMenuCacheAndAppResolver);
            _resolver = type == null ? null : Activator.CreateInstance(type) as IAppResolver8;
        }
        catch (Exception e) when (e is COMException or InvalidCastException)
        {
            ShellLogger.Warning($"ApplicationResolver: Unavailable, falling back to window properties: {e.Message}");
        }

        _unavailable = _resolver == null;
        return _resolver;
    }

    [ComImport]
    [Guid("de25675a-72de-44b4-9373-05170450c140")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAppResolver8
    {
        // Only the methods up to the one we call, in vtable order
        [PreserveSig] int GetAppIDForShortcut();
        [PreserveSig] int GetAppIDForShortcutObject();

        [PreserveSig]
        int GetAppIDForWindow(IntPtr hwnd, out IntPtr appId, out int pinningPrevented, out int explicitAppId, out int embeddedShortcutValid);
    }
}
