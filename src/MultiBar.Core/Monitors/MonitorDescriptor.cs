using System.Drawing;

namespace MultiBar.Core.Monitors;

/// <summary>
/// A connected monitor, with the identifiers used to recognise it again after reboots or reconnects.
/// </summary>
/// <param name="GdiDeviceName">Volatile GDI name such as <c>\\.\DISPLAY2</c>; only used to map to the current Screen.</param>
/// <param name="DevicePath">Stable PnP device interface path from DisplayConfig; changes if the monitor moves to another port or GPU.</param>
/// <param name="HardwareId">EDID manufacturer + product code, e.g. <c>DELA0F5</c>. Identical models share it.</param>
/// <param name="FriendlyName">Monitor name from EDID, e.g. <c>DELL U2723QE</c>.</param>
public sealed record MonitorDescriptor(
    string GdiDeviceName,
    string DevicePath,
    string HardwareId,
    string FriendlyName,
    Rectangle Bounds,
    bool IsPrimary)
{
    /// <summary>
    /// The key MultiBar stores per-monitor settings under.
    /// </summary>
    public string Key => !string.IsNullOrEmpty(DevicePath)
        ? DevicePath.ToLowerInvariant()
        : $"hw:{HardwareId.ToLowerInvariant()}:{FriendlyName.ToLowerInvariant()}";
}
