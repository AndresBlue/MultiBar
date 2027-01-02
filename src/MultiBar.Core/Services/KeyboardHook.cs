using System.Runtime.InteropServices;
using System.Windows.Threading;
using ManagedShell.Common.Logging;

namespace MultiBar.Core.Services;

/// <summary>
/// Takes over two things Windows does with the keyboard, when the callbacks given to it agree:
/// a Windows key pressed and released on its own (which opens Start) raises <see cref="WinTapped"/> instead,
/// and Alt+Tab raises <see cref="AltTab"/>.
/// </summary>
public sealed class KeyboardHook : IDisposable
{
    private const int WH_KEYBOARD_LL = 13;
    private const int WM_KEYDOWN = 0x100, WM_SYSKEYDOWN = 0x104;
    private const int VK_LWIN = 0x5B, VK_RWIN = 0x5C;
    private const int VK_SHIFT = 0x10, VK_CONTROL = 0x11;
    private const int LLKHF_INJECTED = 0x10, LLKHF_ALTDOWN = 0x20;

    // Unassigned key: Windows opens Start (and apps their menu bar) only if nothing was pressed with Win (or Alt),
    // so pressing this keeps them closed
    private const ushort VK_UNASSIGNED = 0xE8;

    private readonly HookProc _proc;
    private readonly IntPtr _hook;
    private readonly Func<bool> _shouldTakeOverWin;
    private readonly AltTabKeys _altTab;
    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private bool _winDown;
    private bool _combined;

    /// <param name="shouldTakeOverWin">Asked when Win is released on its own: true to open Start ourselves.</param>
    /// <param name="shouldTakeOverAltTab">Asked on the first Tab with Alt down: true to switch windows ourselves.</param>
    public KeyboardHook(Func<bool> shouldTakeOverWin, Func<bool> shouldTakeOverAltTab)
    {
        _shouldTakeOverWin = shouldTakeOverWin;
        _altTab = new AltTabKeys(shouldTakeOverAltTab);
        _proc = HookCallback;
        _hook = SetWindowsHookEx(WH_KEYBOARD_LL, _proc, GetModuleHandle(null), 0);
        if (_hook == IntPtr.Zero)
        {
            ShellLogger.Warning($"KeyboardHook: Unable to hook the keyboard ({Marshal.GetLastWin32Error()})");
        }
    }

    /// <summary>Raised (on the thread that created the hook) after a lone Windows key press was taken over.</summary>
    public event EventHandler? WinTapped;

    /// <summary>Raised (on the same thread) for each step of an Alt+Tab that was taken over.</summary>
    public event EventHandler<AltTabAction>? AltTab;

    /// <summary>Forgets the current Alt+Tab, which ended without its keys saying so.</summary>
    public void EndAltTab() => _altTab.End();

    /// <summary>
    /// Windows only lets the process behind the last input change the active window; pressing a key that does
    /// nothing makes that this one.
    /// </summary>
    public static void AllowActivatingWindows() => SendKeys((VK_UNASSIGNED, false), (VK_UNASSIGNED, true));

    private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            var info = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
            bool isWin = info.vkCode is VK_LWIN or VK_RWIN;
            bool down = wParam == WM_KEYDOWN || wParam == WM_SYSKEYDOWN;

            if (!_winDown)
            {
                bool wasActive = _altTab.Active;
                AltTabAction action = _altTab.Handle(info.vkCode, down, (info.flags & LLKHF_ALTDOWN) != 0,
                    GetAsyncKeyState(VK_CONTROL) < 0, GetAsyncKeyState(VK_SHIFT) < 0);
                if (action != AltTabAction.Pass)
                {
                    if (!wasActive)
                    {
                        // The app saw Alt go down but won't see Tab
                        SendKeys((VK_UNASSIGNED, false), (VK_UNASSIGNED, true));
                    }

                    if (action != AltTabAction.Swallow)
                    {
                        _dispatcher.BeginInvoke(() => AltTab?.Invoke(this, action));
                    }

                    if (action != AltTabAction.Commit)
                    {
                        return 1;
                    }
                }
            }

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
                    if (!_combined && _shouldTakeOverWin())
                    {
                        // Swallow this release and replay it after the unassigned key, so Windows sees a shortcut
                        SendKeys((VK_UNASSIGNED, false), (VK_UNASSIGNED, true), ((ushort)info.vkCode, true));
                        _dispatcher.BeginInvoke(() => WinTapped?.Invoke(this, EventArgs.Empty));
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
    private static extern short GetAsyncKeyState(int key);

    [DllImport("user32.dll")]
    private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? lpModuleName);
}
