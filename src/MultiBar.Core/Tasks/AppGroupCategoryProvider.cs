using ManagedShell.WindowsTasks;

namespace MultiBar.Core.Tasks;

/// <summary>
/// Gives each window a category equal to its <see cref="AppIdentity"/> group key, so ManagedShell's grouped
/// collection groups windows per app, like Windows 11's combined taskbar buttons.
/// </summary>
public sealed class AppGroupCategoryProvider : ITaskCategoryProvider
{
    private TaskCategoryChangeDelegate? _changeDelegate;

    public string GetCategory(ApplicationWindow window)
    {
        // Unidentifiable windows get their own group rather than being merged together
        return AppIdentity.GetWindowGroupKey(window.Handle, window.AppUserModelID, window.WinFileName) ?? $"hwnd:{window.Handle}";
    }

    public void SetCategoryChangeDelegate(TaskCategoryChangeDelegate changeDelegate)
    {
        _changeDelegate = changeDelegate;
    }

    /// <summary>
    /// Asks ManagedShell to recompute every window's category.
    /// </summary>
    public void Refresh() => _changeDelegate?.Invoke();

    public void Dispose()
    {
        _changeDelegate = null;
    }
}
