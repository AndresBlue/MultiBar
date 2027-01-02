using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using ManagedShell;
using ManagedShell.AppBar;
using MultiBar.Core.Services;
using MultiBar.Core.Settings;
using MultiBar.Core.Tasks;
using MultiBar.Core.Theming;
using MultiBar.Tasks;
using MultiBar.Theming;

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
    private bool _startWasOpen;
    private bool _openedStart;
    private bool _quickSettingsWasOpen;
    private bool _notificationCenterWasOpen;
    private bool _searchWasOpen;
    private readonly MultiBar.SystemIcons.SystemIconsViewModel _systemIcons;
    private readonly MultiBar.Controls.SlideAnimator _slides;

    public TaskbarWindow(ShellManager shellManager, AppBarScreen screen, string monitorKey, MonitorSettings monitorSettings, BarManager barManager)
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

        // Task icons are 24 DIPs (TaskList.xaml); bars are rebuilt when a monitor's DPI changes
        int iconPixels = (int)Math.Round(24 * BarManager.GetMonitorDpi(screen.HMonitor) / 96.0);
        _taskList = new TaskListViewModel(shellManager.Tasks, screen.HMonitor, monitorSettings, barManager.SaveSettings,
            barManager.LaunchTracker, iconPixels);
        TaskListControl.DataContext = _taskList;
        TaskListControl.ThumbnailsEnabled = barManager.Settings.ShowThumbnails;

        _barManager.StartMenuVisibilityChanged += BarManager_StartMenuVisibilityChanged;

        if (shellManager.NotificationArea != null)
        {
            // Apps place tray menus against the Shell_TrayWnd they find (ours), so move it here before a click
            Tray.Attach(shellManager.NotificationArea, barManager.TrayPromotion,
                () => _barManager.TrayHost?.HostOn(Handle, TimeSpan.FromSeconds(3)),
                barManager.SetTrayIconPromoted);
            _barManager.TrayPromotionChanged += BarManager_TrayPromotionChanged;
        }

        _systemIcons = new MultiBar.SystemIcons.SystemIconsViewModel(barManager.Audio, barManager.Network);
        SystemIconsButton.DataContext = _systemIcons;
        BatteryGlyph.Visibility = _systemIcons.HasBattery ? Visibility.Visible : Visibility.Collapsed;

        // Icons glide to their new place when apps open or close
        _slides = new MultiBar.Controls.SlideAnimator(RootBorder);
        LayoutUpdated += Bar_LayoutUpdated;

        _clockTimer.Tick += (_, _) => UpdateClock();
        UpdateClock();
    }

    /// <summary>Key of the monitor this bar belongs to (see MonitorIdentity).</summary>
    public string MonitorKey { get; }

    protected override void OnSourceInitialized(object sender, EventArgs e)
    {
        base.OnSourceInitialized(sender, e);
        ApplyAppearance(_barManager.Appearance);
    }

    /// <summary>
    /// Draws the bar's background: Windows 11's acrylic, or the look TranslucentTB gives the primary taskbar.
    /// </summary>
    public void ApplyAppearance(BarAppearance appearance)
    {
        if (Handle == IntPtr.Zero || PresentationSource.FromVisual(this) is not HwndSource source)
        {
            return;
        }

        BarBackdrop.EnableTransparentComposition(source);
        RootBorder.BorderThickness = new Thickness(0, appearance.ShowLine ? 1 : 0, 0, 0);

        Color? tint = appearance.TintArgb is uint argb
            ? Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb)
            : null;

        switch (appearance.Material)
        {
            case BarMaterial.WindowsDefault when BarBackdrop.TransparencyEnabled:
                // Acrylic with a heavy tint of the theme's taskbar color, like Windows 11's taskbar
                Color themeColor = ((SolidColorBrush)FindResource("TaskbarBackground")).Color;
                BarBackdrop.Acrylic(Handle, Color.FromArgb(0xD9, themeColor.R, themeColor.G, themeColor.B));
                Background = Brushes.Transparent;
                break;

            case BarMaterial.Blur:
                BarBackdrop.Blur(Handle, tint ?? Colors.Transparent);
                Background = Brushes.Transparent;
                break;

            case BarMaterial.Acrylic:
                BarBackdrop.Acrylic(Handle, tint ?? Colors.Transparent);
                Background = Brushes.Transparent;
                break;

            case BarMaterial.Clear:
                BarBackdrop.Transparent(Handle, tint ?? Colors.Transparent);
                Background = Brushes.Transparent;
                break;

            case BarMaterial.Opaque when tint != null:
                BarBackdrop.None(Handle);
                Background = new SolidColorBrush(tint.Value);
                break;

            default:
                // Solid theme color (also Windows' look when transparency effects are off)
                BarBackdrop.None(Handle);
                SetResourceReference(BackgroundProperty, "TaskbarBackground");
                break;
        }
    }

    private void Bar_LayoutUpdated(object? sender, EventArgs e)
    {
        _slides.Update(TaskListControl.ButtonContainers.Prepend(SearchButton).Prepend(StartButton));
    }

    private void UpdateClock()
    {
        DateTime now = DateTime.Now;
        TimeText.Text = now.ToString("t");
        DateText.Text = now.ToString("d");
        ClockButton.ToolTip = now.ToString("D");

        // Tick again right after the next minute starts, instead of polling every second
        _clockTimer.Interval = TimeSpan.FromSeconds(60 - now.Second) + TimeSpan.FromMilliseconds(50);
        _clockTimer.Start();
    }

    private void StartButton_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        // Clicking the bar can already close Start before Click fires, so decide here whether this click closes it
        _startWasOpen = _barManager.IsStartMenuOpen;
    }

    private void StartButton_Click(object sender, RoutedEventArgs e)
    {
        if (_startWasOpen)
        {
            // Second click closes Start, like Windows' Start button
            _startWasOpen = false;
            StartMenuLauncher.Dismiss();
            return;
        }

        ShowStartMenu();
    }

    /// <summary>Starts an Alt+Tab between the windows on this bar's monitor.</summary>
    public MultiBar.Controls.AltTabSwitcher CreateAltTabSwitcher(bool backwards) =>
        new(_taskList.Groups.SelectMany(group => group.Windows.Select(window => (window, group.Icon))),
            System.Windows.Forms.Screen.FromHandle(Handle).WorkingArea, backwards);

    /// <summary>Opens Start on this bar's monitor (its Start button, or the Windows key with the mouse here).</summary>
    public void ShowStartMenu()
    {
        // Start positions itself against the Shell_TrayWnd it finds first (ours), so put that on this bar
        _barManager.TrayHost?.HostOn(Handle, TimeSpan.FromSeconds(1.5));
        _openedStart = true;
        StartMenuLauncher.ShowStartMenu(Screen.HMonitor);
    }

    private void BarManager_TrayPromotionChanged(object? sender, EventArgs e)
    {
        Tray.RefreshPromotion();
    }

    private void BarManager_StartMenuVisibilityChanged(object? sender, bool visible)
    {
        // Highlight Start on the bar that opened it, like Windows does
        StartButton.Background = visible && _openedStart ? (System.Windows.Media.Brush)FindResource("TaskbarButtonHover") : System.Windows.Media.Brushes.Transparent;
        if (!visible)
        {
            _openedStart = false;
        }
    }

    private void ImportPinsMenuItem_Click(object sender, RoutedEventArgs e)
    {
        _taskList.ImportWindowsPins();
    }

    private void Bar_DragOver(object sender, DragEventArgs e)
    {
        // Shortcuts and programs dropped on the bar get pinned to it
        e.Effects = ShellDropReader.CanRead(e.Data) ? DragDropEffects.Link : DragDropEffects.None;
        e.Handled = true;
    }

    private void Bar_Drop(object sender, DragEventArgs e)
    {
        // Files from Explorer, or apps from the Start menu (which drags shell items, not files)
        _taskList.PinItems(ShellDropReader.ReadPins(e.Data));
    }

    private void StartButton_MouseRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        // Right-clicking Start opens the Win+X menu, as on Windows
        _barManager.TrayHost?.HostOn(Handle, TimeSpan.FromSeconds(1.5));
        ManagedShell.Common.Helpers.ShellHelper.ShowStartContextMenu();
        e.Handled = true;
    }

    private void SearchButton_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _searchWasOpen = ShellFlyouts.IsSearchOpen;
    }

    private void SearchButton_Click(object sender, RoutedEventArgs e)
    {
        if (!_searchWasOpen)
        {
            ShellFlyouts.ShowSearch(Screen.HMonitor);
        }
    }

    private void SystemIconsButton_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        // Clicking the bar closes an open panel before Click fires; remember it so the click doesn't reopen it
        _quickSettingsWasOpen = ShellFlyouts.IsQuickSettingsOpen;
    }

    private void SystemIconsButton_Click(object sender, RoutedEventArgs e)
    {
        if (!_quickSettingsWasOpen)
        {
            // Like Start, shell panels may place themselves against the Shell_TrayWnd they find (ours)
            _barManager.TrayHost?.HostOn(Handle, TimeSpan.FromSeconds(2));
            ShellFlyouts.ShowQuickSettings(Screen.HMonitor);
        }
    }

    private void SystemIconsButton_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        _systemIcons.StepVolume(e.Delta);
        e.Handled = true;
    }

    private void ClockButton_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _notificationCenterWasOpen = ShellFlyouts.IsNotificationCenterOpen;
    }

    private void ClockButton_Click(object sender, RoutedEventArgs e)
    {
        if (!_notificationCenterWasOpen)
        {
            _barManager.TrayHost?.HostOn(Handle, TimeSpan.FromSeconds(2));
            ShellFlyouts.ShowNotificationCenter(Screen.HMonitor);
        }
    }

    private void ShowDesktopButton_Click(object sender, RoutedEventArgs e)
    {
        _taskList.ToggleShowDesktop();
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
        ((App)Application.Current).RequestExit();
    }

    protected override void CustomClosing()
    {
        LayoutUpdated -= Bar_LayoutUpdated;
        TaskListControl.CloseThumbnails();
        _systemIcons.Dispose();
        _barManager.TrayPromotionChanged -= BarManager_TrayPromotionChanged;
        Tray.Detach();
        _barManager.StartMenuVisibilityChanged -= BarManager_StartMenuVisibilityChanged;
        _clockTimer.Stop();
        _taskList.Dispose();
    }

    [DllImport("user32.dll")]
    private static extern uint GetDpiForSystem();
}
