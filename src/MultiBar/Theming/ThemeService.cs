using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;
using ManagedShell.Common.Logging;

namespace MultiBar.Theming;

/// <summary>
/// Keeps the bar colors in line with Windows' light/dark taskbar setting and accent color.
/// </summary>
public sealed class ThemeService
{
    private const string PersonalizeKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

    private readonly ResourceDictionary _resources;

    public ThemeService(ResourceDictionary resources)
    {
        _resources = resources;
    }

    /// <summary>
    /// True when Windows uses the light theme for the taskbar (SystemUsesLightTheme).
    /// </summary>
    public bool IsLight { get; private set; }

    /// <summary>The last applied theme, for code that has no ThemeService instance at hand.</summary>
    public static bool IsLightTheme { get; private set; }

    public void Apply()
    {
        IsLight = ReadDword("SystemUsesLightTheme") == 1;
        IsLightTheme = IsLight;
        Color accent = ReadAccentColor();

        if (IsLight)
        {
            SetBrush("TaskbarBackground", Color.FromRgb(0xEE, 0xEE, 0xEE));
            SetBrush("TaskbarForeground", Colors.Black);
            SetBrush("TaskbarButtonHover", Color.FromArgb(0x66, 0xFF, 0xFF, 0xFF));
            SetBrush("TaskbarButtonPressed", Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF));
            SetBrush("TaskbarBorder", Color.FromArgb(0x1F, 0x00, 0x00, 0x00));
            SetBrush("FlyoutBackground", Color.FromRgb(0xF9, 0xF9, 0xF9));
            SetBrush("FlyoutBorder", Color.FromArgb(0x1F, 0x00, 0x00, 0x00));
            SetBrush("FlyoutTint", Color.FromArgb(0xE0, 0xF3, 0xF3, 0xF3));
            SetBrush("SearchStroke", Color.FromRgb(0x5C, 0x5C, 0x5C));
            SetBrush("SearchLens", Color.FromRgb(0xF2, 0xF2, 0xF2));
        }
        else
        {
            SetBrush("TaskbarBackground", Color.FromRgb(0x1C, 0x1C, 0x1C));
            SetBrush("TaskbarForeground", Colors.White);
            SetBrush("TaskbarButtonHover", Color.FromArgb(0x1A, 0xFF, 0xFF, 0xFF));
            SetBrush("TaskbarButtonPressed", Color.FromArgb(0x0F, 0xFF, 0xFF, 0xFF));
            SetBrush("TaskbarBorder", Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF));
            SetBrush("FlyoutBackground", Color.FromRgb(0x2C, 0x2C, 0x2C));
            SetBrush("FlyoutBorder", Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF));
            SetBrush("FlyoutTint", Color.FromArgb(0xE0, 0x23, 0x23, 0x23));
            SetBrush("SearchStroke", Color.FromRgb(0xF0, 0xF0, 0xF0));
            SetBrush("SearchLens", Color.FromRgb(0x2E, 0x2E, 0x2E));
        }

        SetBrush("AccentBrush", accent);
        ShellLogger.Debug($"ThemeService: Applied {(IsLight ? "light" : "dark")} theme, accent {accent}");
    }

    private void SetBrush(string key, Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        _resources[key] = brush;
    }

    private static int? ReadDword(string name)
    {
        using RegistryKey? key = Registry.CurrentUser.OpenSubKey(PersonalizeKey);
        return key?.GetValue(name) as int?;
    }

    private static Color ReadAccentColor()
    {
        // AccentColorMenu is stored as ABGR
        using RegistryKey? key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Accent");
        if (key?.GetValue("AccentColorMenu") is int abgr)
        {
            return Color.FromRgb((byte)(abgr & 0xFF), (byte)((abgr >> 8) & 0xFF), (byte)((abgr >> 16) & 0xFF));
        }

        return Color.FromRgb(0x4C, 0xC2, 0xFF);
    }
}
