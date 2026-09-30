using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace MultiBar.Spikes;

/// <summary>
/// Helpers to find out where shell UI (Start, Quick Settings, Notification Center) actually appeared.
/// </summary>
internal static class WindowProbe
{
    private static readonly string[] ShellHostProcesses =
    {
        "StartMenuExperienceHost", "ShellHost", "ShellExperienceHost", "SearchHost"
    };

    public static IntPtr Foreground => GetForegroundWindow();

    public static IntPtr MonitorFromScreen(Screen screen)
    {
        var center = new POINT
        {
            X = screen.Bounds.Left + screen.Bounds.Width / 2,
            Y = screen.Bounds.Top + screen.Bounds.Height / 2
        };
        return MonitorFromPoint(center, 2 /* MONITOR_DEFAULTTONEAREST */);
    }

    public static string Describe(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero)
        {
            return "(none)";
        }

        var cls = new StringBuilder(256);
        GetClassName(hwnd, cls, cls.Capacity);
        var title = new StringBuilder(256);
        GetWindowText(hwnd, title, title.Capacity);
        GetWindowThreadProcessId(hwnd, out uint pid);
        string process;
        try
        {
            process = Process.GetProcessById((int)pid).ProcessName;
        }
        catch
        {
            process = pid.ToString();
        }

        DwmGetWindowAttribute(hwnd, 9 /* DWMWA_EXTENDED_FRAME_BOUNDS */, out RECT rc, Marshal.SizeOf<RECT>());
        var rect = System.Drawing.Rectangle.FromLTRB(rc.Left, rc.Top, rc.Right, rc.Bottom);
        string screen = rect.Width > 0 ? Screen.FromRectangle(rect).DeviceName : "?";
        return $"{process} class='{cls}' title='{title}' rect={rect} on {screen}";
    }

    /// <summary>
    /// Visible top-level windows that belong to the shell experience hosts.
    /// </summary>
    public static List<string> DescribeShellHostWindows()
    {
        var pids = new HashSet<uint>(ShellHostProcesses
            .SelectMany(Process.GetProcessesByName)
            .Select(p => (uint)p.Id));

        var result = new List<string>();
        EnumWindows((hwnd, _) =>
        {
            GetWindowThreadProcessId(hwnd, out uint pid);
            if (pids.Contains(pid) && IsWindowVisible(hwnd) && !IsCloaked(hwnd))
            {
                GetWindowRect(hwnd, out RECT rc);
                if (rc.Right - rc.Left > 1 && rc.Bottom - rc.Top > 1)
                {
                    result.Add(Describe(hwnd));
                }
            }

            return true;
        }, IntPtr.Zero);
        return result;
    }

    /// <summary>
    /// Moves the foreground window horizontally and reports whether it stays there.
    /// </summary>
    public static void TryMoveForeground(int dx)
    {
        IntPtr hwnd = GetForegroundWindow();
        Console.WriteLine($"  before: {Describe(hwnd)}");
        GetWindowRect(hwnd, out RECT rc);
        bool ok = SetWindowPos(hwnd, IntPtr.Zero, rc.Left + dx, rc.Top, 0, 0, 0x0001 /* NOSIZE */ | 0x0004 /* NOZORDER */ | 0x0010 /* NOACTIVATE */);
        int error = Marshal.GetLastWin32Error();
        Thread.Sleep(600);
        Console.WriteLine($"  SetWindowPos ok={ok} error={error}");
        Console.WriteLine($"  after:  {Describe(hwnd)}");
    }

    /// <summary>
    /// Visible, titled top-level windows with the style bits the taskbar rules look at.
    /// </summary>
    public static List<string> ListTopLevelWindows()
    {
        var result = new List<string>();
        EnumWindows((hwnd, _) =>
        {
            if (!IsWindowVisible(hwnd))
            {
                return true;
            }

            var title = new StringBuilder(256);
            GetWindowText(hwnd, title, title.Capacity);
            if (title.Length == 0)
            {
                return true;
            }

            long exStyle = GetWindowLongPtr(hwnd, -20 /* GWL_EXSTYLE */).ToInt64();
            IntPtr owner = GetWindow(hwnd, 4 /* GW_OWNER */);
            result.Add($"'{title}' owner={owner} tool={(exStyle & 0x80) != 0} app={(exStyle & 0x40000) != 0} noactivate={(exStyle & 0x8000000) != 0} cloaked={IsCloaked(hwnd)} :: {Describe(hwnd)}");
            return true;
        }, IntPtr.Zero);
        result.Add($"desktop: {GetThreadDesktopName()}");
        return result;
    }

    public static List<IntPtr> VisibleTitledWindows()
    {
        var result = new List<IntPtr>();
        EnumWindows((hwnd, _) =>
        {
            if (IsWindowVisible(hwnd) && GetWindowTextLength(hwnd) > 0)
            {
                result.Add(hwnd);
            }

            return true;
        }, IntPtr.Zero);
        return result;
    }

    [DllImport("user32.dll")] private static extern int GetWindowTextLength(IntPtr hWnd);

    private static string GetThreadDesktopName()
    {
        IntPtr desk = GetThreadDesktop(GetCurrentThreadId());
        var name = new StringBuilder(256);
        GetUserObjectInformation(desk, 2 /* UOI_NAME */, name, name.Capacity * 2, out _);
        return name.ToString();
    }

    [DllImport("user32.dll")] private static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int index);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr hWnd, uint cmd);
    [DllImport("user32.dll")] private static extern IntPtr GetThreadDesktop(uint threadId);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool GetUserObjectInformation(IntPtr obj, int index, StringBuilder info, int length, out int needed);

    public static IntPtr FindByClass(string className) => FindWindow(className, null);

    public static string DescribeSearchHostWindows()
    {
        var pids = new HashSet<uint>(Process.GetProcessesByName("SearchHost").Select(p => (uint)p.Id));
        var parts = new List<string>();
        IntPtr fg = GetForegroundWindow();
        EnumWindows((hwnd, _) =>
        {
            GetWindowThreadProcessId(hwnd, out uint pid);
            if (pids.Contains(pid) && GetWindowTextLength(hwnd) > 0)
            {
                GetWindowRect(hwnd, out RECT rc);
                var cls = new StringBuilder(64);
                GetClassName(hwnd, cls, cls.Capacity);
                parts.Add($"[{cls} vis={IsWindowVisible(hwnd)} cloaked={IsCloaked(hwnd)} fg={hwnd == fg} {rc.Left},{rc.Top} {rc.Right - rc.Left}x{rc.Bottom - rc.Top}]");
            }

            return true;
        }, IntPtr.Zero);
        return string.Join(" ", parts);
    }

    public static bool IsVisible(IntPtr hwnd) => IsWindowVisible(hwnd);

    public static void MoveBy(IntPtr hwnd, int dx)
    {
        GetWindowRect(hwnd, out RECT rc);
        bool ok = SetWindowPos(hwnd, IntPtr.Zero, rc.Left + dx, rc.Top, 0, 0, 0x0001 | 0x0004 | 0x0010);
        Console.WriteLine($"  MoveBy ok={ok} error={Marshal.GetLastWin32Error()}");
    }

    public static bool IsFrontTrayOurs()
    {
        IntPtr tray = FindWindow("Shell_TrayWnd", null);
        GetWindowThreadProcessId(tray, out uint pid);
        return pid == (uint)Environment.ProcessId;
    }

    public static void GetCursor(out int x, out int y)
    {
        GetCursorPos(out POINT p);
        x = p.X;
        y = p.Y;
    }

    public static void SetCursor(int x, int y) => SetCursorPos(x, y);

    public static void PressEscape()
    {
        const byte VK_ESCAPE = 0x1B;
        const uint KEYEVENTF_KEYUP = 0x0002;
        keybd_event(VK_ESCAPE, 0, 0, UIntPtr.Zero);
        keybd_event(VK_ESCAPE, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
    }

    private static bool IsCloaked(IntPtr hwnd)
    {
        return DwmGetWindowAttribute(hwnd, 14 /* DWMWA_CLOAKED */, out int cloaked, sizeof(int)) == 0 && cloaked != 0;
    }

    private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left, Top, Right, Bottom;
    }

    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromPoint(POINT pt, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr hWnd, StringBuilder name, int max);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr hWnd, StringBuilder text, int max);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc proc, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindow(string cls, string? title);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] private static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attr, out RECT value, int size);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attr, out int value, int size);
}
