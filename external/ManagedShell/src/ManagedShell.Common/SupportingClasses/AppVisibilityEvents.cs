using System;
using System.Runtime.InteropServices;
using ManagedShell.Common.Enums;
using ManagedShell.Common.Interfaces;

namespace ManagedShell.Common.SupportingClasses
{
    class AppVisibilityEvents : IAppVisibilityEvents
    {
        internal event EventHandler<AppVisibilityEventArgs> AppVisibilityChanged;
        internal event EventHandler<LauncherVisibilityEventArgs> LauncherVisibilityChanged;

        public AppVisibilityEvents() { }

        public int AppVisibilityOnMonitorChanged([In] IntPtr hMonitor, [In] MONITOR_APP_VISIBILITY previousMode, [In] MONITOR_APP_VISIBILITY currentMode)
        {
            AppVisibilityEventArgs args = new AppVisibilityEventArgs
            {
                MonitorHandle = hMonitor,
                PreviousMode = previousMode,
                CurrentMode = currentMode
            };

            try
            {
                AppVisibilityChanged?.Invoke(this, args);
            }
            catch (Exception e)
            {
                Logging.ShellLogger.Error("AppVisibilityEvents: Error in AppVisibilityChanged handler", e);
            }

            return 0;
        }

        public int LauncherVisibilityChange([In] bool currentVisibleState)
        {
            LauncherVisibilityEventArgs args = new LauncherVisibilityEventArgs
            {
                Visible = currentVisibleState
            };

            try
            {
                LauncherVisibilityChanged?.Invoke(this, args);
            }
            catch (Exception e)
            {
                Logging.ShellLogger.Error("AppVisibilityEvents: Error in LauncherVisibilityChanged handler", e);
            }

            return 0;
        }
    }
}
