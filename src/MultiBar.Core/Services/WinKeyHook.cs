using System.Runtime.InteropServices;
using System.Windows.Threading;
using ManagedShell.Common.Logging;

namespace MultiBar.Core.Services;

/// <summary>
/// Watches the Windows key and, when it is pressed and released on its own (which opens Start) and
/// <c>shouldTakeOver</c> agrees, keeps Windows from opening Start and raises <see cref="Tapped"/> instead.
/// </summary>
public sealed class WinKeyHook : IDisposable
{
    private const int WH_KEYBOARD_LL = 13;
    private const int WM_KEYDOWN = 0x100, WM_SYSKEYDOWN = 0x104;
    private const int VK_LWIN = 0x5B, VK_RWIN = 0x5C;
    private const int LLKHF_INJECTED = 0x10;

    // Unassigned key: Windows opens Start only if nothing was pressed with Win, so pressing this keeps it closed
    private const ushort VK_UNASSIGNED = 0xE8;

    private readonly HookProc _proc;
    private readonly IntPtr _hook;
    private readonly Func<bool> _shouldTakeOver;
    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private bool _winDown;
    private bool _combined;

    /// <param name="shouldTakeOver">Asked when Win is released on its own: true to open Start ourselves.</param>
    public WinKeyHook(Func<bool> shouldTakeOver)
    {
        _shouldTakeOver = shouldTakeOver;
        _proc = HookCallback;
        _hook = SetWindowsHookEx(WH_KEYBOARD_LL, _proc, GetModuleHandle(null), 0);
        if (_hook == IntPtr.Zero)
        {
            ShellLogger.Warning($"WinKeyHook: Unable to hook the keyboard ({Marshal.GetLastWin32Error()})");
        }
    }

    /// <summary>Raised (on the thread that created the hook) after a lone Windows key press was taken over.</summary>
    public event EventHandler? Tapped;

    private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            var info = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
            bool isWin = info.vkCode is VK_LWIN or VK_RWIN;
            bool down = wParam == WM_KEYDOWN || wParam == WM_SYSKEYDOWN;

            // Keys we (or other tools) inject are left to Windows
            if ((info.flags & LLKHF_INJECTED) == 0)
            {
                if (isWin && down)
                {
                    if (!_winDown)
                    {
                        _winDown = true;
                        _combined = false;
                    }
                }
                else if (down)
                {
                    _combined |= _winDown;
                }
                else if (isWin && _winDown)
                {
                    _winDown = false;
                    if (!_combined && _shouldTakeOver())
                    {
                        // Swallow this release and replay it after the unassigned key, so Windows sees a shortcut
                        SendKeys((VK_UNASSIGNED, false), (VK_UNASSIGNED, true), ((ushort)info.vkCode, true));
                        _dispatcher.BeginInvoke(() => Tapped?.Invoke(this, EventArgs.Empty));
                        return 1;
                    }
                }
            }
        }

        return CallNextHookEx(_hook, nCode, wParam, lParam);
    }

    private static void SendKeys(params (ushort Key, bool Up)[] keys)
    {
        INPUT[] inputs = keys.Select(k => new INPUT
        {
            type = 1, // INPUT_KEYBOARD
            ki = new KEYBDINPUT { wVk = k.Key, dwFlags = k.Up ? 2u : 0u } // KEYEVENTF_KEYUP
        }).ToArray();
        SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());
    }

    public void Dispose()
    {
        if (_hook != IntPtr.Zero)
        {
            UnhookWindowsHookEx(_hook);
        }
    }

    private delegate IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct KBDLLHOOKSTRUCT
    {
        public int vkCode;
        public int scanCode;
        public int flags;
        public int time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT
    {
        public ushort wVk;
        public ushort wScan;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    // shortcut: 64-bit layout (union of MOUSEINPUT size at offset 8), redo it if MultiBar ever ships 32-bit
    [StructLayout(LayoutKind.Explicit, Size = 40)]
    private struct INPUT
    {
        [FieldOffset(0)] public int type;
        [FieldOffset(8)] public KEYBDINPUT ki;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, HookProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll")]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? lpModuleName);
}
