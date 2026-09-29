using System.Collections.Specialized;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows.Data;
using ManagedShell.Common.Logging;
using ManagedShell.WindowsTasks;

namespace MultiBar.Tasks;

/// <summary>
/// Moves the first window of an app launched from a bar onto that bar's monitor, for apps that ignore the
/// monitor hint ShellExecute passes them.
/// </summary>
public sealed class LaunchTracker : IDisposable
{
    private static readonly TimeSpan PendingFor = TimeSpan.FromSeconds(10);

    private readonly ICollectionView _windows;
    private readonly List<PendingLaunch> _pending = new();

    public LaunchTracker(ManagedShell.WindowsTasks.Tasks tasks)
    {
        _windows = tasks.CreateGroupedWindowsCollection();
        _windows.CollectionChanged += Windows_CollectionChanged;
    }

    /// <summary>
    /// Expect a new window of the app with <paramref name="groupKey"/> to appear, and put it on <paramref name="hMonitor"/>.
    /// </summary>
    public void Track(string groupKey, IntPtr hMonitor)
    {
        _pending.RemoveAll(p => p.GroupKey == groupKey);
        _pending.Add(new PendingLaunch(groupKey, hMonitor, DateTime.UtcNow + PendingFor));
    }

    private void Windows_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        _pending.RemoveAll(p => p.Deadline < DateTime.UtcNow);
        if (_pending.Count == 0 || e.NewItems == null)
        {
            return;
        }

        foreach (ApplicationWindow window in e.NewItems.OfType<ApplicationWindow>())
        {
            PendingLaunch? launch = _pending.FirstOrDefault(p => p.GroupKey == window.Category);
            if (launch == null)
            {
                continue;
            }

            _pending.Remove(launch);
            if (window.HMonitor != launch.HMonitor)
            {
                ShellLogger.Debug($"LaunchTracker: Moving {window.Title} to the monitor it was launched from");
                MoveToMonitor(window.Handle, launch.HMonitor);
            }
        }
    }

    /// <summary>
    /// Moves a window to another monitor keeping its position relative to the work area, and keeps it maximized.
    /// </summary>
    public static void MoveToMonitor(IntPtr hwnd, IntPtr targetMonitor)
    {
        IntPtr sourceMonitor = MonitorFromWindow(hwnd, 2 /* MONITOR_DEFAULTTONEAREST */);
        if (!TryGetWorkArea(sourceMonitor, out RECT source) || !TryGetWorkArea(targetMonitor, out RECT target))
        {
            return;
        }

        bool maximized = IsZoomed(hwnd);
        if (maximized)
        {
            ShowWindow(hwnd, 9 /* SW_RESTORE */);
        }

        GetWindowRect(hwnd, out RECT rect);
        int width = rect.Right - rect.Left;
        int height = rect.Bottom - rect.Top;
        int left = Math.Clamp(target.Left + (rect.Left - source.Left), target.Left, Math.Max(target.Left, target.Right - width));
        int top = Math.Clamp(target.Top + (rect.Top - source.Top), target.Top, Math.Max(target.Top, target.Bottom - height));

        SetWindowPos(hwnd, IntPtr.Zero, left, top, 0, 0, 0x0001 /* NOSIZE */ | 0x0004 /* NOZORDER */ | 0x0010 /* NOACTIVATE */);

        if (maximized)
        {
            ShowWindow(hwnd, 3 /* SW_MAXIMIZE */);
        }
    }

    private static bool TryGetWorkArea(IntPtr hMonitor, out RECT workArea)
    {
        var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        bool ok = GetMonitorInfo(hMonitor, ref info);
        workArea = info.rcWork;
        return ok;
    }

    public void Dispose()
    {
        _windows.CollectionChanged -= Windows_CollectionChanged;
        (_windows as ListCollectionView)?.DetachFromSourceCollection();
        _pending.Clear();
    }

    private sealed record PendingLaunch(string GroupKey, IntPtr HMonitor, DateTime Deadline);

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

    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
    [DllImport("user32.dll")] private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO info);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] private static extern bool IsZoomed(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hWnd, int cmd);
}
