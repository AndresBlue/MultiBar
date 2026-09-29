using System.Runtime.InteropServices;
using System.Windows.Forms;
using static MultiBar.Core.Native.DisplayConfigNative;

namespace MultiBar.Core.Monitors;

/// <summary>
/// Identifies monitors with stable keys (DisplayConfig device paths) instead of volatile
/// <c>\\.\DISPLAYn</c> names or HMONITOR handles.
/// </summary>
public static class MonitorIdentity
{
    /// <summary>
    /// Returns every active monitor. Falls back to GDI names only if DisplayConfig fails.
    /// </summary>
    public static IReadOnlyList<MonitorDescriptor> QueryMonitors()
    {
        Dictionary<string, (string path, string hardwareId, string friendlyName)> byGdiName = QueryDisplayConfigTargets();

        var monitors = new List<MonitorDescriptor>();
        foreach (Screen screen in Screen.AllScreens)
        {
            byGdiName.TryGetValue(screen.DeviceName, out var target);
            monitors.Add(new MonitorDescriptor(
                screen.DeviceName,
                target.path ?? string.Empty,
                target.hardwareId ?? string.Empty,
                target.friendlyName ?? string.Empty,
                screen.Bounds,
                screen.Primary));
        }

        return monitors;
    }

    /// <summary>
    /// Finds which known monitor (if any) a connected monitor is.
    /// Order: exact device path, then hardware ID when it is unambiguous, then friendly name plus position.
    /// </summary>
    public static KnownMonitor? Match(MonitorDescriptor current, IReadOnlyCollection<MonitorDescriptor> allConnected, IReadOnlyCollection<KnownMonitor> known)
    {
        KnownMonitor? exact = known.FirstOrDefault(k => string.Equals(k.Key, current.Key, StringComparison.OrdinalIgnoreCase));
        if (exact != null)
        {
            return exact;
        }

        // Keys of known monitors already claimed by another connected monitor can't match this one
        var claimed = new HashSet<string>(
            allConnected.Where(m => m != current).Select(m => m.Key),
            StringComparer.OrdinalIgnoreCase);
        var candidates = known.Where(k => !claimed.Contains(k.Key)).ToList();

        if (!string.IsNullOrEmpty(current.HardwareId))
        {
            // Same model moved to another port/GPU: only safe when exactly one connected and one known monitor share the ID
            int connectedSameModel = allConnected.Count(m => string.Equals(m.HardwareId, current.HardwareId, StringComparison.OrdinalIgnoreCase));
            var knownSameModel = candidates.Where(k => string.Equals(k.HardwareId, current.HardwareId, StringComparison.OrdinalIgnoreCase)).ToList();

            if (connectedSameModel == 1 && knownSameModel.Count == 1)
            {
                return knownSameModel[0];
            }

            // Several identical monitors: fall back to where they were
            KnownMonitor? samePlace = knownSameModel.FirstOrDefault(k => k.LastBounds == current.Bounds);
            if (samePlace != null)
            {
                return samePlace;
            }
        }

        return candidates.FirstOrDefault(k =>
            !string.IsNullOrEmpty(k.FriendlyName) &&
            string.Equals(k.FriendlyName, current.FriendlyName, StringComparison.OrdinalIgnoreCase) &&
            k.LastBounds == current.Bounds);
    }

    /// <summary>
    /// Extracts the hardware ID (EDID manufacturer + product, e.g. <c>DELA0F5</c>) from a monitor device path
    /// such as <c>\\?\DISPLAY#DELA0F5#5&amp;1a2b3c&amp;0&amp;UID4352#{e6f07b5f-...}</c>.
    /// </summary>
    public static string HardwareIdFromDevicePath(string devicePath)
    {
        if (string.IsNullOrEmpty(devicePath))
        {
            return string.Empty;
        }

        string[] parts = devicePath.Split('#');
        return parts.Length >= 2 ? parts[1].ToUpperInvariant() : string.Empty;
    }

    /// <summary>
    /// Decodes the EDID manufacturer ID as DisplayConfig reports it (big-endian, 3 x 5-bit letters) plus the product code.
    /// </summary>
    public static string HardwareIdFromEdid(ushort edidManufactureId, ushort edidProductCodeId)
    {
        if (edidManufactureId == 0)
        {
            return string.Empty;
        }

        int id = (ushort)((edidManufactureId >> 8) | (edidManufactureId << 8));
        char c1 = (char)('A' - 1 + ((id >> 10) & 0x1F));
        char c2 = (char)('A' - 1 + ((id >> 5) & 0x1F));
        char c3 = (char)('A' - 1 + (id & 0x1F));
        return $"{c1}{c2}{c3}{edidProductCodeId:X4}";
    }

    private static Dictionary<string, (string path, string hardwareId, string friendlyName)> QueryDisplayConfigTargets()
    {
        var result = new Dictionary<string, (string, string, string)>(StringComparer.OrdinalIgnoreCase);

        DISPLAYCONFIG_PATH_INFO[] paths;
        int status;
        uint pathCount, modeCount;

        // The configuration can change between the two calls, so retry on a too-small buffer
        do
        {
            status = GetDisplayConfigBufferSizes(QDC_ONLY_ACTIVE_PATHS, out pathCount, out modeCount);
            if (status != ERROR_SUCCESS)
            {
                return result;
            }

            paths = new DISPLAYCONFIG_PATH_INFO[pathCount];
            var modes = new DISPLAYCONFIG_MODE_INFO[modeCount];
            status = QueryDisplayConfig(QDC_ONLY_ACTIVE_PATHS, ref pathCount, paths, ref modeCount, modes, IntPtr.Zero);
        }
        while (status == ERROR_INSUFFICIENT_BUFFER);

        if (status != ERROR_SUCCESS)
        {
            return result;
        }

        for (int i = 0; i < pathCount; i++)
        {
            DISPLAYCONFIG_PATH_INFO path = paths[i];

            var source = new DISPLAYCONFIG_SOURCE_DEVICE_NAME();
            source.header.type = DISPLAYCONFIG_DEVICE_INFO_GET_SOURCE_NAME;
            source.header.size = (uint)Marshal.SizeOf<DISPLAYCONFIG_SOURCE_DEVICE_NAME>();
            source.header.adapterId = path.sourceInfo.adapterId;
            source.header.id = path.sourceInfo.id;
            if (DisplayConfigGetDeviceInfo(ref source) != ERROR_SUCCESS || string.IsNullOrEmpty(source.viewGdiDeviceName))
            {
                continue;
            }

            var target = new DISPLAYCONFIG_TARGET_DEVICE_NAME();
            target.header.type = DISPLAYCONFIG_DEVICE_INFO_GET_TARGET_NAME;
            target.header.size = (uint)Marshal.SizeOf<DISPLAYCONFIG_TARGET_DEVICE_NAME>();
            target.header.adapterId = path.targetInfo.adapterId;
            target.header.id = path.targetInfo.id;
            if (DisplayConfigGetDeviceInfo(ref target) != ERROR_SUCCESS)
            {
                continue;
            }

            string hardwareId = HardwareIdFromDevicePath(target.monitorDevicePath);
            if (string.IsNullOrEmpty(hardwareId))
            {
                hardwareId = HardwareIdFromEdid(target.edidManufactureId, target.edidProductCodeId);
            }

            // In clone mode several targets share a source; keep the first
            result.TryAdd(source.viewGdiDeviceName,
                (target.monitorDevicePath ?? string.Empty, hardwareId, target.monitorFriendlyDeviceName ?? string.Empty));
        }

        return result;
    }
}
