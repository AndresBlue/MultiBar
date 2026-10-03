using Microsoft.Win32;

namespace MultiBar.Core.Services;

/// <summary>
/// "Start with Windows" through the per-user Run key.
/// </summary>
public static class AutoStart
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "MultiBar";

    /// <summary>The command Windows runs at sign-in, or null when MultiBar doesn't start with Windows.</summary>
    public static string? RegisteredCommand
    {
        get
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunKeyPath);
            return key?.GetValue(ValueName) as string;
        }
    }

    /// <summary>
    /// Makes Windows start <paramref name="executablePath"/> at sign-in, or not. Returns true if the registry
    /// had to be changed (it is left alone when it already says the same).
    /// </summary>
    public static bool Apply(bool enabled, string executablePath)
    {
        string? wanted = enabled ? $"\"{executablePath}\"" : null;
        if (string.Equals(RegisteredCommand, wanted, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        using RegistryKey key = Registry.CurrentUser.CreateSubKey(RunKeyPath);
        if (wanted != null)
        {
            key.SetValue(ValueName, wanted);
        }
        else
        {
            key.DeleteValue(ValueName, throwOnMissingValue: false);
        }

        return true;
    }
}
