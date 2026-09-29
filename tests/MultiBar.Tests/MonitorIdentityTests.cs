using System.Drawing;
using MultiBar.Core.Monitors;

namespace MultiBar.Tests;

public class MonitorIdentityTests
{
    private const string AsusPath = @"\\?\display#aus2707#5&33bc2fad&0&uid28930#{e6f07b5f-ee97-4a90-b076-33f57bf4eaa7}";
    private const string AsusPathOtherPort = @"\\?\display#aus2707#5&33bc2fad&0&uid28931#{e6f07b5f-ee97-4a90-b076-33f57bf4eaa7}";
    private const string SamsungPath = @"\\?\display#sam7981#5&33bc2fad&0&uid28928#{e6f07b5f-ee97-4a90-b076-33f57bf4eaa7}";

    private static readonly Rectangle Left = new(0, 0, 2560, 1440);
    private static readonly Rectangle Right = new(2560, 0, 2560, 1440);

    private static MonitorDescriptor Monitor(string path, string hardwareId, string name, Rectangle bounds, bool primary = false) =>
        new(@"\\.\DISPLAY9", path, hardwareId, name, bounds, primary);

    [Fact]
    public void HardwareIdFromDevicePath_ReadsPnpId()
    {
        Assert.Equal("AUS2707", MonitorIdentity.HardwareIdFromDevicePath(AsusPath));
        Assert.Equal(string.Empty, MonitorIdentity.HardwareIdFromDevicePath(string.Empty));
        Assert.Equal(string.Empty, MonitorIdentity.HardwareIdFromDevicePath("no-separators"));
    }

    [Fact]
    public void HardwareIdFromEdid_DecodesManufacturerLetters()
    {
        // "DEL" = 0x10AC big-endian; DisplayConfig reports it byte-swapped as 0xAC10
        Assert.Equal("DELA0F5", MonitorIdentity.HardwareIdFromEdid(0xAC10, 0xA0F5));
        Assert.Equal(string.Empty, MonitorIdentity.HardwareIdFromEdid(0, 0x1234));
    }

    [Fact]
    public void Key_UsesLowercaseDevicePath()
    {
        MonitorDescriptor m = Monitor(AsusPath.ToUpperInvariant(), "AUS2707", "VG27AQ1A", Right);
        Assert.Equal(AsusPath.ToLowerInvariant(), m.Key);
    }

    [Fact]
    public void Match_ExactDevicePathWins()
    {
        MonitorDescriptor asus = Monitor(AsusPath, "AUS2707", "VG27AQ1A", Right);
        var known = new[] { KnownMonitor.From(asus) with { X = 999 } };

        Assert.Equal(asus.Key, MonitorIdentity.Match(asus, new[] { asus }, known)?.Key);
    }

    [Fact]
    public void Match_SameModelOnAnotherPort_MatchesByHardwareId()
    {
        MonitorDescriptor before = Monitor(AsusPath, "AUS2707", "VG27AQ1A", Right);
        MonitorDescriptor after = Monitor(AsusPathOtherPort, "AUS2707", "VG27AQ1A", Left);
        MonitorDescriptor samsung = Monitor(SamsungPath, "SAM7981", "Odyssey G60F", Right, primary: true);

        KnownMonitor? match = MonitorIdentity.Match(after, new[] { after, samsung }, new[] { KnownMonitor.From(before), KnownMonitor.From(samsung) });

        Assert.Equal(before.Key, match?.Key);
    }

    [Fact]
    public void Match_TwoIdenticalMonitors_UsesPosition()
    {
        MonitorDescriptor leftBefore = Monitor(AsusPath, "AUS2707", "VG27AQ1A", Left);
        MonitorDescriptor rightBefore = Monitor(@"\\?\display#aus2707#other#{x}", "AUS2707", "VG27AQ1A", Right);

        // Both moved to new ports, so no exact path match; they stayed in place
        MonitorDescriptor leftNow = Monitor(@"\\?\display#aus2707#new-left#{x}", "AUS2707", "VG27AQ1A", Left);
        MonitorDescriptor rightNow = Monitor(@"\\?\display#aus2707#new-right#{x}", "AUS2707", "VG27AQ1A", Right);
        var known = new[] { KnownMonitor.From(leftBefore), KnownMonitor.From(rightBefore) };
        var connected = new[] { leftNow, rightNow };

        Assert.Equal(leftBefore.Key, MonitorIdentity.Match(leftNow, connected, known)?.Key);
        Assert.Equal(rightBefore.Key, MonitorIdentity.Match(rightNow, connected, known)?.Key);
    }

    [Fact]
    public void Match_TwoIdenticalMonitorsMoved_IsNotGuessed()
    {
        MonitorDescriptor a = Monitor(AsusPath, "AUS2707", "VG27AQ1A", Left);
        MonitorDescriptor b = Monitor(@"\\?\display#aus2707#other#{x}", "AUS2707", "VG27AQ1A", Right);
        MonitorDescriptor aNow = Monitor(@"\\?\display#aus2707#new-a#{x}", "AUS2707", "VG27AQ1A", new Rectangle(-2560, 0, 2560, 1440));
        MonitorDescriptor bNow = Monitor(@"\\?\display#aus2707#new-b#{x}", "AUS2707", "VG27AQ1A", new Rectangle(5120, 0, 2560, 1440));

        Assert.Null(MonitorIdentity.Match(aNow, new[] { aNow, bNow }, new[] { KnownMonitor.From(a), KnownMonitor.From(b) }));
    }

    [Fact]
    public void Match_KnownMonitorClaimedByAnotherConnectedMonitor_IsSkipped()
    {
        MonitorDescriptor asus = Monitor(AsusPath, "AUS2707", "VG27AQ1A", Right);
        MonitorDescriptor newAsus = Monitor(AsusPathOtherPort, "AUS2707", "VG27AQ1A", Left);

        // The original ASUS is still connected, so the new one must not steal its settings
        Assert.Null(MonitorIdentity.Match(newAsus, new[] { asus, newAsus }, new[] { KnownMonitor.From(asus) }));
    }

    [Fact]
    public void Match_UnknownMonitor_ReturnsNull()
    {
        MonitorDescriptor asus = Monitor(AsusPath, "AUS2707", "VG27AQ1A", Right);
        Assert.Null(MonitorIdentity.Match(asus, new[] { asus }, Array.Empty<KnownMonitor>()));
    }
}
