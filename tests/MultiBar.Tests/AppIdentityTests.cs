using MultiBar.Core.Settings;
using MultiBar.Core.Tasks;

namespace MultiBar.Tests;

public class AppIdentityTests
{
    [Fact]
    public void GroupKey_PrefersAumid()
    {
        Assert.Equal("aumid:microsoft.windows.explorer", AppIdentity.GetGroupKey(" Microsoft.Windows.Explorer ", @"C:\Windows\explorer.exe"));
    }

    [Fact]
    public void GroupKey_FallsBackToLowercaseExePath()
    {
        Assert.Equal(@"exe:c:\apps\tool.exe", AppIdentity.GetGroupKey(null, @"C:\Apps\Tool.exe"));
        Assert.Equal(@"exe:c:\apps\tool.exe", AppIdentity.GetGroupKey("  ", @"C:\Apps\Tool.exe"));
        Assert.Null(AppIdentity.GetGroupKey(null, null));
    }

    [Fact]
    public void KnownFolderAppId_IsParsed()
    {
        Assert.True(AppIdentity.TryParseKnownFolderAppId(@"{6D809377-6AF0-444B-8957-A3773F02200E}\Notepad++\notepad++.exe", out Guid folder, out string relative));
        Assert.Equal(new Guid("6D809377-6AF0-444B-8957-A3773F02200E"), folder);
        Assert.Equal(@"Notepad++\notepad++.exe", relative);
    }

    [Theory]
    [InlineData("Microsoft.WindowsCalculator_8wekyb3d8bbwe!App")]
    [InlineData("Chrome")]
    [InlineData(@"{not-a-guid}\app.exe")]
    [InlineData("")]
    public void RegularAumids_AreNotKnownFolderIds(string aumid)
    {
        Assert.False(AppIdentity.TryParseKnownFolderAppId(aumid, out _, out _));
    }

    [Fact]
    public void KnownFolderPin_GroupsByExecutable()
    {
        // System32 known folder; notepad.exe exists on every Windows install
        var pin = new PinnedItem
        {
            Kind = PinnedItemKind.AppUserModelId,
            AppUserModelId = @"{1AC14E77-02E7-4E5D-B744-2EB1AE5198B7}\notepad.exe"
        };

        string expected = AppIdentity.GetGroupKey(null, Path.Combine(Environment.SystemDirectory, "notepad.exe"))!;
        Assert.Equal(expected, PinResolver.GetGroupKey(pin));
    }

    [Fact]
    public void AumidPin_LaunchesThroughAppsFolder()
    {
        var pin = new PinnedItem { Kind = PinnedItemKind.AppUserModelId, AppUserModelId = "Microsoft.WindowsCalculator_8wekyb3d8bbwe!App" };
        Assert.Equal(@"shell:AppsFolder\Microsoft.WindowsCalculator_8wekyb3d8bbwe!App", PinResolver.GetLaunchTarget(pin));
    }
}
