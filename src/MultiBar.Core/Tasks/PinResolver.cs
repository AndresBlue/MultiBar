using MultiBar.Core.Settings;

namespace MultiBar.Core.Tasks;

/// <summary>
/// Connects pinned items to running windows and turns them into something that can be launched.
/// </summary>
public static class PinResolver
{
    /// <summary>
    /// The <see cref="AppIdentity"/> group key a pin's windows will have, so a running app lights up its pin.
    /// </summary>
    public static string? GetGroupKey(PinnedItem pin)
    {
        if (pin.Kind == PinnedItemKind.AppUserModelId)
        {
            // Desktop apps without an explicit AUMID group by executable, not by their AppsFolder ID
            if (pin.AppUserModelId != null && AppIdentity.TryParseKnownFolderAppId(pin.AppUserModelId, out _, out _))
            {
                string? executable = pin.Path ?? AppIdentity.ResolveKnownFolderAppId(pin.AppUserModelId);
                if (executable != null && executable.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
                {
                    (string? linkAumid, string? linkTarget) = ShortcutInfo.Read(executable);
                    return AppIdentity.GetGroupKey(linkAumid, linkTarget ?? executable);
                }

                return AppIdentity.GetGroupKey(null, executable);
            }

            return AppIdentity.GetGroupKey(pin.AppUserModelId, pin.Path);
        }

        if (string.IsNullOrEmpty(pin.Path))
        {
            return null;
        }

        if (pin.Path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
        {
            // Shortcuts carry the AUMID their app's windows use (Chrome, Office, Electron apps, PWAs...)
            (string? aumid, string? target) = ShortcutInfo.Read(pin.Path);
            return AppIdentity.GetGroupKey(aumid, target ?? pin.Path);
        }

        return AppIdentity.GetGroupKey(null, pin.Path);
    }

    /// <summary>
    /// What to pass to ShellExecute to start the pinned app.
    /// </summary>
    public static string? GetLaunchTarget(PinnedItem pin)
    {
        // shell:AppsFolder launches both packaged apps and Win32 apps that have a Start menu shortcut with that AUMID
        return pin.Kind == PinnedItemKind.AppUserModelId && !string.IsNullOrEmpty(pin.AppUserModelId)
            ? @"shell:AppsFolder\" + pin.AppUserModelId
            : pin.Path;
    }

    /// <summary>
    /// The shell item whose icon represents the pin.
    /// </summary>
    public static string? GetIconSource(PinnedItem pin) => GetLaunchTarget(pin);

    /// <summary>
    /// Builds a pin for a running app, preferring its AUMID so it launches and groups the way Windows does.
    /// </summary>
    public static PinnedItem FromRunningApp(string? appUserModelId, string executablePath, string displayName)
    {
        return string.IsNullOrWhiteSpace(appUserModelId)
            ? new PinnedItem { Kind = PinnedItemKind.Path, Path = executablePath, DisplayName = displayName }
            : new PinnedItem { Kind = PinnedItemKind.AppUserModelId, AppUserModelId = appUserModelId, Path = executablePath, DisplayName = displayName };
    }

    /// <summary>
    /// The shortcuts Windows' own taskbar has pinned (packaged apps pinned there have no shortcut and are skipped).
    /// </summary>
    public static IReadOnlyList<PinnedItem> ReadWindowsTaskbarPins()
    {
        string folder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            @"Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar");

        if (!Directory.Exists(folder))
        {
            return Array.Empty<PinnedItem>();
        }

        return Directory.GetFiles(folder, "*.lnk")
            .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
            .Select(f => new PinnedItem { Kind = PinnedItemKind.Path, Path = f, DisplayName = Path.GetFileNameWithoutExtension(f) })
            .ToList();
    }
}
