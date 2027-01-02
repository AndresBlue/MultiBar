# Windows internals notes

What MultiBar relies on that Windows doesn't document. Most of it was found with the probes in `spikes/MultiBar.Spikes` on Windows 11 24H2 (build 26100) with two 2560×1440 monitors.

## Monitors and native taskbars

- `HMONITOR` and `\\.\DISPLAYn` change between sessions. The DisplayConfig device path is stable per monitor, so settings use it as their key, with the hardware ID (such as `AUS2707`) as a fallback.
- Changing `MMTaskbarEnabled` and broadcasting `WM_SETTINGCHANGE "TraySettings"` did not apply live when going from 0 to 1. Explorer needs a restart, so MultiBar asks first and doesn't undo the setting on every exit.
- With `MMTaskbarEnabled=0`, the main taskbar shows the windows of all monitors. MultiBar removes the others with `ITaskbarList::DeleteTab` and adds them back when they return.
- `AddTab` and `DeleteTab` send shell hook messages straight to the `TaskbandHWND` window. When running next to Explorer, that window must not be the shell hook window, or those requests look like real window events.
- Chromium and Electron apps call `AddTab` themselves. The filter blocks this for windows on secondary monitors and checks again every 3 seconds.
- Windows' Alt+Tab also leaves out windows removed with `DeleteTab`. MultiBar shows its own switcher when the mouse is on a monitor with a bar, and leaves Alt+Tab to Windows on the main one.

## Tray

- MultiBar's `Shell_TrayWnd` comes first in the Z order. Broadcasting `TaskbarCreated` makes apps send their icons again, and forwarding every message keeps Explorer's tray intact.
- Tray and AppBar calls from the whole system then pass through MultiBar's UI thread. That thread must never make a blocking call to another process.

## App grouping

- Many apps set their AppUserModelID for the whole process, where it isn't visible as a window property. The undocumented `IApplicationResolver` (CLSID `660B90C8-73A9-4B58-8CAE-355B7F55341B`) returns the ID Explorer groups by.

## Start, search and panels

- `IImmersiveLauncher.ConnectToMonitor` opens Start on a chosen monitor. On 24H2 `SearchHost` hosts Start and positions it from the first `Shell_TrayWnd` it finds, so MultiBar moves its hidden one to the bar beforehand.
- Search and quick settings always open on the main monitor. They can be moved as soon as they reach the foreground (about 30 ms and 70 ms). Moving quick settings before it opens has no effect.
- The notification center reopens wherever its window was left. MultiBar returns it to the main monitor after it closes, and again at startup.
- Closed panels are cloaked. `EnumWindows` skips them, but `FindWindowEx` finds them.
- Dragging from Start provides a "Shell IDList Array", not files.

## Drawing

- WPF's Fluent theme gives every window Mica, which turns flat gray while the window is inactive. Bars never take focus, so they use an accent from `SetWindowCompositionAttribute`, the same method TranslucentTB uses.
- Flyouts are non-layered popups with `DWMWA_SYSTEMBACKDROP_TYPE = 3` (acrylic), rounded DWM corners and a tint.
- WPF removes `WS_EX_LAYERED` from windows without `AllowsTransparency`, so a flyout can't fade as a whole. The preview window animates its position and fades its content instead.
- Previews use `DwmRegisterThumbnail` on a `WS_EX_NOACTIVATE` window. Aero Peek is `DwmpActivateLivePreview` (dwmapi ordinal 113).
- TranslucentTB keeps its settings in `%LocalAppData%\Packages\*TranslucentTB*\RoamingState\settings.json`, with colors as `#RRGGBBAA`.

## Processes

- COM callback interfaces need `[PreserveSig]`. Without it on `IAppVisibilityEvents`, opening Start crashed the process.
- Programs started from a console inside a packaged (MSIX) app see private copies of `HKCU` and `%LocalAppData%`, and close with that app. `scripts/start-detached.ps1` starts MultiBar through Explorer to avoid this.
- Exit code 0 means MultiBar was asked to close. The supervisor restarts the bar on any other code.
