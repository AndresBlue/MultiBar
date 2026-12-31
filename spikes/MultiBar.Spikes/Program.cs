using System.Diagnostics;
using System.Windows.Forms;
using System.Windows.Threading;
using ManagedShell;
using ManagedShell.Common.Helpers;
using ManagedShell.Common.Logging;
using ManagedShell.Common.Logging.Observers;
using ManagedShell.WindowsTasks;
using ManagedShell.WindowsTray;
using MultiBar.Core.Monitors;
using MultiBar.Core.Services;
namespace MultiBar.Spikes
{
    // Each command checks one assumption about undocumented Windows behavior on this machine (results: docs/windows-internals.md).
    internal static class Spikes
    {
        [STAThread]
        public static int Main(string[] args)
        {
            string command = args.Length > 0 ? args[0].ToLowerInvariant() : "help";
            try
            {
                switch (command)
                {
                    case "monitors": Monitors(); break;
                    case "mmtaskbar": MultiMonitorTaskbar(args.Contains("--toggle")); break;
                    case "start": StartMenu(); break;
                    case "flyouts": Flyouts(); break;
                    case "flyouts2": FlyoutAlternatives(); break;
                    case "windows": Console.WriteLine(string.Join(Environment.NewLine, WindowProbe.ListTopLevelWindows())); break;
                    case "searchtimeline":
                        {
                            IntPtr host = IntPtr.Zero;
                            foreach (var p in System.Diagnostics.Process.GetProcessesByName("SearchHost"))
                            {
                                Console.WriteLine($"SearchHost pid {p.Id}");
                            }

                            var sw = System.Diagnostics.Stopwatch.StartNew();
                            ShellHelper.ShowStartSearchMenu();
                            string last = "";
                            while (sw.ElapsedMilliseconds < 3000)
                            {
                                string state = WindowProbe.DescribeSearchHostWindows() + " FG=" + WindowProbe.Describe(WindowProbe.Foreground).Split(" title=")[0];
                                if (state != last)
                                {
                                    Console.WriteLine($"t={sw.ElapsedMilliseconds}ms {state}");
                                    last = state;
                                }

                                Thread.Sleep(5);
                            }

                            WindowProbe.PressEscape();
                        }

                        break;
                    case "search":
                        {
                            Screen secondary = Screen.AllScreens.First(s => !s.Primary);
                            IntPtr target = WindowProbe.MonitorFromScreen(secondary);
                            Console.WriteLine($"Win+S alone:");
                            ShellHelper.ShowStartSearchMenu();
                            Thread.Sleep(1200);
                            Console.WriteLine($"  fg: {WindowProbe.Describe(WindowProbe.Foreground)}");
                            WindowProbe.PressEscape();
                            Thread.Sleep(900);

                            Console.WriteLine($"ConnectToMonitor(secondary) + Win+S:");
                            Console.WriteLine($"  connected={StartMenuLauncher.ConnectToMonitor(target)}");
                            ShellHelper.ShowStartSearchMenu();
                            Thread.Sleep(1200);
                            IntPtr fg = WindowProbe.Foreground;
                            Console.WriteLine($"  fg: {WindowProbe.Describe(fg)}");
                            WindowProbe.TryMoveForeground(secondary.Bounds.Left);
                            WindowProbe.PressEscape();
                        }

                        break;
                    case "qsprepos":
                        QuickSettingsPreposition();
                        break;
                    case "panels":
                        PanelsOnSecondary();
                        break;
                    case "resolverdebug":
                        {
                            Type? t = Type.GetTypeFromCLSID(new Guid("660b90c8-73a9-4b58-8cae-355b7f55341b"));
                            object? o = t == null ? null : Activator.CreateInstance(t);
                            Console.WriteLine($"type={t} obj={o}");
                            IntPtr unk = System.Runtime.InteropServices.Marshal.GetIUnknownForObject(o!);
                            foreach (string iid in new[] { "de25675a-72de-44b4-9373-05170450c140", "46a6eeff-908e-4dc6-92a6-64be9177b41c" })
                            {
                                Guid g = new(iid);
                                int hr = System.Runtime.InteropServices.Marshal.QueryInterface(unk, in g, out IntPtr ppv);
                                Console.WriteLine($"QI {iid}: hr=0x{hr:X8}");
                                if (ppv != IntPtr.Zero) System.Runtime.InteropServices.Marshal.Release(ppv);
                            }
                        }

                        break;
                    case "appids":
                        foreach (IntPtr hwnd in WindowProbe.VisibleTitledWindows())
                        {
                            Console.WriteLine($"{WindowProbe.Describe(hwnd)}");
                            Console.WriteLine($"  resolver={MultiBar.Core.Tasks.ApplicationResolver.GetAppIdForWindow(hwnd)} key={MultiBar.Core.Tasks.AppIdentity.GetWindowGroupKey(hwnd, null, null)}");
                        }

                        break;
                    case "pins":
                        foreach (var pin in MultiBar.Core.Tasks.PinResolver.ReadWindowsTaskbarPins())
                        {
                            Console.WriteLine($"{pin.DisplayName}: {MultiBar.Core.Tasks.PinResolver.GetGroupKey(pin)}");
                        }

                        break;
                    case "trayuia": Console.WriteLine(string.Join(Environment.NewLine, ExplorerTrayProbe.ListIcons())); break;
                    case "shell": Shell(args.Length > 1 && int.TryParse(args[1], out int s) ? s : 20); break;
                    default:
                        Console.WriteLine("Usage: MultiBar.Spikes <monitors|mmtaskbar [--toggle]|start|flyouts|trayuia|shell [seconds]>");
                        return 1;
                }
            }
            catch (Exception e)
            {
                Console.WriteLine($"FAILED: {e}");
                return 2;
            }

            return 0;
        }

        // Spike 3 prerequisite / Phase 3: stable monitor identifiers
        private static void Monitors()
        {
            foreach (MonitorDescriptor m in MonitorIdentity.QueryMonitors())
            {
                Console.WriteLine($"{m.GdiDeviceName} primary={m.IsPrimary} bounds={m.Bounds}");
                Console.WriteLine($"  name='{m.FriendlyName}' hw='{m.HardwareId}'");
                Console.WriteLine($"  key={m.Key}");
            }
        }

        // Spike 1: does MMTaskbarEnabled + WM_SETTINGCHANGE "TraySettings" apply without restarting Explorer?
        private static void MultiMonitorTaskbar(bool toggle)
        {
            bool? original = NativeTaskbarController.IsMultiMonitorTaskbarEnabled();
            Console.WriteLine($"MMTaskbarEnabled={original?.ToString() ?? "(unset)"} secondaryTaskbars={NativeTaskbarController.CountSecondaryTaskbars()}");

            if (!toggle)
            {
                return;
            }

            bool start = original ?? false;
            try
            {
                Console.WriteLine($"Setting MMTaskbarEnabled={!start} and broadcasting TraySettings...");
                NativeTaskbarController.SetMultiMonitorTaskbarEnabled(!start);
                ReportSecondaryCountChange(expectPresent: !start);
            }
            finally
            {
                Console.WriteLine($"Restoring MMTaskbarEnabled={start}...");
                NativeTaskbarController.SetMultiMonitorTaskbarEnabled(start);
                ReportSecondaryCountChange(expectPresent: start);
            }
        }

        private static void ReportSecondaryCountChange(bool expectPresent)
        {
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < 5000)
            {
                int count = NativeTaskbarController.CountSecondaryTaskbars();
                if ((count > 0) == expectPresent)
                {
                    Console.WriteLine($"  -> applied live after {sw.ElapsedMilliseconds} ms (secondaryTaskbars={count})");
                    return;
                }

                Thread.Sleep(100);
            }

            Console.WriteLine($"  -> NOT applied within 5 s (secondaryTaskbars={NativeTaskbarController.CountSecondaryTaskbars()})");
        }

        // Spike 2: does IImmersiveLauncher.ConnectToMonitor open Start on the requested monitor on 24H2?
        private static void StartMenu()
        {
            using var visibility = new AppVisibilityHelper(false);

            foreach (Screen screen in Screen.AllScreens)
            {
                IntPtr hMonitor = WindowProbe.MonitorFromScreen(screen);
                Console.WriteLine($"Requesting Start on {screen.DeviceName} (primary={screen.Primary})...");
                bool viaLauncher = StartMenuLauncher.ShowStartMenu(hMonitor);

                var sw = Stopwatch.StartNew();
                while (!visibility.IsLauncherVisible() && sw.ElapsedMilliseconds < 2000)
                {
                    Thread.Sleep(50);
                }

                Thread.Sleep(400);
                Console.WriteLine($"  viaLauncher={viaLauncher} visible={visibility.IsLauncherVisible()} after {sw.ElapsedMilliseconds} ms");
                Console.WriteLine($"  foreground: {WindowProbe.Describe(WindowProbe.Foreground)}");
                foreach (string w in WindowProbe.DescribeShellHostWindows())
                {
                    Console.WriteLine($"  shell window: {w}");
                }

                StartMenuLauncher.Dismiss();
                Thread.Sleep(800);
            }
        }

        // Spike 5: which monitor do Quick Settings / Notification Center open on when a third-party app triggers them?
        private static void Flyouts()
        {
            var triggers = new (string name, Action action)[]
            {
                ("Win+A", ShellHelper.ShowActionCenter),
                ("Win+N", ShellHelper.ShowNotificationCenter),
                ("ms-actioncenter:", () => OpenUri("ms-actioncenter:")),
                ("ms-actioncenter:controlcenter/true", () => OpenUri("ms-actioncenter:controlcenter/true")),
            };

            WindowProbe.GetCursor(out int cx, out int cy);
            try
            {
                foreach (Screen cursorScreen in Screen.AllScreens)
                {
                    var center = new System.Drawing.Point(
                        cursorScreen.Bounds.Left + cursorScreen.Bounds.Width / 2,
                        cursorScreen.Bounds.Top + cursorScreen.Bounds.Height / 2);

                    foreach (var (name, action) in triggers)
                    {
                        WindowProbe.SetCursor(center.X, center.Y);
                        Console.WriteLine($"{name} with cursor on {cursorScreen.DeviceName}:");
                        action();
                        Thread.Sleep(1500);
                        Console.WriteLine($"  foreground: {WindowProbe.Describe(WindowProbe.Foreground)}");
                        foreach (string w in WindowProbe.DescribeShellHostWindows())
                        {
                            Console.WriteLine($"  shell window: {w}");
                        }

                        WindowProbe.PressEscape();
                        Thread.Sleep(900);
                    }
                }
            }
            finally
            {
                WindowProbe.SetCursor(cx, cy);
            }
        }

        // Spike 5b: since the native panels always open on the primary monitor, can they be moved or anchored?
        private static void FlyoutAlternatives()
        {
            Screen secondary = Screen.AllScreens.FirstOrDefault(s => !s.Primary) ?? Screen.PrimaryScreen!;
            Screen primary = Screen.PrimaryScreen!;
            int dx = secondary.Bounds.Left - primary.Bounds.Left;

            Console.WriteLine("Quick Settings (Win+A), then move its window to the secondary monitor:");
            ShellHelper.ShowActionCenter();
            Thread.Sleep(1200);
            WindowProbe.TryMoveForeground(dx);
            WindowProbe.PressEscape();
            Thread.Sleep(900);

            Console.WriteLine("Notification Center (Win+N), then move its window to the secondary monitor:");
            ShellHelper.ShowNotificationCenter();
            Thread.Sleep(1200);
            WindowProbe.TryMoveForeground(dx);
            WindowProbe.PressEscape();
            Thread.Sleep(900);

            // Anchor rect = where a clock/volume icon would be on the secondary bar
            var anchor = new ManagedShell.Interop.NativeMethods.Rect
            {
                Left = secondary.Bounds.Right - 120,
                Top = secondary.Bounds.Bottom - 48,
                Right = secondary.Bounds.Right - 20,
                Bottom = secondary.Bounds.Bottom
            };

            var anchored = new (string name, Action action)[]
            {
                ("Clock flyout (experience manager)", () => ManagedShell.UWPInterop.ImmersiveShellHelper.ShowClockFlyout(anchor)),
                ("Sound flyout (experience manager)", () => ManagedShell.UWPInterop.ImmersiveShellHelper.ShowSoundFlyout(anchor)),
                ("Network flyout (experience manager)", () => ManagedShell.UWPInterop.ImmersiveShellHelper.ShowNetworkFlyout(anchor)),
            };

            foreach (var (name, action) in anchored)
            {
                Console.WriteLine($"{name} anchored on {secondary.DeviceName}:");
                action();
                Thread.Sleep(1500);
                Console.WriteLine($"  foreground: {WindowProbe.Describe(WindowProbe.Foreground)}");
                WindowProbe.PressEscape();
                Thread.Sleep(900);
            }
        }

        // Moves the (hidden) Quick Settings window onto the secondary monitor before opening it
        private static void QuickSettingsPreposition()
        {
            Screen secondary = Screen.AllScreens.First(s => !s.Primary);
            IntPtr hwnd = WindowProbe.FindByClass("ControlCenterWindow");
            Console.WriteLine($"ControlCenterWindow before: {WindowProbe.Describe(hwnd)} visible={WindowProbe.IsVisible(hwnd)}");
            if (hwnd == IntPtr.Zero)
            {
                return;
            }

            WindowProbe.MoveBy(hwnd, secondary.Bounds.Left);
            Console.WriteLine($"after pre-move: {WindowProbe.Describe(hwnd)}");

            ShellHelper.ShowActionCenter();
            for (int i = 1; i <= 8; i++)
            {
                Thread.Sleep(100);
                Console.WriteLine($"  t={i * 100}ms: {WindowProbe.Describe(hwnd)} fg={WindowProbe.Foreground == hwnd}");
            }

            WindowProbe.PressEscape();
        }

        // Opens Quick Settings and Notification Center through ShellFlyouts and tracks where their windows end up
        private static void PanelsOnSecondary()
        {
            Screen secondary = Screen.AllScreens.First(s => !s.Primary);
            IntPtr target = WindowProbe.MonitorFromScreen(secondary);
            Dispatcher dispatcher = Dispatcher.CurrentDispatcher;

            var steps = new (string name, Action open)[]
            {
                ("Quick Settings", () => MultiBar.Core.Services.ShellFlyouts.ShowQuickSettings(target)),
                ("Notification Center", () => MultiBar.Core.Services.ShellFlyouts.ShowNotificationCenter(target)),
            };

            int index = 0;
            int samples = 0;
            var sampler = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
            sampler.Tick += (_, _) =>
            {
                samples++;
                Console.WriteLine($"  t={samples * 150}ms fg: {WindowProbe.Describe(WindowProbe.Foreground)}");
                if (samples < 12)
                {
                    return;
                }

                WindowProbe.PressEscape();
                samples = 0;
                index++;
                if (index >= steps.Length)
                {
                    sampler.Stop();
                    dispatcher.InvokeShutdown();
                    return;
                }

                Console.WriteLine(steps[index].name + ":");
                steps[index].open();
            };

            Console.WriteLine(steps[0].name + ":");
            steps[0].open();
            sampler.Start();
            Dispatcher.Run();
        }

        private static void OpenUri(string uri)
        {
            Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true });
        }

        // Spikes 3 + 4: ManagedShell in CoexistWithExplorer mode (tray tee + ITaskbarList tee)
        private static void Shell(int seconds)
        {
            string logPath = Path.Combine(AppContext.BaseDirectory, "spike-shell.log");
            ShellLogger.Severity = LogSeverity.Debug;
            var fileLog = new FileLog(logPath);
            fileLog.Open();
            ShellLogger.Attach(fileLog);

            List<string> explorerIconsBefore = ExplorerTrayProbe.ListIcons();
            Console.WriteLine($"Explorer tray icons before: {explorerIconsBefore.Count}");

            using var hookLogger = new ShellHookLogger(ShellLogger.Debug);

            ShellConfig config = ShellManager.DefaultShellConfig;
            config.CoexistWithExplorer = true;
            var shellManager = new ShellManager(config);

            foreach (string line in WindowProbe.ListTopLevelWindows())
            {
                ShellLogger.Debug($"Top-level at start: {line}");
            }

            var progressForm = new ProgressTestForm();
            progressForm.Show();

            Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
            int ticks = 0;
            timer.Tick += async (_, _) =>
            {
                ticks++;
                if (ticks == 1)
                {
                    ReportShellState(shellManager, progressForm.Handle);
                    // UIA calls into Explorer must not block the thread that owns our Shell_TrayWnd
                    List<string> explorerIconsDuring = await Task.Run(ExplorerTrayProbe.ListIcons);
                    Console.WriteLine($"Explorer tray icons while coexisting: {explorerIconsDuring.Count} (before: {explorerIconsBefore.Count})");
                    Console.WriteLine($"Front Shell_TrayWnd owned by us: {WindowProbe.IsFrontTrayOurs()}");
                    Console.WriteLine($"Leaving everything running for {seconds} s. Check the primary taskbar: tray icons, and a progress bar on the 'MultiBar spike' button.");
                }

                if (ticks * 4 >= seconds)
                {
                    timer.Stop();
                    progressForm.Close();
                    shellManager.Dispose();
                    Thread.Sleep(500);
                    List<string> explorerIconsAfter = ExplorerTrayProbe.ListIcons();
                    Console.WriteLine($"Explorer tray icons after dispose: {explorerIconsAfter.Count}");
                    Console.WriteLine($"Log: {logPath}");
                    dispatcher.InvokeShutdown();
                }
            };
            timer.Start();
            Dispatcher.Run();
        }

        private static void ReportShellState(ShellManager shellManager, IntPtr progressHwnd)
        {
            NotificationArea tray = shellManager.NotificationArea;
            Console.WriteLine($"Our tray icons ({tray.TrayIcons.Count}):");
            foreach (ManagedShell.WindowsTray.NotifyIcon icon in tray.TrayIcons)
            {
                Console.WriteLine($"  '{icon.Title}' path={Path.GetFileName(icon.Path)} guid={icon.GUID} hidden={icon.IsHidden}");
            }

            var allWindows = (System.Collections.IEnumerable)typeof(TasksService)
                .GetProperty("Windows", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                .GetValue(shellManager.TasksService)!;
            Console.WriteLine("All tracked windows:");
            foreach (ApplicationWindow window in allWindows)
            {
                Console.WriteLine($"  '{window.Title}' class={window.ClassName} show={window.ShowInTaskbar} canAdd={window.CanAddToTaskbar}");
            }

            Console.WriteLine("Fresh evaluation of visible top-level windows:");
            foreach (IntPtr hwnd in WindowProbe.VisibleTitledWindows())
            {
                var probe = new ApplicationWindow(shellManager.TasksService, hwnd);
                Console.WriteLine($"  '{probe.Title}' show={probe.ShowInTaskbar} canAdd={probe.CanAddToTaskbar}");
            }

            Console.WriteLine("Our tasks by monitor:");
            foreach (ApplicationWindow window in shellManager.Tasks.GroupedWindows.Cast<ApplicationWindow>())
            {
                string screen = Screen.FromHandle(window.Handle).DeviceName;
                string progress = window.Handle == progressHwnd ? $" progress={window.ProgressState}/{window.ProgressValue}" : string.Empty;
                Console.WriteLine($"  [{screen}] '{window.Title}' aumid={window.AppUserModelID}{progress}");
            }
        }
    }
}
