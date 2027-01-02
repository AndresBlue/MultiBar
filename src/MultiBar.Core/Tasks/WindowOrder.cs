using System.Runtime.InteropServices;

namespace MultiBar.Core.Tasks;

/// <summary>Most recently used order of windows, which Windows keeps as their Z order.</summary>
public static class WindowOrder
{
    private const uint GA_ROOTOWNER = 3;

    /// <summary>All top-level windows, front to back.</summary>
    public static List<IntPtr> TopLevelWindows()
    {
        var handles = new List<IntPtr>();
        EnumWindows((hwnd, _) =>
        {
            handles.Add(hwnd);
            return true;
        }, IntPtr.Zero);
        return handles;
    }

    /// <summary>The active window, or the one it belongs to when it is a dialog.</summary>
    public static IntPtr ActiveWindow() => GetAncestor(GetForegroundWindow(), GA_ROOTOWNER);

    /// <summary>
    /// What the first Alt+Tab selects: the window after the active one, or the front one when the active
    /// window isn't in the list (it is on another monitor).
    /// </summary>
    public static int FirstSelection(IReadOnlyList<IntPtr> windows, IntPtr active, bool backwards)
    {
        if (windows.Count == 0)
        {
            return -1;
        }

        int start = windows.ToList().IndexOf(active);
        return backwards ? Step(Math.Max(start, 0), -1, windows.Count) : Step(start, 1, windows.Count);
    }

    /// <summary>Moves <paramref name="index"/> by <paramref name="step"/>, wrapping around.</summary>
    public static int Step(int index, int step, int count) => ((index + step) % count + count) % count;

    private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);

    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc proc, IntPtr lParam);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr hWnd, uint flags);
}
