using System.Windows.Forms;

namespace MultiBar.Core.SystemStatus;

/// <summary>
/// Battery level and charging state (desktops without a battery report <see cref="HasBattery"/> = false).
/// </summary>
public static class BatteryService
{
    public static bool HasBattery => !SystemInformation.PowerStatus.BatteryChargeStatus.HasFlag(BatteryChargeStatus.NoSystemBattery) &&
                                     SystemInformation.PowerStatus.BatteryChargeStatus != BatteryChargeStatus.Unknown;

    /// <summary>0..1</summary>
    public static float Level => SystemInformation.PowerStatus.BatteryLifePercent;

    public static bool IsCharging => SystemInformation.PowerStatus.PowerLineStatus == PowerLineStatus.Online;
}
