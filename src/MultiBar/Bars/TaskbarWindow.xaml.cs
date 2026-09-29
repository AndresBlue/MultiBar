using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using ManagedShell;
using ManagedShell.AppBar;
using MultiBar.Core.Services;
using MultiBar.Tasks;

namespace MultiBar.Bars;

/// <summary>
/// A Windows 11-style taskbar for one secondary monitor, registered with Explorer as an AppBar.
/// </summary>
public partial class TaskbarWindow : AppBarWindow
{
    /// <summary>Windows 11 taskbar height in DIPs.</summary>
    public const double BarHeight = 48;

    private readonly ShellManager _shellManager;
    private readonly BarManager _barManager;
    private readonly DispatcherTimer _clockTimer = new();
    private readonly TaskListViewModel _taskList;

    public TaskbarWindow(ShellManager shellManager, AppBarScreen screen, string monitorKey, BarManager barManager)
        : base(shellManager.AppBarManager, shellManager.ExplorerHelper, shellManager.FullScreenHelper,
            screen, AppBarEdge.Bottom, AppBarMode.Normal, BarHeight)
    {
        _shellManager = shellManager;
        _barManager = barManager;
        MonitorKey = monitorKey;

        InitializeComponent();

        // Create the HWND on its own monitor, so it starts with that monitor's DPI
        // (on Windows 11, tool windows don't reliably get WM_DPICHANGED later)
        double systemScale = GetDpiForSystem() / 96.0;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = screen.Bounds.Left / systemScale;
        Top = (screen.Bounds.Bottom - BarHeight * systemScale) / systemScale;
        Width = screen.Bounds.Width / systemScale;
        Height = BarHeight;

        _taskList = new TaskListViewModel(shellManager.Tasks, screen.HMonitor);
        TaskListControl.DataContext = _taskList;

        _clockTimer.Tick += (_, _) => UpdateClock();
        UpdateClock();
    }

    /// <summary>Key of the monitor this bar belongs to (see MonitorIdentity).</summary>
    public string MonitorKey { get; }

    private void UpdateClock()
    {
        DateTime now = DateTime.Now;
        TimeText.Text = now.ToString("t");
        DateText.Text = now.ToString("d");

        // Tick again right after the next minute starts, instead of polling every second
        _clockTimer.Interval = TimeSpan.FromSeconds(60 - now.Second) + TimeSpan.FromMilliseconds(50);
        _clockTimer.Start();
    }

    private void StartButton_Click(object sender, RoutedEventArgs e)
    {
        // Start positions itself against the Shell_TrayWnd it finds first (ours), so put that on this bar
        _barManager.TrayHost?.HostOn(Handle, TimeSpan.FromSeconds(1.5));
        StartMenuLauncher.ShowStartMenu(Screen.HMonitor);
    }

    private void TaskManagerMenuItem_Click(object sender, RoutedEventArgs e)
    {
        Process.Start(new ProcessStartInfo("taskmgr.exe") { UseShellExecute = true });
    }

    private void SettingsMenuItem_Click(object sender, RoutedEventArgs e)
    {
        ((App)Application.Current).ShowSettings();
    }

    private void ExitMenuItem_Click(object sender, RoutedEventArgs e)
    {
        Application.Current.Shutdown();
    }

    protected override void CustomClosing()
    {
        _clockTimer.Stop();
        _taskList.Dispose();
    }

    [DllImport("user32.dll")]
    private static extern uint GetDpiForSystem();
}
