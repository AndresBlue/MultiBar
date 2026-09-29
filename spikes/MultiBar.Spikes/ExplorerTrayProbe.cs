using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Automation;

namespace MultiBar.Spikes;

/// <summary>
/// Reads what Explorer's own taskbar shows through UI Automation, to confirm coexist mode
/// doesn't take anything away from it.
/// </summary>
internal static class ExplorerTrayProbe
{
    public static List<string> ListIcons()
    {
        IntPtr tray = FindExplorerTray();
        if (tray == IntPtr.Zero)
        {
            return new List<string> { "(Explorer Shell_TrayWnd not found)" };
        }

        AutomationElement root = AutomationElement.FromHandle(tray);
        AutomationElementCollection buttons = root.FindAll(TreeScope.Descendants,
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button));

        var result = new List<string>();
        foreach (AutomationElement button in buttons)
        {
            string id = button.Current.AutomationId ?? string.Empty;
            string cls = button.Current.ClassName ?? string.Empty;

            // Only app notify icons (SystemTrayIcon ids are Explorer's own clock/volume/network buttons)
            if (id.Equals("NotifyItemIcon", StringComparison.OrdinalIgnoreCase))
            {
                result.Add($"{cls} id='{id}' name='{button.Current.Name}'");
            }
        }

        return result;
    }

    public static List<string> ListAllButtons()
    {
        IntPtr tray = FindExplorerTray();
        var result = new List<string>();
        if (tray == IntPtr.Zero)
        {
            return result;
        }

        foreach (AutomationElement button in AutomationElement.FromHandle(tray).FindAll(TreeScope.Descendants,
                     new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button)))
        {
            result.Add($"{button.Current.ClassName} id='{button.Current.AutomationId}' name='{button.Current.Name}'");
        }

        return result;
    }

    private static IntPtr FindExplorerTray()
    {
        var explorerPids = new HashSet<uint>(Process.GetProcessesByName("explorer").Select(p => (uint)p.Id));
        IntPtr hwnd = IntPtr.Zero;
        while ((hwnd = FindWindowEx(IntPtr.Zero, hwnd, "Shell_TrayWnd", null)) != IntPtr.Zero)
        {
            GetWindowThreadProcessId(hwnd, out uint pid);
            if (explorerPids.Contains(pid))
            {
                return hwnd;
            }
        }

        return IntPtr.Zero;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string? title);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
}
