using MultiBar.Core.Monitors;

namespace MultiBar.Core.Settings;

/// <summary>
/// Everything MultiBar persists, stored as JSON in %LocalAppData%\MultiBar\settings.json.
/// </summary>
public sealed class AppSettings
{
    public const int CurrentVersion = 1;

    public int Version { get; set; } = CurrentVersion;

    /// <summary>
    /// Windows' "Show my taskbar on all displays" value before MultiBar first turned it off, so it can be restored.
    /// Null when MultiBar never changed it.
    /// </summary>
    public bool? OriginalMultiMonitorTaskbar { get; set; }

    /// <summary>
    /// Hide windows on secondary monitors from Explorer's primary taskbar, so every bar only shows its own monitor.
    /// </summary>
    public bool PrimaryTaskbarShowsOnlyPrimaryWindows { get; set; } = true;

    /// <summary>
    /// Monitors seen before, used to find per-monitor settings again after reconnects.
    /// </summary>
    public List<KnownMonitor> KnownMonitors { get; set; } = new();

    /// <summary>
    /// Per-monitor settings, keyed by <see cref="KnownMonitor.Key"/>.
    /// </summary>
    public Dictionary<string, MonitorSettings> Monitors { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Tray icons moved between the bar and the "^" flyout in MultiBar (true = on the bar), keyed by
    /// <see cref="MultiBar.Core.Tray.TrayPromotionSettings.KeyFor"/>. Overrides Windows' own choice on MultiBar's bars only.
    /// </summary>
    public Dictionary<string, bool> TrayIconPromotion { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Start MultiBar when the user signs in. Applied every time it starts, so the registration follows the
    /// program if it is installed somewhere else.
    /// </summary>
    public bool StartWithWindows { get; set; } = true;

    /// <summary>How the bars draw their background.</summary>
    public BarBackgroundStyle BarBackground { get; set; } = BarBackgroundStyle.Automatic;

    /// <summary>Show window previews when hovering a running app's button.</summary>
    public bool ShowThumbnails { get; set; } = true;
}

public enum BarBackgroundStyle
{
    /// <summary>Match the primary taskbar: TranslucentTB's look when it is running, otherwise Windows 11's.</summary>
    Automatic,

    /// <summary>Windows 11's acrylic (solid when transparency effects are off).</summary>
    Acrylic,

    /// <summary>Fully transparent.</summary>
    Transparent,

    /// <summary>The theme's solid taskbar color.</summary>
    Solid
}

public sealed class MonitorSettings
{
    public bool Enabled { get; set; } = true;

    public List<PinnedItem> Pins { get; set; } = new();
}

public enum PinnedItemKind
{
    /// <summary>A .lnk shortcut or an executable path.</summary>
    Path,

    /// <summary>
    /// An app identified by AppUserModelID (packaged apps, and Win32 apps with a Start menu shortcut),
    /// launched through shell:AppsFolder. <see cref="PinnedItem.Path"/> keeps its executable as a fallback.
    /// </summary>
    AppUserModelId
}

public sealed class PinnedItem
{
    public PinnedItemKind Kind { get; set; }

    /// <summary>Shortcut or executable path when <see cref="Kind"/> is <see cref="PinnedItemKind.Path"/>.</summary>
    public string? Path { get; set; }

    public string? Arguments { get; set; }

    /// <summary>AppUserModelID; also used to match running windows to the pin.</summary>
    public string? AppUserModelId { get; set; }

    public string? DisplayName { get; set; }
}
