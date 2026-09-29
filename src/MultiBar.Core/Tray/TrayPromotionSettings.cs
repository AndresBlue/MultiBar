using Microsoft.Win32;
using MultiBar.Core.Tasks;

namespace MultiBar.Core.Tray;

/// <summary>
/// Windows 11's per-icon "show in taskbar" choices (Settings &gt; Personalization &gt; Taskbar &gt; Other system
/// tray icons), stored under HKCU\Control Panel\NotifyIconSettings. Icons that aren't promoted go to the "^" flyout.
/// </summary>
public sealed class TrayPromotionSettings
{
    private const string SettingsKeyPath = @"Control Panel\NotifyIconSettings";

    private List<Entry> _entries = new();

    /// <summary>MultiBar's own choices, which win over Windows' on MultiBar's bars.</summary>
    public IDictionary<string, bool>? Overrides { get; set; }

    /// <summary>
    /// Stable identity for a tray icon: its GUID, or executable + icon ID (titles change, e.g. temperature readouts).
    /// </summary>
    public static string KeyFor(Guid iconGuid, string? executablePath, uint uid) =>
        iconGuid != Guid.Empty ? iconGuid.ToString() : $"{executablePath?.ToLowerInvariant()}|{uid}";

    public void Reload()
    {
        var entries = new List<Entry>();
        using RegistryKey? root = Registry.CurrentUser.OpenSubKey(SettingsKeyPath);
        if (root == null)
        {
            _entries = entries;
            return;
        }

        foreach (string name in root.GetSubKeyNames())
        {
            using RegistryKey? key = root.OpenSubKey(name);
            if (key == null)
            {
                continue;
            }

            string? path = NormalizePath(key.GetValue("ExecutablePath") as string);
            Guid? guid = Guid.TryParse(key.GetValue("IconGuid") as string, out Guid g) ? g : null;
            int? uid = key.GetValue("UID") is int u ? u : null;
            bool promoted = key.GetValue("IsPromoted") is int p && p != 0;

            entries.Add(new Entry(path, uid, guid, promoted));
        }

        _entries = entries;
    }

    /// <summary>
    /// Whether Windows shows this icon on the taskbar rather than in the overflow flyout.
    /// </summary>
    public bool IsPromoted(Guid iconGuid, string? executablePath, uint uid)
    {
        if (Overrides != null && Overrides.TryGetValue(KeyFor(iconGuid, executablePath, uid), out bool overridden))
        {
            return overridden;
        }

        if (iconGuid != Guid.Empty)
        {
            return _entries.Any(e => e.IconGuid == iconGuid && e.Promoted);
        }

        string? path = executablePath?.ToLowerInvariant();
        return path != null && _entries.Any(e => e.Promoted && e.Path == path && (e.Uid == null || e.Uid == (int)uid));
    }

    /// <summary>
    /// Paths are stored either in full or as "{KNOWNFOLDERID}\relative\path".
    /// </summary>
    internal static string? NormalizePath(string? stored)
    {
        if (string.IsNullOrEmpty(stored))
        {
            return null;
        }

        if (AppIdentity.TryParseKnownFolderAppId(stored, out _, out _))
        {
            return AppIdentity.ResolveKnownFolderAppId(stored)?.ToLowerInvariant();
        }

        return stored.ToLowerInvariant();
    }

    private sealed record Entry(string? Path, int? Uid, Guid? IconGuid, bool Promoted);
}
