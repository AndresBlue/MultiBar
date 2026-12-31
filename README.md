# MultiBar

A real taskbar for each secondary monitor on Windows 11, with its own pinned apps, windows and tray.

Windows can repeat its taskbar on every display, but the copies share one set of pins and leave out the full tray. MultiBar replaces those copies. The taskbar on your main monitor stays the one from Windows.

## What each bar does

- **Its own pins.** Pin from a button's menu, or drop a shortcut or an app from Start on the bar. Drag to reorder. Pins are tied to the physical monitor, so they come back when you reconnect it.
- **Only its own windows.** Move a window to another monitor and its button moves too. The Windows taskbar on the main monitor is filtered the same way (optional).
- **Live previews** on hover, with Aero Peek, plus progress and badges on the buttons.
- **The full tray.** Icons work both here and on the main taskbar, and their menus open next to the bar you clicked.
- **Panels on the right monitor.** Start, search, quick settings and notifications open on the bar's monitor. So does the Windows key, when the mouse is there.
- **Reserved space.** Bars are registered as AppBars, so maximized and snapped windows respect them.
- **A matching background.** Follows the main taskbar, including TranslucentTB if you use it. Acrylic, transparent and solid are also available.

The interface is in Spanish only for now.

## Install

There are no prebuilt downloads yet. You need 64-bit Windows 11 and the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) (or newer) to build it; the installed copy doesn't need .NET.

```
git clone https://github.com/AndresBlue/MultiBar.git
cd MultiBar
powershell -ExecutionPolicy Bypass -File scripts\install.ps1
```

This installs to `%LocalAppData%\Programs\MultiBar`, adds a Start menu shortcut and starts the app. Run it again to update.

If Windows is showing its taskbar on all displays, MultiBar asks to turn that off the first time. Explorer has to restart for it, which closes open File Explorer windows.

If you use DisplayFusion, turn its taskbar off first.

## Uninstall

First, if you want the Windows taskbars back on your other monitors, right-click a bar, open **Configuración de MultiBar** and choose **Restaurar barras nativas y salir**. Then:

```
powershell -ExecutionPolicy Bypass -File scripts\uninstall.ps1
```

Your settings stay in `%LocalAppData%\MultiBar`. Delete that folder to remove them too.

## How it works

MultiBar runs next to Explorer instead of replacing it. Its hidden tray window sits in front of Explorer's, takes a copy of each message and passes it on, so both trays keep working. Button progress is shared the same way.

Because every app's tray messages go through MultiBar, a hang would affect more than the bar. `MultiBar.exe` is therefore a small supervisor that runs the bar as a second process, and starts it again if it crashes or stops responding for 30 seconds. Closing MultiBar yourself ends both.

Much of this relies on Windows behavior that isn't documented. [docs/windows-internals.md](docs/windows-internals.md) records the findings behind it.

## Limits

- Windows updates can break the undocumented parts. Tested on 24H2 and 25H2.
- Some apps don't announce their tray icon again when asked (NVIDIA App, for one). Restart them to see their icon on the bars.
- Win+1 to Win+9 still belong to the main taskbar.
- No jump lists or auto-hide.

## Development

```
dotnet build MultiBar.slnx
dotnet test tests/MultiBar.Tests
```

| Path | Contents |
|---|---|
| `src/MultiBar` | WPF app: bars, controls, settings window |
| `src/MultiBar.Core` | Monitors, pins, app grouping, shell integration |
| `spikes` | Console probes for undocumented Windows behavior |
| `external/ManagedShell` | Modified copy of ManagedShell |

`scripts/dev-restart.sh` (Git Bash) closes the running copy, then builds and starts a debug one that logs to `%LocalAppData%\MultiBar\logs`. Run `install.ps1` to go back to the installed version.

## Credits

Built on [ManagedShell](https://github.com/cairoshell/ManagedShell), with parts ported from [RetroBar](https://github.com/dremin/RetroBar). See [NOTICE](NOTICE).

Licensed under [Apache 2.0](LICENSE).
