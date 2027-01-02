// Display-change handling follows RetroBar (https://github.com/dremin/RetroBar),
// RetroBar/Utilities/WindowManager.cs and ExplorerMonitor.cs, licensed under the Apache License 2.0.

using System.Runtime.InteropServices;
using System.Windows.Threading;
using ManagedShell;
using ManagedShell.AppBar;
using ManagedShell.Common.Logging;
using MultiBar.Controls;
using MultiBar.Core.Monitors;
using MultiBar.Core.Services;
using MultiBar.Core.Settings;
using MultiBar.Core.Theming;
using MultiBar.Tasks;
using MultiBar.Theming;
using Screen = System.Windows.Forms.Screen;

namespace MultiBar.Bars;

/// <summary>
/// Owns one <see cref="TaskbarWindow"/> per secondary monitor and recreates them when monitors,
/// scaling or Explorer change.
/// </summary>
public sealed class BarManager : IDisposable
{
    private readonly ShellManager _shellManager;
    private readonly AppSettings _settings;
    private readonly SettingsStore _settingsStore;
    private readonly ThemeService _themeService;
    private readonly List<TaskbarWindow> _bars = new();
    private readonly DispatcherTimer _displayChangeDebounce;
    private ShellEventsWindow? _events;
    private TrayHostController? _trayHost;
    private LaunchTracker? _launchTracker;
    private readonly MultiBar.Core.Tray.TrayPromotionSettings _trayPromotion = new();
    private readonly DispatcherTimer _trayPromotionTimer = new() { Interval = TimeSpan.FromSeconds(10) };
    private MultiBar.Core.SystemStatus.AudioService? _audio;
    private MultiBar.Core.SystemStatus.NetworkService? _network;
    private readonly ManagedShell.Common.Helpers.AppVisibilityHelper _appVisibility = new(true);
    private List<ScreenState> _screenState = new();
    private readonly DispatcherTimer _appearanceDebounce = new() { Interval = TimeSpan.FromMilliseconds(300) };
    private FileSystemWatcher? _translucentTbWatcher;
    private KeyboardHook? _keyboard;
    private AltTabSwitcher? _altTab;

    public BarManager(ShellManager shellManager, AppSettings settings, SettingsStore settingsStore, ThemeService themeService)
    {
        _shellManager = shellManager;
        _settings = settings;
        _settingsStore = settingsStore;
        _themeService = themeService;

        // Display changes arrive in bursts; handle them once things settle
        _displayChangeDebounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _displayChangeDebounce.Tick += (_, _) =>
        {
            _displayChangeDebounce.Stop();
            if (HaveDisplaysChanged())
            {
                ShellLogger.Info("BarManager: Displays changed, reopening bars");
                Reopen();
            }
        };
    }

    /// <summary>Raised after bars were recreated because monitors or Explorer changed.</summary>
    public event EventHandler? BarsReopened;

    public IReadOnlyList<TaskbarWindow> Bars => _bars;

    /// <summary>Keeps apps launched from a bar on that bar's monitor.</summary>
    public LaunchTracker? LaunchTracker => _launchTracker;

    public void SaveSettings() => _settingsStore.Save(_settings);

    public AppSettings Settings => _settings;

    /// <summary>How bars draw their background right now (see <see cref="AppSettings.BarBackground"/>).</summary>
    public BarAppearance Appearance { get; private set; } = BarAppearance.WindowsDefault;

    /// <summary>Windows' per-icon "show in taskbar" choices, shared by all bars.</summary>
    public MultiBar.Core.Tray.TrayPromotionSettings TrayPromotion => _trayPromotion;

    /// <summary>Raised when those choices may have changed.</summary>
    public event EventHandler? TrayPromotionChanged;

    /// <summary>Default playback device volume; null if Core Audio is unavailable.</summary>
    public MultiBar.Core.SystemStatus.AudioService? Audio => _audio;

    public MultiBar.Core.SystemStatus.NetworkService? Network => _network;

    /// <summary>
    /// Moves a tray icon between the bar and the "^" flyout on MultiBar's bars (dragged by the user).
    /// </summary>
    public void SetTrayIconPromoted(string key, bool promoted)
    {
        _settings.TrayIconPromotion[key] = promoted;
        SaveSettings();
        RefreshTrayPromotion();
    }

    /// <summary>Whether the Windows Start menu is open right now.</summary>
    public bool IsStartMenuOpen => _appVisibility.IsLauncherVisible();

    /// <summary>Raised on the UI thread when Start opens or closes.</summary>
    public event EventHandler<bool>? StartMenuVisibilityChanged;

    /// <summary>Positions the hidden Shell_TrayWnd; null when the tray service is unavailable.</summary>
    public TrayHostController? TrayHost => _trayHost;

    public void Open()
    {
        if (_shellManager.NotificationArea != null)
        {
            _trayHost = new TrayHostController(_shellManager.NotificationArea);
            _trayHost.MirrorExplorerTaskbar();
        }

        _launchTracker = new LaunchTracker(_shellManager.Tasks);

        try
        {
            _audio = new MultiBar.Core.SystemStatus.AudioService();
        }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or InvalidCastException)
        {
            ShellLogger.Warning($"BarManager: Volume icon unavailable: {e.Message}");
        }

        try
        {
            _network = new MultiBar.Core.SystemStatus.NetworkService();
        }
        catch (Exception e)
        {
            ShellLogger.Warning($"BarManager: Network icon unavailable: {e.Message}");
        }

        // Windows' show/hide choices for tray icons: re-read when icons appear, and now and then for changes in Settings
        _trayPromotion.Overrides = _settings.TrayIconPromotion;
        _trayPromotion.Reload();
        _trayPromotionTimer.Tick += (_, _) =>
        {
            RefreshTrayPromotion();
            RefreshAppearance();
        };
        _trayPromotionTimer.Start();
        _appearanceDebounce.Tick += (_, _) =>
        {
            _appearanceDebounce.Stop();
            RefreshAppearance();
        };
        if (_shellManager.NotificationArea != null)
        {
            _shellManager.NotificationArea.TrayIcons.CollectionChanged += (_, e) =>
            {
                if (e.NewItems != null)
                {
                    // After the collection change completes, so views aren't refreshed mid-notification
                    Dispatcher.CurrentDispatcher.BeginInvoke(RefreshTrayPromotion);
                }
            };
        }

        // IAppVisibility may call back on another thread
        Dispatcher uiDispatcher = Dispatcher.CurrentDispatcher;
        _appVisibility.LauncherVisibilityChanged += (_, e) =>
            uiDispatcher.BeginInvoke(() => StartMenuVisibilityChanged?.Invoke(this, e.Visible));

        _events = new ShellEventsWindow();
        _events.DisplaysChanged += (_, _) =>
        {
            _displayChangeDebounce.Stop();
            _displayChangeDebounce.Start();
        };
        _events.TaskbarCreated += (_, _) => Dispatcher.CurrentDispatcher.BeginInvoke(OnExplorerRestarted);
        _events.SettingChanged += (_, area) =>
        {
            if (area == "ImmersiveColorSet")
            {
                // Light/dark, accent and transparency effects
                _themeService.Apply();
                RefreshAppearance(force: true);
            }
        };

        WatchTranslucentTb();
        OpenBars();

        // The Windows key opens Start on the monitor the mouse is on, when that monitor has one of our bars
        // (on the main monitor, or with Start already open to be closed, Windows handles it as usual)
        // Alt+Tab likewise: Windows' own leaves out the windows PrimaryTaskbarFilter hides from the main taskbar
        _keyboard = new KeyboardHook(
            shouldTakeOverWin: () => BarUnderMouse() != null && !IsStartMenuOpen,
            shouldTakeOverAltTab: () => BarUnderMouse() != null);
        _keyboard.WinTapped += (_, _) => BarUnderMouse()?.ShowStartMenu();
        _keyboard.AltTab += Keyboard_AltTab;
    }

    private void Keyboard_AltTab(object? sender, AltTabAction action)
    {
        switch (action)
        {
            case AltTabAction.Next or AltTabAction.Previous:
                bool backwards = action == AltTabAction.Previous;
                if (_altTab != null)
                {
                    _altTab.Step(backwards ? -1 : 1);
                }
                else if (BarUnderMouse() is TaskbarWindow bar)
                {
                    _altTab = bar.CreateAltTabSwitcher(backwards);
                    _altTab.ItemInvoked += (_, _) => EndAltTab(activate: true);
                    _altTab.Cancelled += (_, _) => EndAltTab(activate: false);
                }

                break;
            case AltTabAction.Commit:
                EndAltTab(activate: true);
                break;
            case AltTabAction.Cancel:
                EndAltTab(activate: false);
                break;
        }
    }

    private void EndAltTab(bool activate)
    {
        _keyboard?.EndAltTab();
        if (_altTab is not AltTabSwitcher switcher)
        {
            return;
        }

        _altTab = null;
        switcher.Close();
        if (activate && switcher.SelectedWindow is { } window)
        {
            KeyboardHook.AllowActivatingWindows();
            window.BringToFront();
        }
    }

    private TaskbarWindow? BarUnderMouse()
    {
        string device = Screen.FromPoint(System.Windows.Forms.Cursor.Position).DeviceName;
        return _bars.FirstOrDefault(bar => bar.Screen.DeviceName == device);
    }

    /// <summary>
    /// Recomputes the bars' background (the setting, TranslucentTB's look) and redraws them if it changed.
    /// </summary>
    public void RefreshAppearance(bool force = false)
    {
        BarAppearance appearance = BarAppearance.Resolve(_settings.BarBackground, TranslucentTbSettings.ReadActiveAppearance);
        if (appearance == Appearance && !force)
        {
            return;
        }

        ShellLogger.Debug($"BarManager: Bar appearance {appearance}");
        Appearance = appearance;
        foreach (TaskbarWindow bar in _bars)
        {
            bar.ApplyAppearance(appearance);
        }
    }

    private void WatchTranslucentTb()
    {
        // Follow changes to TranslucentTB's settings (TranslucentTB starting or exiting is caught by the periodic refresh)
        if (TranslucentTbSettings.FindSettingsFile() is not string path)
        {
            return;
        }

        Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
        _translucentTbWatcher = new FileSystemWatcher(Path.GetDirectoryName(path)!, Path.GetFileName(path))
        {
            NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size
        };
        FileSystemEventHandler changed = (_, _) => dispatcher.BeginInvoke(() =>
        {
            // Saves come in bursts; read once they settle
            _appearanceDebounce.Stop();
            _appearanceDebounce.Start();
        });
        _translucentTbWatcher.Changed += changed;
        _translucentTbWatcher.Created += changed;
        _translucentTbWatcher.Renamed += (s, e) => changed(s, e);
        _translucentTbWatcher.EnableRaisingEvents = true;
    }

    public void Reopen()
    {
        CloseBars();
        OpenBars();
        BarsReopened?.Invoke(this, EventArgs.Empty);
    }

    private void OpenBars()
    {
        // Settings may have changed (bars reopen when they do)
        Appearance = BarAppearance.Resolve(_settings.BarBackground, TranslucentTbSettings.ReadActiveAppearance);
        ResetScreenCache();
        _screenState = CaptureScreenState();

        IReadOnlyList<MonitorDescriptor> monitors = MonitorIdentity.QueryMonitors();

        foreach (AppBarScreen screen in AppBarScreen.FromAllScreens().Where(s => !s.Primary))
        {
            MonitorDescriptor? descriptor = monitors.FirstOrDefault(m => m.GdiDeviceName == screen.DeviceName);
            string key = descriptor != null
                ? MonitorRegistry.ResolveKey(_settings, descriptor, monitors)
                : screen.DeviceName;

            MonitorSettings monitorSettings = MonitorRegistry.GetMonitorSettings(_settings, key);
            if (!monitorSettings.Enabled)
            {
                ShellLogger.Info($"BarManager: Bar disabled for {descriptor?.FriendlyName ?? screen.DeviceName}");
                continue;
            }

            ShellLogger.Info($"BarManager: Opening bar on {screen.DeviceName} ({descriptor?.FriendlyName}, key {key})");
            var bar = new TaskbarWindow(_shellManager, screen, key, monitorSettings, this);
            bar.Show();
            _bars.Add(bar);
        }

        _settingsStore.Save(_settings);
    }

    private void CloseBars()
    {
        EndAltTab(activate: false);
        foreach (TaskbarWindow bar in _bars)
        {
            bar.AllowClose = true;
            bar.Close();
        }

        _bars.Clear();
    }

    private void RefreshTrayPromotion()
    {
        _trayPromotion.Reload();
        TrayPromotionChanged?.Invoke(this, EventArgs.Empty);
    }

    private void OnExplorerRestarted()
    {
        ShellLogger.Info("BarManager: Explorer restarted (TaskbarCreated)");

        try
        {
            // New Explorer instance: re-register our AppBars with it and rebuild the task list,
            // as RetroBar's ExplorerMonitor does
            Reopen();
            _shellManager.Tasks.Dispose();
            _shellManager.Tasks.Initialize(true);
            _trayHost?.MirrorExplorerTaskbar();
        }
        catch (Exception ex)
        {
            ShellLogger.Warning($"BarManager: Error handling Explorer restart: {ex.Message}");
        }
    }

    private bool HaveDisplaysChanged()
    {
        ResetScreenCache();
        List<ScreenState> current = CaptureScreenState();
        return !current.SequenceEqual(_screenState);
    }

    private static List<ScreenState> CaptureScreenState()
    {
        return AppBarScreen.FromAllScreens()
            .Select(s => new ScreenState(s.DeviceName, s.Bounds, s.Primary, s.HMonitor, GetMonitorDpi(s.HMonitor)))
            .ToList();
    }

    internal static uint GetMonitorDpi(IntPtr hMonitor)
    {
        return GetDpiForMonitor(hMonitor, 0 /* MDT_EFFECTIVE_DPI */, out uint dpiX, out _) == 0 ? dpiX : 96;
    }

    private static void ResetScreenCache()
    {
        // WinForms caches Screen.AllScreens; clear it so we see the new layout (same approach as RetroBar)
        const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic;
        var field = typeof(Screen).GetField("screens", flags) ?? typeof(Screen).GetField("s_screens", flags);
        field?.SetValue(null, null);
    }

    public void Dispose()
    {
        _appearanceDebounce.Stop();
        _keyboard?.Dispose();
        _translucentTbWatcher?.Dispose();
        _trayPromotionTimer.Stop();
        _displayChangeDebounce.Stop();
        CloseBars();
        _events?.Dispose();
        _trayHost?.Dispose();
        _launchTracker?.Dispose();
        _audio?.Dispose();
        _network?.Dispose();
        _appVisibility.Dispose();
    }

    private sealed record ScreenState(string DeviceName, System.Drawing.Rectangle Bounds, bool Primary, IntPtr HMonitor, uint Dpi);

    [DllImport("shcore.dll")]
    private static extern int GetDpiForMonitor(IntPtr hMonitor, int dpiType, out uint dpiX, out uint dpiY);
}
