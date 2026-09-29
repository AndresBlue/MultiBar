using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace MultiBar.Spikes;

/// <summary>
/// Logs every raw shell hook notification, to see what Windows (or other apps) actually send.
/// </summary>
internal sealed class ShellHookLogger : NativeWindow, IDisposable
{
    private readonly uint _shellHookMessage = RegisterWindowMessage("SHELLHOOK");
    private readonly Action<string> _log;

    public ShellHookLogger(Action<string> log)
    {
        _log = log;
        CreateHandle(new CreateParams());
        RegisterShellHookWindow(Handle);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == (int)_shellHookMessage)
        {
            long code = m.WParam.ToInt64();
            IntPtr hwnd = code == 5 /* GETMINRECT passes a struct */ ? IntPtr.Zero : m.LParam;
            var title = new StringBuilder(128);
            if (hwnd != IntPtr.Zero)
            {
                GetWindowText(hwnd, title, title.Capacity);
            }

            _log($"SHELLHOOK code={code} (0x{code:X}) hwnd={hwnd} '{title}' isWindow={IsWindow(hwnd)}");
        }

        base.WndProc(ref m);
    }

    public void Dispose()
    {
        DeregisterShellHookWindow(Handle);
        DestroyHandle();
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterWindowMessage(string msg);
    [DllImport("user32.dll")] private static extern bool RegisterShellHookWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool DeregisterShellHookWindow(IntPtr hwnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr hWnd, StringBuilder text, int max);
    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr hWnd);
}
