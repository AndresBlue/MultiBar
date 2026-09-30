using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;

namespace MultiBar.Theming;

/// <summary>
/// Draws a bar's background with DWM: see-through, blurred or acrylic, the way TranslucentTB styles Explorer's taskbar.
/// </summary>
public static class BarBackdrop
{
    private enum AccentState
    {
        Disabled = 0,
        EnableGradient = 1,
        EnableTransparentGradient = 2,
        EnableBlurBehind = 3,
        EnableAcrylicBlurBehind = 4
    }

    /// <summary>Whether "Transparency effects" is on in Windows' color settings.</summary>
    public static bool TransparencyEnabled
    {
        get
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("EnableTransparency") is not int value || value != 0;
        }
    }

    /// <summary>
    /// Lets the window's transparent pixels show what DWM draws behind them (the accent, or the desktop).
    /// </summary>
    public static void EnableTransparentComposition(HwndSource source)
    {
        source.CompositionTarget.BackgroundColor = Colors.Transparent;
        var margins = new MARGINS { Left = -1, Right = -1, Top = -1, Bottom = -1 };
        DwmExtendFrameIntoClientArea(source.Handle, ref margins);
    }

    /// <summary>No effect behind the window (for opaque backgrounds).</summary>
    public static void None(IntPtr hwnd) => SetAccent(hwnd, AccentState.Disabled, Colors.Transparent);

    /// <summary>A flat, possibly see-through color behind the window (TranslucentTB's "clear").</summary>
    public static void Transparent(IntPtr hwnd, Color tint) => SetAccent(hwnd, AccentState.EnableTransparentGradient, tint);

    /// <summary>Blurs what is behind the window.</summary>
    public static void Blur(IntPtr hwnd, Color tint) => SetAccent(hwnd, AccentState.EnableBlurBehind, tint);

    /// <summary>Acrylic (blur, noise and a tint) behind the window.</summary>
    public static void Acrylic(IntPtr hwnd, Color tint)
    {
        // A fully transparent tint turns the acrylic accent off; keep a trace of it
        if (tint.A == 0)
        {
            tint.A = 1;
        }

        SetAccent(hwnd, AccentState.EnableAcrylicBlurBehind, tint);
    }

    private static void SetAccent(IntPtr hwnd, AccentState state, Color tint)
    {
        var accent = new ACCENT_POLICY
        {
            AccentState = state,
            AccentFlags = 2, // draw the gradient color
            GradientColor = (uint)(tint.A << 24 | tint.B << 16 | tint.G << 8 | tint.R) // ABGR
        };

        int size = Marshal.SizeOf<ACCENT_POLICY>();
        IntPtr accentPtr = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.StructureToPtr(accent, accentPtr, false);
            var data = new WINDOWCOMPOSITIONATTRIBDATA
            {
                Attribute = 19, // WCA_ACCENT_POLICY
                Data = accentPtr,
                SizeOfData = size
            };
            SetWindowCompositionAttribute(hwnd, ref data);
        }
        finally
        {
            Marshal.FreeHGlobal(accentPtr);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ACCENT_POLICY
    {
        public AccentState AccentState;
        public int AccentFlags;
        public uint GradientColor;
        public int AnimationId;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WINDOWCOMPOSITIONATTRIBDATA
    {
        public int Attribute;
        public IntPtr Data;
        public int SizeOfData;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MARGINS
    {
        public int Left, Right, Top, Bottom;
    }

    [DllImport("user32.dll")] private static extern int SetWindowCompositionAttribute(IntPtr hwnd, ref WINDOWCOMPOSITIONATTRIBDATA data);
    [DllImport("dwmapi.dll")] private static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd, ref MARGINS margins);
}
