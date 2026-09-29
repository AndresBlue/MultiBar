using System.Drawing;

namespace MultiBar.Core.Monitors;

/// <summary>
/// What MultiBar remembers about a monitor it has seen before, so per-monitor settings can be found again.
/// </summary>
public sealed record KnownMonitor(string Key, string HardwareId, string FriendlyName, Rectangle LastBounds);
