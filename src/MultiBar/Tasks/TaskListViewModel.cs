using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows.Data;
using ManagedShell.Common.Logging;
using ManagedShell.WindowsTasks;
using MultiBar.Core.Settings;
using MultiBar.Core.Tasks;

namespace MultiBar.Tasks;

/// <summary>
/// The buttons of one bar: this monitor's pinned apps (in pin order), then other apps with windows on this monitor.
/// </summary>
public sealed class TaskListViewModel : IDisposable
{
    private readonly ICollectionView _windows;
    private readonly IntPtr _hMonitor;
    private readonly MonitorSettings _monitorSettings;
    private readonly Action _saveSettings;
    private readonly LaunchTracker? _launchTracker;

    // Reading a shortcut's AUMID touches the disk, so pin keys are resolved once
    private readonly Dictionary<PinnedItem, string> _pinKeys = new(ReferenceEqualityComparer.Instance);

    public TaskListViewModel(ManagedShell.WindowsTasks.Tasks tasks, IntPtr hMonitor, MonitorSettings monitorSettings,
        Action saveSettings, LaunchTracker? launchTracker)
    {
        _hMonitor = hMonitor;
        _monitorSettings = monitorSettings;
        _saveSettings = saveSettings;
        _launchTracker = launchTracker;

        // Each bar gets its own live view; ManagedShell re-filters it when a window's HMonitor or visibility changes
        _windows = tasks.CreateGroupedWindowsCollection();
        _windows.Filter = IsOnThisMonitor;
        _windows.CollectionChanged += Windows_CollectionChanged;

        Rebuild();
    }

    public IntPtr HMonitor => _hMonitor;

    public ObservableCollection<TaskGroupViewModel> Groups { get; } = new();

    public bool HasPins => _monitorSettings.Pins.Count > 0;

    public void Pin(TaskGroupViewModel group)
    {
        if (group.IsPinned || group.Windows.FirstOrDefault() is not ApplicationWindow window)
        {
            return;
        }

        PinnedItem pin = PinResolver.FromRunningApp(group.KeyAppId ?? window.AppUserModelID, window.WinFileName, group.AppName);
        _pinKeys[pin] = group.Key;
        _monitorSettings.Pins.Add(pin);
        SaveAndRebuild();
    }

    public void Unpin(TaskGroupViewModel group)
    {
        if (group.Pin is PinnedItem pin)
        {
            _monitorSettings.Pins.Remove(pin);
            _pinKeys.Remove(pin);
            SaveAndRebuild();
        }
    }

    /// <summary>
    /// Pins items dropped on the bar, skipping apps that are already pinned.
    /// </summary>
    public void PinItems(IEnumerable<PinnedItem> pins)
    {
        AddPins(pins);
    }

    /// <summary>
    /// Copies Windows' own taskbar pins to this bar.
    /// </summary>
    public int ImportWindowsPins()
    {
        return AddPins(PinResolver.ReadWindowsTaskbarPins());
    }

    private int AddPins(IEnumerable<PinnedItem> candidates)
    {
        var existingKeys = new HashSet<string>(_monitorSettings.Pins.Select(KeyOf));
        int added = 0;

        foreach (PinnedItem pin in candidates)
        {
            if (existingKeys.Add(KeyOf(pin)))
            {
                _monitorSettings.Pins.Add(pin);
                added++;
            }
        }

        if (added > 0)
        {
            SaveAndRebuild();
        }

        return added;
    }

    private string KeyOf(PinnedItem pin)
    {
        if (!_pinKeys.TryGetValue(pin, out string? key))
        {
            key = PinResolver.GetGroupKey(pin) ?? $"pin:{Guid.NewGuid():N}";
            _pinKeys[pin] = key;
        }

        return key;
    }

    private void SaveAndRebuild()
    {
        try
        {
            _saveSettings();
        }
        catch (IOException e)
        {
            ShellLogger.Error("TaskList: Unable to save pins", e);
        }

        Rebuild();
    }

    private bool IsOnThisMonitor(object item)
    {
        return item is ApplicationWindow window && window.ShowInTaskbar && window.HMonitor == _hMonitor;
    }

    private void Windows_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        Rebuild();
    }

    private void Rebuild()
    {
        // Windows per app, in the order they appeared, so buttons keep their place like on the Windows taskbar
        var running = _windows.Cast<ApplicationWindow>()
            .GroupBy(w => w.Category ?? $"hwnd:{w.Handle}")
            .ToDictionary(g => g.Key, g => (IReadOnlyList<ApplicationWindow>)g.ToList());

        var desired = new List<(string Key, PinnedItem? Pin, IReadOnlyList<ApplicationWindow> Windows)>();
        var pinnedKeys = new HashSet<string>();

        foreach (PinnedItem pin in _monitorSettings.Pins)
        {
            string key = KeyOf(pin);
            if (pinnedKeys.Add(key))
            {
                desired.Add((key, pin, running.TryGetValue(key, out var windows) ? windows : Array.Empty<ApplicationWindow>()));
            }
        }

        foreach ((string key, IReadOnlyList<ApplicationWindow> windows) in running)
        {
            if (!pinnedKeys.Contains(key))
            {
                desired.Add((key, null, windows));
            }
        }

        var desiredKeys = new HashSet<string>(desired.Select(d => d.Key));
        foreach (TaskGroupViewModel stale in Groups.Where(g => !desiredKeys.Contains(g.Key)).ToList())
        {
            stale.Dispose();
            Groups.Remove(stale);
        }

        for (int i = 0; i < desired.Count; i++)
        {
            (string key, PinnedItem? pin, IReadOnlyList<ApplicationWindow> windows) = desired[i];

            TaskGroupViewModel? group = Groups.FirstOrDefault(g => g.Key == key);
            if (group == null)
            {
                group = new TaskGroupViewModel(key);
                group.Launched += Group_Launched;
                Groups.Insert(i, group);
            }
            else if (Groups.IndexOf(group) != i)
            {
                Groups.Move(Groups.IndexOf(group), i);
            }

            group.Pin = pin;
            group.SetWindows(windows);
        }
    }

    private List<ApplicationWindow> _minimizedByShowDesktop = new();

    /// <summary>
    /// "Show desktop" for this monitor only: minimizes its windows, and restores them on the next click.
    /// </summary>
    public void ToggleShowDesktop()
    {
        List<ApplicationWindow> open = _windows.Cast<ApplicationWindow>().Where(w => !w.IsMinimized && w.CanMinimize).ToList();

        if (open.Count > 0)
        {
            foreach (ApplicationWindow window in open)
            {
                window.Minimize();
            }

            _minimizedByShowDesktop = open;
            return;
        }

        foreach (ApplicationWindow window in _minimizedByShowDesktop.Where(w => w.IsMinimized))
        {
            window.Restore();
        }

        _minimizedByShowDesktop.Clear();
    }

    private void Group_Launched(object? sender, IntPtr hMonitor)
    {
        if (sender is TaskGroupViewModel group)
        {
            _launchTracker?.Track(group.Key, hMonitor);
        }
    }

    public void Dispose()
    {
        _windows.CollectionChanged -= Windows_CollectionChanged;
        if (_windows is ListCollectionView view)
        {
            view.DetachFromSourceCollection();
        }

        foreach (TaskGroupViewModel group in Groups)
        {
            group.Dispose();
        }

        Groups.Clear();
    }
}
