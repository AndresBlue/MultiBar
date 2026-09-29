using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows.Data;
using ManagedShell.WindowsTasks;

namespace MultiBar.Tasks;

/// <summary>
/// The buttons of one bar: windows on that bar's monitor, grouped per app.
/// </summary>
public sealed class TaskListViewModel : IDisposable
{
    private readonly ICollectionView _windows;
    private readonly IntPtr _hMonitor;

    public TaskListViewModel(ManagedShell.WindowsTasks.Tasks tasks, IntPtr hMonitor)
    {
        _hMonitor = hMonitor;

        // Each bar gets its own live view; ManagedShell re-filters it when a window's HMonitor or visibility changes
        _windows = tasks.CreateGroupedWindowsCollection();
        _windows.Filter = IsOnThisMonitor;
        _windows.CollectionChanged += Windows_CollectionChanged;

        Rebuild();
    }

    public IntPtr HMonitor => _hMonitor;

    public ObservableCollection<TaskGroupViewModel> Groups { get; } = new();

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
        // Group in the order windows appear, so buttons keep their place like on the Windows taskbar
        var current = _windows.Cast<ApplicationWindow>()
            .GroupBy(w => w.Category ?? $"hwnd:{w.Handle}")
            .ToDictionary(g => g.Key, g => (IReadOnlyList<ApplicationWindow>)g.ToList());

        foreach (TaskGroupViewModel stale in Groups.Where(g => !current.ContainsKey(g.Key)).ToList())
        {
            stale.Dispose();
            Groups.Remove(stale);
        }

        foreach ((string key, IReadOnlyList<ApplicationWindow> windows) in current)
        {
            TaskGroupViewModel? group = Groups.FirstOrDefault(g => g.Key == key);
            if (group == null)
            {
                group = new TaskGroupViewModel(key);
                Groups.Add(group);
            }

            group.SetWindows(windows);
        }

        ManagedShell.Common.Logging.ShellLogger.Debug(
            $"TaskList[{_hMonitor}]: {string.Join(", ", Groups.Select(g => $"{g.AppName}({g.Windows.Count})"))}");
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
