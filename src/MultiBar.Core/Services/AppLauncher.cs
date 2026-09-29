using System.ComponentModel;
using System.Runtime.InteropServices;
using ManagedShell.Common.Helpers;
using ManagedShell.Common.Logging;

namespace MultiBar.Core.Services;

/// <summary>
/// Starts apps from a bar, asking Windows to open them on that bar's monitor.
/// </summary>
public static class AppLauncher
{
    private const uint SEE_MASK_NOASYNC = 0x00000100;
    private const uint SEE_MASK_HMONITOR = 0x00200000;
    private const int SW_SHOWNORMAL = 1;

    /// <summary>
    /// Opens a shortcut, executable or document. <paramref name="hMonitor"/> is where new windows should appear;
    /// apps that let Windows place their first window (CW_USEDEFAULT) honour it.
    /// </summary>
    public static bool LaunchPath(string path, string? arguments, IntPtr hMonitor)
    {
        if (string.IsNullOrEmpty(path))
        {
            return false;
        }

        var info = new SHELLEXECUTEINFO
        {
            cbSize = Marshal.SizeOf<SHELLEXECUTEINFO>(),
            fMask = SEE_MASK_NOASYNC | (hMonitor != IntPtr.Zero ? SEE_MASK_HMONITOR : 0),
            lpFile = path,
            lpParameters = arguments,
            lpDirectory = File.Exists(path) && !path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)
                ? Path.GetDirectoryName(path)
                : null,
            nShow = SW_SHOWNORMAL,
            hIconOrMonitor = hMonitor
        };

        if (ShellExecuteEx(ref info))
        {
            return true;
        }

        ShellLogger.Warning($"AppLauncher: Unable to launch {path}: {new Win32Exception(Marshal.GetLastWin32Error()).Message}");
        return false;
    }

    /// <summary>
    /// Starts a packaged (UWP/MSIX) app by AppUserModelID.
    /// </summary>
    public static bool LaunchPackagedApp(string appUserModelId)
    {
        return ShellHelper.ActivateApplication(appUserModelId);
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHELLEXECUTEINFO
    {
        public int cbSize;
        public uint fMask;
        public IntPtr hwnd;
        public string? lpVerb;
        public string? lpFile;
        public string? lpParameters;
        public string? lpDirectory;
        public int nShow;
        public IntPtr hInstApp;
        public IntPtr lpIDList;
        public string? lpClass;
        public IntPtr hkeyClass;
        public uint dwHotKey;
        public IntPtr hIconOrMonitor;
        public IntPtr hProcess;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool ShellExecuteEx(ref SHELLEXECUTEINFO info);
}
