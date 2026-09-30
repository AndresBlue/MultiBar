using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Threading;
using ManagedShell.Common.Helpers;
using ManagedShell.Common.Logging;

namespace MultiBar.Core.Services;

/// <summary>
/// Opens Windows' Quick Settings and Notification Center, then moves them onto the bar's monitor.
/// Windows always opens them on the primary monitor when a third-party app asks (docs/SPIKES.md, spike 5),
/// but their windows can be moved.
/// </summary>
public static class ShellFlyouts
{
    private static readonly TimeSpan WaitForWindow = TimeSpan.FromMilliseconds(1500);

    public static void ShowQuickSettings(IntPtr targetMonitor) =>
        ShowAndMove(ShellHelper.ShowActionCenter, FindQuickSettings, targetMonitor);

    public static void ShowNotificationCenter(IntPtr targetMonitor) =>
        ShowAndMove(ShellHelper.ShowNotificationCenter, FindNotificationCenter, targetMonitor);

    /// <summary>
    /// Opens Windows Search (Win+S), which always opens on the primary monitor, and moves it to the bar's.
    /// </summary>
    public static void ShowSearch(IntPtr targetMonitor) =>
        ShowAndMove(ShellHelper.ShowStartSearchMenu, FindSearch, targetMonitor);

    public static bool IsSearchOpen => FindSearch() != IntPtr.Zero;

    public static bool IsQuickSettingsOpen => FindQuickSettings() != IntPtr.Zero;

    public static bool IsNotificationCenterOpen => FindNotificationCenter() != IntPtr.Zero;

    private static void ShowAndMove(Action open, Func<IntPtr> find, IntPtr targetMonitor)
    {
        open();

        // Watch on a background thread at a high rate so the panel moves within a few milliseconds of appearing,
        // before its opening animation is really visible; keep watching briefly in case the shell puts it back
        Task.Run(() =>
        {
            var stopwatch = Stopwatch.StartNew();
            TimeSpan? movedAt = null;
            int moves = 0;

            while (stopwatch.Elapsed < WaitForWindow && moves < 4)
            {
                IntPtr hwnd = find();
                if (hwnd == IntPtr.Zero)
                {
                    if (movedAt != null)
                    {
                        // Closed after we moved it
                        return;
                    }

                    Thread.Sleep(1);
                    continue;
                }

                if (MonitorFromWindow(hwnd, 2 /* MONITOR_DEFAULTTONEAREST */) != targetMonitor)
                {
                    MoveToMonitor(hwnd, targetMonitor);
                    moves++;
                    movedAt = stopwatch.Elapsed;
                    ShellLogger.Debug($"ShellFlyouts: Moved panel to the bar's monitor after {stopwatch.ElapsedMilliseconds} ms");
                }
                else if (movedAt != null && stopwatch.Elapsed - movedAt > TimeSpan.FromMilliseconds(500))
                {
                    return;
                }

                Thread.Sleep(movedAt == null ? 1 : 10);
            }
        });
    }

    /// <summary>
    /// Keeps the panel's position relative to the bottom-right corner of the work area, on another monitor.
    /// </summary>
    private static void MoveToMonitor(IntPtr hwnd, IntPtr targetMonitor)
    {
        IntPtr sourceMonitor = MonitorFromWindow(hwnd, 2 /* MONITOR_DEFAULTTONEAREST */);
        if (sourceMonitor == targetMonitor || !TryGetWorkArea(sourceMonitor, out RECT source) || !TryGetWorkArea(targetMonitor, out RECT target))
        {
            return;
        }

        GetWindowRect(hwnd, out RECT rect);
        int x = target.Right - (source.Right - rect.Left);
        int y = target.Bottom - (source.Bottom - rect.Top);
        int height = rect.Bottom - rect.Top;

        // Full-height panels keep filling the work area if the target's height differs
        if (rect.Top <= source.Top && rect.Bottom >= source.Bottom)
        {
            y = target.Top;
            height = target.Bottom - target.Top;
        }

        SetWindowPos(hwnd, IntPtr.Zero, x, y, rect.Right - rect.Left, height, 0x0004 /* NOZORDER */ | 0x0010 /* NOACTIVATE */);
    }

    // Search (and Start) are hosted by SearchHost; the open one is the foreground window
    private static IntPtr FindSearch()
    {
        IntPtr foreground = GetForegroundWindow();
        return foreground != IntPtr.Zero && ClassOf(foreground) == "Windows.UI.Core.CoreWindow" && ProcessNameOf(foreground) == "SearchHost"
            ? foreground
            : IntPtr.Zero;
    }

    // Quick Settings reports itself as cloaked even while shown, so look for it as the foreground window
    private static IntPtr FindQuickSettings()
    {
        IntPtr foreground = GetForegroundWindow();
        return foreground != IntPtr.Zero && ClassOf(foreground) == "ControlCenterWindow" ? foreground : IntPtr.Zero;
    }

    private static IntPtr FindNotificationCenter() => FindVisible(hwnd =>
    {
        if (ClassOf(hwnd) != "Windows.UI.Core.CoreWindow" || ProcessNameOf(hwnd) != "ShellExperienceHost")
        {
            return false;
        }

        // A tall, narrow panel (the calendar/notifications column), not other ShellExperienceHost surfaces
        GetWindowRect(hwnd, out RECT rect);
        return rect.Right - rect.Left < 700 && rect.Bottom - rect.Top > 400;
    });

    private static IntPtr FindVisible(Func<IntPtr, bool> predicate)
    {
        IntPtr found = IntPtr.Zero;
        EnumWindows((hwnd, _) =>
        {
            if (IsWindowVisible(hwnd) && !IsCloaked(hwnd) && predicate(hwnd))
            {
                found = hwnd;
                return false;
            }

            return true;
        }, IntPtr.Zero);
        return found;
    }

    private static string ClassOf(IntPtr hwnd)
    {
        var sb = new StringBuilder(128);
        GetClassName(hwnd, sb, sb.Capacity);
        return sb.ToString();
    }

    private static string? ProcessNameOf(IntPtr hwnd)
    {
        GetWindowThreadProcessId(hwnd, out uint pid);
        try
        {
            return Process.GetProcessById((int)pid).ProcessName;
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private static bool IsCloaked(IntPtr hwnd) =>
        DwmGetWindowAttribute(hwnd, 14 /* DWMWA_CLOAKED */, out int cloaked, sizeof(int)) == 0 && cloaked != 0;

    private static bool TryGetWorkArea(IntPtr hMonitor, out RECT workArea)
    {
        var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        bool ok = GetMonitorInfo(hMonitor, ref info);
        workArea = info.rcWork;
        return ok;
    }

    private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc proc, IntPtr lParam);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hWnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr hWnd, StringBuilder name, int max);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
    [DllImport("user32.dll")] private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO info);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attr, out int value, int size);
}
