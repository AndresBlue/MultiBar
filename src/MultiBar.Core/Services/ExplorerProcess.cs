using System.Diagnostics;
using System.Runtime.InteropServices;
using ManagedShell.Common.Logging;
using MultiBar.Core.Native;

namespace MultiBar.Core.Services;

/// <summary>
/// Helpers for Explorer's own taskbar process.
/// </summary>
public static class ExplorerProcess
{
    // Same message as "Exit Explorer" in the taskbar's Ctrl+Shift+right-click menu
    private const uint WM_EXIT_EXPLORER = 0x5B4;

    /// <summary>
    /// Finds Explorer's Shell_TrayWnd, skipping any Shell_TrayWnd owned by another process (such as ours).
    /// </summary>
    public static IntPtr FindExplorerTray()
    {
        var explorerPids = new HashSet<uint>(Process.GetProcessesByName("explorer").Select(p => (uint)p.Id));
        IntPtr hwnd = IntPtr.Zero;
        while ((hwnd = User32Extra.FindWindowEx(IntPtr.Zero, hwnd, "Shell_TrayWnd", null)) != IntPtr.Zero)
        {
            User32Extra.GetWindowThreadProcessId(hwnd, out uint pid);
            if (explorerPids.Contains(pid))
            {
                return hwnd;
            }
        }

        return IntPtr.Zero;
    }

    /// <summary>
    /// Asks Explorer to exit gracefully (killing it if it doesn't), then starts it again.
    /// </summary>
    public static void Restart()
    {
        IntPtr tray = FindExplorerTray();
        Process? shellProcess = null;
        if (tray != IntPtr.Zero)
        {
            User32Extra.GetWindowThreadProcessId(tray, out uint pid);
            shellProcess = Process.GetProcessById((int)pid);
            PostMessage(tray, WM_EXIT_EXPLORER, IntPtr.Zero, IntPtr.Zero);
        }

        if (shellProcess != null && !shellProcess.WaitForExit(5000))
        {
            ShellLogger.Warning("ExplorerProcess: Explorer did not exit gracefully; killing it");
            shellProcess.Kill();
            shellProcess.WaitForExit(5000);
        }

        Process.Start(new ProcessStartInfo("explorer.exe") { UseShellExecute = true });

        // Wait for the new taskbar so callers can continue setting up against it
        var sw = Stopwatch.StartNew();
        while (FindExplorerTray() == IntPtr.Zero && sw.ElapsedMilliseconds < 15000)
        {
            Thread.Sleep(200);
        }
    }

    [DllImport("user32.dll")]
    private static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
}
