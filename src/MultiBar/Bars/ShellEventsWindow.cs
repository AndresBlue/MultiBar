using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace MultiBar.Bars;

/// <summary>
/// Hidden top-level window that receives the broadcasts MultiBar reacts to.
/// ManagedShell only processes display changes on a bar on the primary monitor, and MultiBar has none there.
/// </summary>
internal sealed class ShellEventsWindow : NativeWindow, IDisposable
{
    private const int WM_DISPLAYCHANGE = 0x007E;
    private const int WM_DEVICECHANGE = 0x0219;
    private const int WM_SETTINGCHANGE = 0x001A;
    private const int DBT_DEVNODES_CHANGED = 0x0007;

    private static readonly int TaskbarCreatedMessage = RegisterWindowMessage("TaskbarCreated");

    public ShellEventsWindow()
    {
        // Top-level (not message-only) so broadcasts reach it
        CreateHandle(new CreateParams());
    }

    /// <summary>Monitors were added, removed, moved or changed resolution.</summary>
    public event EventHandler? DisplaysChanged;

    /// <summary>Explorer (re)created its taskbar, e.g. after restarting.</summary>
    public event EventHandler? TaskbarCreated;

    /// <summary>A setting changed; the argument is the WM_SETTINGCHANGE section name (e.g. "ImmersiveColorSet").</summary>
    public event EventHandler<string>? SettingChanged;

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_DISPLAYCHANGE || (m.Msg == WM_DEVICECHANGE && m.WParam.ToInt32() == DBT_DEVNODES_CHANGED))
        {
            DisplaysChanged?.Invoke(this, EventArgs.Empty);
        }
        else if (m.Msg == WM_SETTINGCHANGE)
        {
            string area = m.LParam != IntPtr.Zero ? Marshal.PtrToStringUni(m.LParam) ?? string.Empty : string.Empty;
            SettingChanged?.Invoke(this, area);

            // Changing a monitor's scale arrives as a setting change, not a display change
            DisplaysChanged?.Invoke(this, EventArgs.Empty);
        }
        else if (m.Msg == TaskbarCreatedMessage)
        {
            TaskbarCreated?.Invoke(this, EventArgs.Empty);
        }

        base.WndProc(ref m);
    }

    public void Dispose()
    {
        DestroyHandle();
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int RegisterWindowMessage(string message);
}
