using System.Drawing;
using MultiBar.Core.Monitors;
using MultiBar.Core.Settings;

namespace MultiBar.Tests;

public sealed class SettingsTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "MultiBar.Tests", Guid.NewGuid().ToString("N"));

    private string SettingsPath => Path.Combine(_directory, "settings.json");

    [Fact]
    public void Load_MissingFile_ReturnsDefaults()
    {
        AppSettings settings = new SettingsStore(SettingsPath).Load();

        Assert.Equal(AppSettings.CurrentVersion, settings.Version);
        Assert.True(settings.PrimaryTaskbarShowsOnlyPrimaryWindows);
        Assert.Empty(settings.Monitors);
    }

    [Fact]
    public void SaveThenLoad_RoundTripsPinsAndMonitors()
    {
        var store = new SettingsStore(SettingsPath);
        var settings = new AppSettings { OriginalMultiMonitorTaskbar = true };
        settings.KnownMonitors.Add(new KnownMonitor("key-a", "AUS2707", "VG27AQ1A", 2560, 0, 2560, 1440));
        settings.Monitors["KEY-A"] = new MonitorSettings
        {
            Pins =
            {
                new PinnedItem { Kind = PinnedItemKind.Path, Path = @"C:\apps\a.lnk", DisplayName = "A" },
                new PinnedItem { Kind = PinnedItemKind.AppUserModelId, AppUserModelId = "Microsoft.WindowsCalculator_8wekyb3d8bbwe!App" }
            }
        };

        store.Save(settings);
        AppSettings loaded = store.Load();

        Assert.True(loaded.OriginalMultiMonitorTaskbar);
        Assert.Equal(new Rectangle(2560, 0, 2560, 1440), Assert.Single(loaded.KnownMonitors).LastBounds);

        // Keys are case-insensitive after loading
        MonitorSettings monitor = loaded.Monitors["key-a"];
        Assert.Equal(2, monitor.Pins.Count);
        Assert.Equal(PinnedItemKind.AppUserModelId, monitor.Pins[1].Kind);
        Assert.False(File.Exists(SettingsPath + ".tmp"));
    }

    [Fact]
    public void Load_CorruptFile_StartsFreshAndKeepsBackup()
    {
        Directory.CreateDirectory(_directory);
        File.WriteAllText(SettingsPath, "{ not json");

        AppSettings settings = new SettingsStore(SettingsPath).Load();

        Assert.Empty(settings.Monitors);
        Assert.False(File.Exists(SettingsPath));
        Assert.Single(Directory.GetFiles(_directory, "settings.json.corrupt-*"));
    }

    [Fact]
    public void ResolveKey_NewMonitor_IsRemembered()
    {
        var settings = new AppSettings();
        MonitorDescriptor asus = new(@"\\.\DISPLAY2", @"\\?\display#aus2707#a#{x}", "AUS2707", "VG27AQ1A", new Rectangle(2560, 0, 2560, 1440), false);

        string key = MonitorRegistry.ResolveKey(settings, asus, new[] { asus });

        Assert.Equal(asus.Key, key);
        Assert.Equal(asus.Key, Assert.Single(settings.KnownMonitors).Key);
    }

    [Fact]
    public void ResolveKey_MonitorOnNewPort_MovesItsSettings()
    {
        var settings = new AppSettings();
        MonitorDescriptor before = new(@"\\.\DISPLAY2", @"\\?\display#aus2707#old#{x}", "AUS2707", "VG27AQ1A", new Rectangle(2560, 0, 2560, 1440), false);
        MonitorRegistry.ResolveKey(settings, before, new[] { before });
        MonitorRegistry.GetMonitorSettings(settings, before.Key).Pins.Add(new PinnedItem { Path = "x.lnk" });

        MonitorDescriptor after = before with { DevicePath = @"\\?\display#aus2707#new#{x}", GdiDeviceName = @"\\.\DISPLAY3" };
        string key = MonitorRegistry.ResolveKey(settings, after, new[] { after });

        Assert.Equal(after.Key, key);
        Assert.False(settings.Monitors.ContainsKey(before.Key));
        Assert.Equal("x.lnk", Assert.Single(settings.Monitors[after.Key].Pins).Path);
        Assert.Equal(after.Key, Assert.Single(settings.KnownMonitors).Key);
    }

    [Fact]
    public void Save_KeepsPreviousVersionAsBackup()
    {
        var store = new SettingsStore(SettingsPath);
        store.Save(new AppSettings { BarBackground = BarBackgroundStyle.Solid });
        store.Save(new AppSettings { BarBackground = BarBackgroundStyle.Transparent });

        Assert.Equal(BarBackgroundStyle.Transparent, store.Load().BarBackground);
        Assert.Equal(BarBackgroundStyle.Solid, new SettingsStore(store.BackupPath).Load().BarBackground);
    }

    [Fact]
    public void Save_Unchanged_KeepsBackup()
    {
        var store = new SettingsStore(SettingsPath);
        store.Save(new AppSettings { BarBackground = BarBackgroundStyle.Solid });
        store.Save(new AppSettings { BarBackground = BarBackgroundStyle.Transparent });
        store.Save(new AppSettings { BarBackground = BarBackgroundStyle.Transparent });

        Assert.Equal(BarBackgroundStyle.Solid, new SettingsStore(store.BackupPath).Load().BarBackground);
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }
}
