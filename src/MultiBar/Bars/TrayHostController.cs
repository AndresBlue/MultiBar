using System.Runtime.InteropServices;
using System.Windows.Threading;
using ManagedShell.Common.Helpers;
using ManagedShell.Interop;
using ManagedShell.WindowsTray;
using MultiBar.Core.Services;

namespace MultiBar.Bars;

/// <summary>
/// Positions ManagedShell's hidden Shell_TrayWnd. Shell UI such as Start locates "the taskbar" through it,
/// so it normally mirrors Explorer's primary taskbar, and moves onto one of our bars while that bar is
/// opening Start or other shell UI.
/// </summary>
public sealed class TrayHostController : IDisposable
{
    private readonly NotificationArea _notificationArea;
    private readonly AppVisibilityHelper _appVisibility = new(false);
    private readonly DispatcherTimer _revertTimer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private DateTime _hostedUntil;

    public TrayHostController(NotificationArea notificationArea)
    {
        _notificationArea = notificationArea;
        _revertTimer.Tick += (_, _) =>
        {
            // Keep hosting while Start (opened from our bar) is still visible
            if (DateTime.UtcNow < _hostedUntil || _appVisibility.IsLauncherVisible())
            {
                return;
            }

            _revertTimer.Stop();
            MirrorExplorerTaskbar();
        };
    }

    /// <summary>
    /// Moves the hidden tray to Explorer's primary taskbar, where apps expect "the taskbar" to be.
    /// </summary>
    public void MirrorExplorerTaskbar()
    {
        IntPtr explorerTray = ExplorerProcess.FindExplorerTray();
        if (explorerTray == IntPtr.Zero || !GetWindowRect(explorerTray, out NativeMethods.Rect rect))
        {
            return;
        }

        _notificationArea.SetTrayHostSizeData(new TrayHostSizeData { edge = NativeMethods.ABEdge.ABE_BOTTOM, rc = rect });
    }

    /// <summary>
    /// Moves the hidden tray onto a bar for at least <paramref name="minimum"/>, and until Start closes.
    /// </summary>
    public void HostOn(IntPtr barHwnd, TimeSpan minimum)
    {
        if (!GetWindowRect(barHwnd, out NativeMethods.Rect rect))
        {
            return;
        }

        _notificationArea.SetTrayHostSizeData(new TrayHostSizeData { edge = NativeMethods.ABEdge.ABE_BOTTOM, rc = rect });
        _hostedUntil = DateTime.UtcNow + minimum;
        _revertTimer.Stop();
        _revertTimer.Start();
    }

    public void Dispose()
    {
        _revertTimer.Stop();
        _appVisibility.Dispose();
    }

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out NativeMethods.Rect rect);
}
