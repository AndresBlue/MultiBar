using System.Windows;
using System.Windows.Threading;
using ManagedShell;
using ManagedShell.Common.Logging;
using MultiBar.Bars;
using MultiBar.Core.Diagnostics;
using MultiBar.Core.Services;
using MultiBar.Core.Settings;
using MultiBar.Core.Tasks;
using MultiBar.Settings;
using MultiBar.Theming;

namespace MultiBar;

public partial class App : Application
{
    private const string InstanceMutexName = @"Local\MultiBar.SingleInstance";
    private const string ExitEventName = @"Local\MultiBar.Exit";

    private Mutex? _instanceMutex;
    private bool _ownsInstanceMutex;
    private ShellManager? _shellManager;
    private BarManager? _barManager;
    private ThemeService? _themeService;
    private AppGroupCategoryProvider? _categoryProvider;
    private PrimaryTaskbarFilter? _primaryTaskbarFilter;
    private SettingsWindow? _settingsWindow;
    private bool _restoreNativeTaskbarsOnExit;
    private readonly SettingsStore _settingsStore = SettingsStore.CreateDefault();
    private AppSettings _settings = new();

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _instanceMutex = new Mutex(true, InstanceMutexName, out _ownsInstanceMutex);
        if (!_ownsInstanceMutex)
        {
            // "MultiBar.exe --exit" asks the running instance to close cleanly
            if (e.Args.Contains("--exit") && EventWaitHandle.TryOpenExisting(ExitEventName, out EventWaitHandle? exitEvent))
            {
                exitEvent.Set();
                exitEvent.Dispose();
            }

            Shutdown();
            return;
        }

        if (e.Args.Contains("--exit"))
        {
            // Nothing running to close
            Shutdown();
            return;
        }

        ListenForExitRequest();

        AppLogging.Start(debug: e.Args.Contains("--debug"));
        if (e.Args.Contains("--debug"))
        {
            ListenForDebugCommands();
        }
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            ShellLogger.Error($"App: Fatal unhandled exception (terminating: {args.IsTerminating})", args.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            ShellLogger.Error("App: Unobserved task exception", args.Exception);
            args.SetObserved();
        };
        _settings = _settingsStore.Load();

        if (e.Args.Contains("--restore"))
        {
            RestoreNativeTaskbars();
            Shutdown();
            return;
        }

        EnsureNativeSecondaryTaskbarsOff();

        _themeService = new ThemeService(Resources);
        _themeService.Apply();

        ShellConfig config = ShellManager.DefaultShellConfig;
        config.CoexistWithExplorer = true;
        config.AutoStartTasksService = false;
        _shellManager = new ShellManager(config);

        if (_settings.PrimaryTaskbarShowsOnlyPrimaryWindows)
        {
            _primaryTaskbarFilter = new PrimaryTaskbarFilter(_shellManager.Tasks, _shellManager.TasksService,
                Path.Combine(SettingsStore.DefaultDirectory, "hidden-from-explorer.txt"));

            // Before tasks start, so windows other tools left hidden are listed
            _primaryTaskbarFilter.AdoptStaleDeletedWindows();
        }

        // Start tasks with our grouping so every window gets its app category from the start
        _categoryProvider = new AppGroupCategoryProvider();
        _shellManager.Tasks.Initialize(_categoryProvider, true);
        _primaryTaskbarFilter?.Start();

        _barManager = new BarManager(_shellManager, _settings, _settingsStore, _themeService);
        _barManager.BarsReopened += (_, _) => _primaryTaskbarFilter?.ReevaluateAll();
        _barManager.Open();

        // Off the UI thread: it owns the hidden tray window, so it must not block on other processes' windows
        Task.Run(ShellFlyouts.ReturnParkedPanelsToPrimary);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        ShellLogger.Info("MultiBar exiting");

        try
        {
            _barManager?.Dispose();
            _primaryTaskbarFilter?.Dispose();
            _shellManager?.AppBarManager.SignalGracefulShutdown();
            _shellManager?.Dispose();
            _settingsStore.Save(_settings);

            if (_restoreNativeTaskbarsOnExit)
            {
                ApplyNativeTaskbarRestore();
            }
        }
        catch (Exception ex)
        {
            ShellLogger.Error("App: Error during shutdown", ex);
        }

        AppLogging.Stop();
        if (_ownsInstanceMutex)
        {
            _instanceMutex?.ReleaseMutex();
        }

        _instanceMutex?.Dispose();
        base.OnExit(e);
    }

    /// <summary>
    /// MultiBar replaces Explorer's secondary taskbars, so Windows' "Show my taskbar on all displays" must be off.
    /// Explorer only applies that setting after a restart (see docs/SPIKES.md, spike 1).
    /// </summary>
    private void EnsureNativeSecondaryTaskbarsOff()
    {
        if (NativeTaskbarController.IsMultiMonitorTaskbarEnabled() != true)
        {
            return;
        }

        MessageBoxResult answer = MessageBox.Show(
            "MultiBar reemplaza las barras de tareas de los monitores secundarios.\n\n" +
            "Para eso hay que desactivar \"Mostrar mi barra de tareas en todas las pantallas\" y reiniciar el Explorador de Windows " +
            "(las ventanas del Explorador de archivos abiertas se cerrarán).\n\n¿Continuar?",
            "MultiBar", MessageBoxButton.YesNo, MessageBoxImage.Question);

        if (answer != MessageBoxResult.Yes)
        {
            ShellLogger.Warning("App: Native secondary taskbars left on at the user's request; bars will overlap");
            return;
        }

        _settings.OriginalMultiMonitorTaskbar ??= true;
        _settingsStore.Save(_settings);

        NativeTaskbarController.SetMultiMonitorTaskbarEnabled(false);
        ExplorerProcess.Restart();
    }

    /// <summary>
    /// Saves settings changed in the settings window and applies them.
    /// </summary>
    public void ApplySettings()
    {
        _settingsStore.Save(_settings);

        if (_shellManager != null)
        {
            if (_settings.PrimaryTaskbarShowsOnlyPrimaryWindows && _primaryTaskbarFilter == null)
            {
                _primaryTaskbarFilter = new PrimaryTaskbarFilter(_shellManager.Tasks, _shellManager.TasksService,
                    Path.Combine(SettingsStore.DefaultDirectory, "hidden-from-explorer.txt"));
                _primaryTaskbarFilter.Start();
            }
            else if (!_settings.PrimaryTaskbarShowsOnlyPrimaryWindows && _primaryTaskbarFilter != null)
            {
                _primaryTaskbarFilter.Dispose();
                _primaryTaskbarFilter = null;
            }
        }

        _barManager?.Reopen();
    }

    public void ShowSettings()
    {
        if (_settingsWindow != null)
        {
            _settingsWindow.Activate();
            return;
        }

        _settingsWindow = new SettingsWindow(_settings);
        _settingsWindow.Closed += (_, _) => _settingsWindow = null;
        _settingsWindow.Show();
    }

    /// <summary>
    /// Turns Windows' own secondary taskbars back on after MultiBar has closed its bars.
    /// </summary>
    public void RestoreNativeTaskbarsAndExit()
    {
        if (!ConfirmRestoreNativeTaskbars())
        {
            return;
        }

        _restoreNativeTaskbarsOnExit = true;
        Shutdown();
    }

    private void RestoreNativeTaskbars()
    {
        if (ConfirmRestoreNativeTaskbars())
        {
            ApplyNativeTaskbarRestore();
        }
    }

    private bool ConfirmRestoreNativeTaskbars()
    {
        if (_settings.OriginalMultiMonitorTaskbar != true)
        {
            MessageBox.Show("MultiBar no cambió la opción \"Mostrar mi barra de tareas en todas las pantallas\"; no hay nada que restaurar.",
                "MultiBar", MessageBoxButton.OK, MessageBoxImage.Information);
            return false;
        }

        return MessageBox.Show(
            "Se volverán a activar las barras de tareas nativas en los monitores secundarios y se reiniciará el Explorador de Windows. ¿Continuar?",
            "MultiBar", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;
    }

    private void ApplyNativeTaskbarRestore()
    {
        NativeTaskbarController.SetMultiMonitorTaskbarEnabled(true);
        _settings.OriginalMultiMonitorTaskbar = null;
        _settingsStore.Save(_settings);
        ExplorerProcess.Restart();
    }

    private void ListenForExitRequest()
    {
        var exitEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ExitEventName);
        ThreadPool.RegisterWaitForSingleObject(exitEvent, (_, _) =>
        {
            ShellLogger.Info("App: Exit requested by another process");
            Dispatcher.BeginInvoke(Shutdown);
        }, null, Timeout.Infinite, executeOnlyOnce: true);
    }

    /// <summary>
    /// Development aid: setting the "Local\MultiBar.Debug.Thumbnails" event toggles window previews on each bar,
    /// so they can be checked without moving the mouse.
    /// </summary>
    private void ListenForDebugCommands()
    {
        var thumbnailsEvent = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\MultiBar.Debug.Thumbnails");
        ThreadPool.RegisterWaitForSingleObject(thumbnailsEvent, (_, _) => Dispatcher.BeginInvoke(() =>
        {
            foreach (TaskbarWindow bar in _barManager?.Bars ?? [])
            {
                bar.TaskListControl.DebugToggleThumbnails();
            }
        }), null, Timeout.Infinite, executeOnlyOnce: false);
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        // A taskbar shouldn't disappear because one handler failed; log and keep running
        ShellLogger.Error("App: Unhandled exception", e.Exception);
        e.Handled = true;
    }
}
