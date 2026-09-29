using MultiBar.Core.Settings;

namespace MultiBar.Core.Monitors;

/// <summary>
/// Maps connected monitors to the keys their settings are stored under, learning new monitors as they appear.
/// </summary>
public static class MonitorRegistry
{
    /// <summary>
    /// Returns the settings key for a connected monitor, updating <see cref="AppSettings.KnownMonitors"/>.
    /// When a monitor is recognised by hardware ID after moving to another port, its settings move to the new key.
    /// </summary>
    public static string ResolveKey(AppSettings settings, MonitorDescriptor current, IReadOnlyCollection<MonitorDescriptor> connected)
    {
        KnownMonitor? known = MonitorIdentity.Match(current, connected, settings.KnownMonitors);
        KnownMonitor updated = KnownMonitor.From(current);

        if (known == null)
        {
            settings.KnownMonitors.Add(updated);
            return current.Key;
        }

        settings.KnownMonitors.Remove(known);
        settings.KnownMonitors.Add(updated);

        if (!string.Equals(known.Key, current.Key, StringComparison.OrdinalIgnoreCase) &&
            settings.Monitors.Remove(known.Key, out MonitorSettings? monitorSettings))
        {
            settings.Monitors[current.Key] = monitorSettings;
        }

        return current.Key;
    }

    /// <summary>
    /// Gets (or creates) the settings for a monitor key.
    /// </summary>
    public static MonitorSettings GetMonitorSettings(AppSettings settings, string key)
    {
        if (!settings.Monitors.TryGetValue(key, out MonitorSettings? monitorSettings))
        {
            monitorSettings = new MonitorSettings();
            settings.Monitors[key] = monitorSettings;
        }

        return monitorSettings;
    }
}
