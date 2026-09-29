using Microsoft.Win32;
using MultiBar.Core.Native;

namespace MultiBar.Core.Services;

/// <summary>
/// Controls Windows' own "Show my taskbar on all displays" setting, which MultiBar turns off so its
/// bars replace Explorer's secondary taskbars (Shell_SecondaryTrayWnd).
/// </summary>
public static class NativeTaskbarController
{
    private const string AdvancedKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
    private const string MultiMonitorValue = "MMTaskbarEnabled";
    private const string SecondaryTrayClass = "Shell_SecondaryTrayWnd";

    /// <summary>
    /// Reads "Show my taskbar on all displays". Returns null when the value has never been written.
    /// </summary>
    public static bool? IsMultiMonitorTaskbarEnabled()
    {
        using RegistryKey? key = Registry.CurrentUser.OpenSubKey(AdvancedKeyPath);
        return key?.GetValue(MultiMonitorValue) is int value ? value != 0 : null;
    }

    /// <summary>
    /// Writes "Show my taskbar on all displays" and asks Explorer to re-read its tray settings.
    /// </summary>
    public static void SetMultiMonitorTaskbarEnabled(bool enabled)
    {
        using (RegistryKey key = Registry.CurrentUser.CreateSubKey(AdvancedKeyPath))
        {
            key.SetValue(MultiMonitorValue, enabled ? 1 : 0, RegistryValueKind.DWord);
        }

        BroadcastTraySettingsChange();
    }

    /// <summary>
    /// Tells Explorer (and everyone else) that taskbar settings changed, the same way the Settings app does.
    /// </summary>
    public static void BroadcastTraySettingsChange()
    {
        User32Extra.SendMessageTimeout(
            User32Extra.HWND_BROADCAST, User32Extra.WM_SETTINGCHANGE, UIntPtr.Zero, "TraySettings",
            User32Extra.SMTO_ABORTIFHUNG, 3000, out _);
    }

    /// <summary>
    /// Counts Explorer's secondary taskbar windows currently present.
    /// </summary>
    public static int CountSecondaryTaskbars()
    {
        int count = 0;
        IntPtr hwnd = IntPtr.Zero;
        while ((hwnd = User32Extra.FindWindowEx(IntPtr.Zero, hwnd, SecondaryTrayClass, null)) != IntPtr.Zero)
        {
            count++;
        }

        return count;
    }
}
