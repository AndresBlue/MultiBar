using System.Collections.Specialized;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows.Data;
using ManagedShell.Common.Logging;
using ManagedShell.WindowsTasks;

namespace MultiBar.Core.Tasks;

/// <summary>
/// With "Show my taskbar on all displays" off, Explorer's primary taskbar lists windows from every monitor.
/// This removes windows on other monitors from it (ITaskbarList::DeleteTab, as DisplayFusion does) and puts
/// them back when they return, so each taskbar only shows its own monitor.
/// </summary>
public sealed class PrimaryTaskbarFilter : IDisposable
{
    private const string DeletedProp = "ITaskList_Deleted";

    private readonly ManagedShell.WindowsTasks.Tasks _tasks;
    private readonly TasksService _tasksService;
    private readonly string _stateFile;
    private readonly HashSet<IntPtr> _deleted = new();
    private ICollectionView? _windows;
    private ITaskbarList? _taskbarList;

    // Apps (and Explorer events) can put a hidden window back on Explorer's taskbar; re-check periodically
    private readonly System.Windows.Threading.DispatcherTimer _verifyTimer = new() { Interval = TimeSpan.FromSeconds(3) };

    public PrimaryTaskbarFilter(ManagedShell.WindowsTasks.Tasks tasks, TasksService tasksService, string stateFile)
    {
        _tasks = tasks;
        _tasksService = tasksService;
        _stateFile = stateFile;
    }

    /// <summary>
    /// Takes over windows that another taskbar tool (such as DisplayFusion) removed from Explorer's taskbar
    /// and never put back; otherwise they would show on no taskbar at all. Call before the tasks service starts,
    /// so it picks them up.
    /// </summary>
    public void AdoptStaleDeletedWindows()
    {
        EnumWindows((hwnd, _) =>
        {
            if (IsWindowVisible(hwnd) && GetProp(hwnd, DeletedProp) != IntPtr.Zero && IsTaskbarEligible(hwnd))
            {
                _deleted.Add(hwnd);
                _tasksService.HostDeletedWindows.Add(hwnd);
                ShellLogger.Info($"PrimaryTaskbarFilter: Adopted window {hwnd} left hidden from Explorer's taskbar by another app");
            }

            return true;
        }, IntPtr.Zero);
    }

    public void Start()
    {
        _taskbarList = (ITaskbarList)new CTaskbarList();
        _taskbarList.HrInit();

        // A previous run may have crashed with windows still hidden from Explorer's taskbar
        RestoreFromStateFile();

        _windows = _tasks.CreateGroupedWindowsCollection();
        _windows.CollectionChanged += Windows_CollectionChanged;
        _tasksService.MonitorChanged += TasksService_MonitorChanged;
        _tasksService.TaskbandRequest += TasksService_TaskbandRequest;
        _verifyTimer.Tick += (_, _) => ReevaluateAll();
        _verifyTimer.Start();

        ReevaluateAll();
    }

    /// <summary>
    /// Re-checks every window, e.g. after the primary monitor changed.
    /// </summary>
    public void ReevaluateAll()
    {
        if (_windows == null)
        {
            return;
        }

        bool changed = false;
        foreach (ApplicationWindow window in _windows.Cast<ApplicationWindow>().ToList())
        {
            changed |= Evaluate(window);
        }

        if (changed)
        {
            SaveState();
        }
    }

    private void Windows_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.NewItems != null)
        {
            foreach (ApplicationWindow window in e.NewItems.OfType<ApplicationWindow>())
            {
                Evaluate(window);
            }
        }

        if (e.Action == NotifyCollectionChangedAction.Reset)
        {
            ReevaluateAll();
            return;
        }

        // Forget windows that no longer exist; hidden-but-alive ones are re-evaluated when they reappear
        _deleted.RemoveWhere(hwnd => !IsWindow(hwnd));
        _tasksService.HostDeletedWindows.RemoveWhere(hwnd => !IsWindow(hwnd));
        SaveState();
    }

    private void TasksService_MonitorChanged(object? sender, WindowEventArgs e)
    {
        if (Evaluate(e.Window))
        {
            SaveState();
        }
    }

    private void TasksService_TaskbandRequest(object? sender, TaskbandRequestEventArgs e)
    {
        // Some apps (Chromium, Electron...) call ITaskbarList::AddTab on their own windows now and then, which
        // would put a window on another monitor back on Explorer's taskbar
        if (e.Code == ManagedShell.Interop.NativeMethods.HSHELL.WINDOWCREATED && _deleted.Contains(e.Handle) && !IsOnPrimary(e.Handle))
        {
            e.Cancel = true;

            // AddTab already cleared the property in the app's process; restore it
            SetProp(e.Handle, DeletedProp, new IntPtr(1));
            ShellLogger.Debug($"PrimaryTaskbarFilter: Blocked AddTab for window {e.Handle} on a secondary monitor");
        }
    }

    private static bool IsOnPrimary(IntPtr hwnd) =>
        MonitorFromWindow(hwnd, 2 /* MONITOR_DEFAULTTONEAREST */) == MonitorFromPoint(default, MONITOR_DEFAULTTOPRIMARY);

    /// <summary>
    /// Hides or shows a window on Explorer's taskbar depending on its monitor. Returns true if the set of hidden
    /// windows changed.
    /// </summary>
    private bool Evaluate(ApplicationWindow window)
    {
        if (_taskbarList == null)
        {
            return false;
        }

        IntPtr hwnd = window.Handle;
        bool onPrimary = window.HMonitor == MonitorFromPoint(default, MONITOR_DEFAULTTOPRIMARY);

        try
        {
            if (!onPrimary && !_deleted.Contains(hwnd))
            {
                // Mark it as ours first so our own bars keep showing it despite ITaskList_Deleted
                _tasksService.HostDeletedWindows.Add(hwnd);
                _deleted.Add(hwnd);
                _taskbarList.DeleteTab(hwnd);
                ShellLogger.Debug($"PrimaryTaskbarFilter: Removed {window.Title} from Explorer's taskbar");
                return true;
            }

            if (!onPrimary && GetProp(hwnd, DeletedProp) == IntPtr.Zero)
            {
                // Something put it back on Explorer's taskbar
                _taskbarList.DeleteTab(hwnd);
                ShellLogger.Debug($"PrimaryTaskbarFilter: Hid {window.Title} from Explorer's taskbar again");
                return false;
            }

            if (onPrimary && _deleted.Contains(hwnd))
            {
                // Forget it first, so our own AddTab isn't blocked as if an app had sent it
                _deleted.Remove(hwnd);
                _tasksService.HostDeletedWindows.Remove(hwnd);
                _taskbarList.AddTab(hwnd);
                ShellLogger.Debug($"PrimaryTaskbarFilter: Returned {window.Title} to Explorer's taskbar");
                return true;
            }
        }
        catch (COMException ex)
        {
            ShellLogger.Warning($"PrimaryTaskbarFilter: ITaskbarList call failed for {window.Title}: {ex.Message}");
        }

        return false;
    }

    private void RestoreFromStateFile()
    {
        if (!File.Exists(_stateFile) || _taskbarList == null)
        {
            return;
        }

        foreach (string line in File.ReadAllLines(_stateFile))
        {
            // Only touch windows that still carry the property, in case the handle was reused
            if (long.TryParse(line, out long value) && value != 0)
            {
                var hwnd = new IntPtr(value);
                if (IsWindow(hwnd) && GetProp(hwnd, DeletedProp) != IntPtr.Zero)
                {
                    _taskbarList.AddTab(hwnd);
                }
            }
        }

        File.Delete(_stateFile);
    }

    private void SaveState()
    {
        try
        {
            if (_deleted.Count == 0)
            {
                File.Delete(_stateFile);
                return;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(_stateFile)!);
            File.WriteAllLines(_stateFile, _deleted.Select(h => h.ToInt64().ToString()));
        }
        catch (IOException ex)
        {
            ShellLogger.Warning($"PrimaryTaskbarFilter: Unable to save state: {ex.Message}");
        }
    }

    /// <summary>
    /// Puts every window back on Explorer's taskbar.
    /// </summary>
    public void Dispose()
    {
        _tasksService.MonitorChanged -= TasksService_MonitorChanged;
        _tasksService.TaskbandRequest -= TasksService_TaskbandRequest;
        _verifyTimer.Stop();
        if (_windows != null)
        {
            _windows.CollectionChanged -= Windows_CollectionChanged;
            (_windows as ListCollectionView)?.DetachFromSourceCollection();
        }

        foreach (IntPtr hwnd in _deleted.Where(IsWindow))
        {
            try
            {
                _taskbarList?.AddTab(hwnd);
            }
            catch (COMException ex)
            {
                ShellLogger.Warning($"PrimaryTaskbarFilter: Unable to restore window {hwnd}: {ex.Message}");
            }

            _tasksService.HostDeletedWindows.Remove(hwnd);
        }

        _deleted.Clear();
        SaveState();

        if (_taskbarList != null)
        {
            Marshal.ReleaseComObject(_taskbarList);
            _taskbarList = null;
        }
    }

    // Same rules as ApplicationWindow.CanAddToTaskbar, minus the ITaskList_Deleted check
    private static bool IsTaskbarEligible(IntPtr hwnd)
    {
        const long WS_EX_TOOLWINDOW = 0x80, WS_EX_APPWINDOW = 0x40000, WS_EX_NOACTIVATE = 0x8000000;
        long exStyle = GetWindowLongPtr(hwnd, -20 /* GWL_EXSTYLE */).ToInt64();
        bool isAppWindow = (exStyle & WS_EX_APPWINDOW) != 0;

        if ((exStyle & WS_EX_TOOLWINDOW) != 0 ||
            (GetWindow(hwnd, 4 /* GW_OWNER */) != IntPtr.Zero && !isAppWindow) ||
            ((exStyle & WS_EX_NOACTIVATE) != 0 && !isAppWindow))
        {
            return false;
        }

        return DwmGetWindowAttribute(hwnd, 14 /* DWMWA_CLOAKED */, out int cloaked, sizeof(int)) != 0 || cloaked == 0;
    }

    private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);

    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc proc, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int index);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr hWnd, uint cmd);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attr, out int value, int size);

    private const uint MONITOR_DEFAULTTOPRIMARY = 1;

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll")] private static extern IntPtr MonitorFromPoint(POINT pt, uint flags);
    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool SetProp(IntPtr hWnd, string name, IntPtr data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetProp(IntPtr hWnd, string name);

    [ComImport]
    [Guid("56FDF344-FD6D-11d0-958A-006097C9A090")]
    [ClassInterface(ClassInterfaceType.None)]
    private class CTaskbarList
    {
    }

    [ComImport]
    [Guid("56FDF342-FD6D-11d0-958A-006097C9A090")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ITaskbarList
    {
        void HrInit();
        void AddTab(IntPtr hwnd);
        void DeleteTab(IntPtr hwnd);
        void ActivateTab(IntPtr hwnd);
        void SetActiveAlt(IntPtr hwnd);
    }
}
