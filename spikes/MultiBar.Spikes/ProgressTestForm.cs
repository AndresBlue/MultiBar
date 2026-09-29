using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace MultiBar.Spikes;

/// <summary>
/// A window that shows a taskbar progress bar through ITaskbarList3, to check both Explorer and
/// MultiBar receive it.
/// </summary>
internal sealed class ProgressTestForm : Form
{
    private static readonly uint TaskbarButtonCreated = RegisterWindowMessage("TaskbarButtonCreated");

    public ProgressTestForm()
    {
        Text = "MultiBar spike";
        Width = 360;
        Height = 120;
        StartPosition = FormStartPosition.CenterScreen;
        Controls.Add(new Label { Text = "Progress should be at 60% on this window's taskbar button.", Dock = DockStyle.Fill });
    }

    protected override void WndProc(ref Message m)
    {
        base.WndProc(ref m);

        if (m.Msg == (int)TaskbarButtonCreated)
        {
            SetProgress();
        }
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        SetProgress();
    }

    private void SetProgress()
    {
        var taskbar = (ITaskbarList3)new TaskbarList();
        taskbar.HrInit();
        taskbar.SetProgressState(Handle, TBPFLAG.TBPF_NORMAL);
        taskbar.SetProgressValue(Handle, 60, 100);
    }

    private enum TBPFLAG
    {
        TBPF_NOPROGRESS = 0,
        TBPF_INDETERMINATE = 0x1,
        TBPF_NORMAL = 0x2,
        TBPF_ERROR = 0x4,
        TBPF_PAUSED = 0x8
    }

    [ComImport]
    [Guid("56FDF344-FD6D-11d0-958A-006097C9A090")]
    [ClassInterface(ClassInterfaceType.None)]
    private class TaskbarList
    {
    }

    [ComImport]
    [Guid("ea1afb91-9e28-4b86-90e9-9e9f8a5eefaf")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ITaskbarList3
    {
        // ITaskbarList
        void HrInit();
        void AddTab(IntPtr hwnd);
        void DeleteTab(IntPtr hwnd);
        void ActivateTab(IntPtr hwnd);
        void SetActiveAlt(IntPtr hwnd);

        // ITaskbarList2
        void MarkFullscreenWindow(IntPtr hwnd, [MarshalAs(UnmanagedType.Bool)] bool fullscreen);

        // ITaskbarList3 (only the members we call, in vtable order)
        void SetProgressValue(IntPtr hwnd, ulong completed, ulong total);
        void SetProgressState(IntPtr hwnd, TBPFLAG flags);
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessage(string message);
}
