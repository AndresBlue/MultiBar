using System;
using static ManagedShell.Interop.NativeMethods;

namespace ManagedShell.WindowsTasks
{
    /// <summary>
    /// An ITaskbarList request (AddTab = WINDOWCREATED, DeleteTab = WINDOWDESTROYED, ActivateTab = WINDOWACTIVATED)
    /// on its way to Explorer's taskbar while coexisting with it.
    /// </summary>
    public class TaskbandRequestEventArgs : EventArgs
    {
        public TaskbandRequestEventArgs(HSHELL code, IntPtr handle)
        {
            Code = code;
            Handle = handle;
        }

        public HSHELL Code { get; }

        public IntPtr Handle { get; }

        /// <summary>Set to true to keep the request from reaching Explorer.</summary>
        public bool Cancel { get; set; }
    }
}
