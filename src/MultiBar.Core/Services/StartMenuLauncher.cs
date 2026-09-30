// The IImmersiveLauncher approach is ported from RetroBar (https://github.com/dremin/RetroBar),
// RetroBar/Utilities/StartMenuMonitor.cs, licensed under the Apache License 2.0.

using ManagedShell.Common.Helpers;
using ManagedShell.Common.Logging;
using ManagedShell.UWPInterop;
using MultiBar.Core.Native;
using static MultiBar.Core.Native.ImmersiveLauncherInterop;

namespace MultiBar.Core.Services;

/// <summary>
/// Opens the Windows Start menu on a specific monitor.
/// </summary>
public static class StartMenuLauncher
{
    /// <summary>
    /// Opens Start on the given monitor through Explorer's immersive launcher.
    /// Falls back to the Windows key (which opens Start wherever Windows decides) if that fails.
    /// </summary>
    /// <returns>True when the monitor-specific path succeeded.</returns>
    public static bool ShowStartMenu(IntPtr hMonitor)
    {
        try
        {
            // Allow Explorer to steal focus
            IntPtr progman = User32Extra.FindWindowEx(IntPtr.Zero, IntPtr.Zero, "Progman", "Program Manager");
            User32Extra.GetWindowThreadProcessId(progman, out uint explorerPid);
            User32Extra.AllowSetForegroundWindow(explorerPid);

            IImmersiveLauncher_Win10RS1? launcher = GetLauncher(hMonitor);
            if (launcher != null &&
                launcher.ShowStartView(IMMERSIVELAUNCHERSHOWMETHOD.ILSM_STARTBUTTON, IMMERSIVELAUNCHERSHOWFLAGS.ILSF_IGNORE_SET_FOREGROUND_ERROR) == 0)
            {
                return true;
            }

            ShellLogger.Warning("StartMenuLauncher: Failed to show Start menu via IImmersiveLauncher");
        }
        catch (Exception e)
        {
            ShellLogger.Warning($"StartMenuLauncher: Failed to show Start menu via IImmersiveLauncher: {e.Message}");
        }

        ShellHelper.ShowStartMenu();
        return false;
    }

    /// <summary>
    /// Points the immersive launcher (Start and, in 24H2, Search share SearchHost) at a monitor without opening it.
    /// </summary>
    public static bool ConnectToMonitor(IntPtr hMonitor)
    {
        try
        {
            return GetLauncher(hMonitor) != null;
        }
        catch (Exception e)
        {
            ShellLogger.Warning($"StartMenuLauncher: Unable to connect the launcher to a monitor: {e.Message}");
            return false;
        }
    }

    /// <summary>
    /// Closes Start if it is open.
    /// </summary>
    public static void Dismiss()
    {
        try
        {
            object? launcherObj = QueryLauncher();
            if (launcherObj is IImmersiveLauncher_Win10RS1 launcher)
            {
                launcher.Dismiss(IMMERSIVELAUNCHERDISMISSMETHOD.ILDM_GENERIC_NONANIMATING);
            }
        }
        catch (Exception e)
        {
            ShellLogger.Warning($"StartMenuLauncher: Failed to dismiss Start menu: {e.Message}");
        }
    }

    private static object? QueryLauncher()
    {
        var shell = ImmersiveShellHelper.GetImmersiveShell();
        if (shell.QueryService(ref CLSID_ImmersiveLauncher, ref IID_ImmersiveLauncher_Win10RS1, out object launcherObj) != 0)
        {
            ShellLogger.Warning("StartMenuLauncher: Failed to query for IImmersiveLauncher_Win10RS1");
            return null;
        }

        return launcherObj;
    }

    private static IImmersiveLauncher_Win10RS1? GetLauncher(IntPtr hMonitor)
    {
        var shell = ImmersiveShellHelper.GetImmersiveShell();
        if (QueryLauncher() is not IImmersiveLauncher_Win10RS1 launcher)
        {
            return null;
        }

        if (shell.QueryService(ref CLSID_ImmersiveMonitorManager, ref IID_ImmersiveMonitorManager, out object managerObj) != 0)
        {
            ShellLogger.Warning("StartMenuLauncher: Failed to query for IImmersiveMonitorManager");
            return null;
        }

        var manager = (IImmersiveMonitorManager)managerObj;
        if (manager.GetFromHandle(hMonitor, out IImmersiveMonitor monitor) != 0 || launcher.ConnectToMonitor(monitor) != 0)
        {
            ShellLogger.Warning("StartMenuLauncher: Failed to connect IImmersiveLauncher_Win10RS1 to monitor");
            return null;
        }

        return launcher;
    }
}
