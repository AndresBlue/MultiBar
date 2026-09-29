using System.Drawing;
using System.Text.Json.Serialization;

namespace MultiBar.Core.Monitors;

/// <summary>
/// What MultiBar remembers about a monitor it has seen before, so per-monitor settings can be found again.
/// </summary>
public sealed record KnownMonitor(string Key, string HardwareId, string FriendlyName, int X, int Y, int Width, int Height)
{
    [JsonIgnore]
    public Rectangle LastBounds => new(X, Y, Width, Height);

    public static KnownMonitor From(MonitorDescriptor monitor) => new(
        monitor.Key, monitor.HardwareId, monitor.FriendlyName,
        monitor.Bounds.X, monitor.Bounds.Y, monitor.Bounds.Width, monitor.Bounds.Height);
}
