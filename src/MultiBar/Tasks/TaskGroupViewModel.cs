using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Media;
using ManagedShell.Interop;
using ManagedShell.WindowsTasks;
using System.Windows.Threading;
using MultiBar.Core.Services;
using MultiBar.Core.Tasks;

namespace MultiBar.Tasks;

/// <summary>
/// One taskbar button: every window of one app on one monitor, combined like Windows 11 does by default.
/// </summary>
public sealed class TaskGroupViewModel : INotifyPropertyChanged, IDisposable
{
    public TaskGroupViewModel(string key)
    {
        Key = key;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Group key from <see cref="MultiBar.Core.Tasks.AppIdentity"/>.</summary>
    public string Key { get; }

    public ObservableCollection<ApplicationWindow> Windows { get; } = new();

    /// <summary>
    /// The app's icon (as Windows shows it), falling back to a window icon until it is resolved.
    /// </summary>
    public ImageSource? Icon => _appIcon ?? Windows.Select(w => w.Icon).FirstOrDefault(i => i != null);

    /// <summary>
    /// Returns this button's screen rectangle, so minimize/restore animations go to the right bar.
    /// Set by the view when the button is created.
    /// </summary>
    public Func<NativeMethods.ShortRect?>? ButtonRectProvider { get; set; }

    private ImageSource? _appIcon;
    private bool _appIconRequested;

    public ImageSource? OverlayIcon => Windows.Select(w => w.OverlayIcon).FirstOrDefault(i => i != null);

    public string AppName
    {
        get
        {
            ApplicationWindow? first = Windows.FirstOrDefault();
            if (first == null)
            {
                return string.Empty;
            }

            string description = first.WinFileDescription;
            return string.IsNullOrWhiteSpace(description) ? first.Title : description;
        }
    }

    public string ToolTip => Windows.Count switch
    {
        0 => AppName,
        1 => Windows[0].Title,
        _ => string.Join(Environment.NewLine, Windows.Select(w => w.Title))
    };

    public bool IsRunning => Windows.Count > 0;

    public bool IsActive => Windows.Any(w => w.State == ApplicationWindow.WindowState.Active);

    public bool IsFlashing => !IsActive && Windows.Any(w => w.State == ApplicationWindow.WindowState.Flashing);

    public bool HasMultipleWindows => Windows.Count > 1;

    /// <summary>Progress of the first window reporting any, as Windows shows it.</summary>
    public NativeMethods.TBPFLAG ProgressState =>
        Windows.Select(w => w.ProgressState).FirstOrDefault(s => s != NativeMethods.TBPFLAG.TBPF_NOPROGRESS);

    /// <summary>0..1; ITaskbarList progress arrives scaled to 0..65535.</summary>
    public double ProgressFraction
    {
        get
        {
            ApplicationWindow? window = Windows.FirstOrDefault(w => w.ProgressState != NativeMethods.TBPFLAG.TBPF_NOPROGRESS);
            return window == null ? 0 : Math.Clamp(window.ProgressValue / 65535.0, 0, 1);
        }
    }

    /// <summary>
    /// Replaces the windows in this group, keeping change notifications in sync.
    /// </summary>
    public void SetWindows(IReadOnlyList<ApplicationWindow> windows)
    {
        foreach (ApplicationWindow removed in Windows.Except(windows).ToList())
        {
            Detach(removed);
            Windows.Remove(removed);
        }

        foreach (ApplicationWindow added in windows.Except(Windows).ToList())
        {
            added.PropertyChanged += Window_PropertyChanged;
            added.GetButtonRect += Window_GetButtonRect;
            Windows.Add(added);
        }

        RequestAppIcon();
        RaiseAll();
    }

    private void RequestAppIcon()
    {
        ApplicationWindow? window = Windows.FirstOrDefault();
        if (_appIconRequested || window == null)
        {
            return;
        }

        _appIconRequested = true;
        Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
        AppIconResolver.GetIconAsync(Key, window.AppUserModelID, window.WinFileName).ContinueWith(task =>
        {
            if (task.Status == TaskStatus.RanToCompletion && task.Result != null)
            {
                dispatcher.BeginInvoke(() =>
                {
                    _appIcon = task.Result;
                    OnPropertyChanged(nameof(Icon));
                });
            }
        }, TaskScheduler.Default);
    }

    private void Window_GetButtonRect(ref NativeMethods.ShortRect rect)
    {
        if (ButtonRectProvider?.Invoke() is NativeMethods.ShortRect buttonRect)
        {
            rect = buttonRect;
        }
    }

    private void Detach(ApplicationWindow window)
    {
        window.PropertyChanged -= Window_PropertyChanged;
        window.GetButtonRect -= Window_GetButtonRect;
    }

    /// <summary>
    /// Remembers which window was active when the mouse went down. Clicking the bar can take the focus away
    /// before the click completes, so <see cref="Activate"/> uses this instead of the current state.
    /// </summary>
    public void RecordPressState()
    {
        _activeAtPress = Windows.FirstOrDefault(w => w.State == ApplicationWindow.WindowState.Active);
    }

    private ApplicationWindow? _activeAtPress;

    /// <summary>
    /// Click on the button: toggle a single window, or cycle through several.
    /// </summary>
    public void Activate()
    {
        ApplicationWindow? activeAtPress = _activeAtPress;
        _activeAtPress = null;

        if (Windows.Count == 0)
        {
            return;
        }

        if (Windows.Count == 1)
        {
            ApplicationWindow window = Windows[0];
            if (window == activeAtPress && window.CanMinimize)
            {
                window.Minimize();
            }
            else
            {
                window.BringToFront();
            }

            return;
        }

        // Several windows: bring up the one after the active one, or the first if none was active
        int active = activeAtPress == null ? -1 : Windows.IndexOf(activeAtPress);
        Windows[(active + 1) % Windows.Count].BringToFront();
    }

    /// <summary>
    /// Middle click or "open new window": start another instance of the app.
    /// </summary>
    public void LaunchNewInstance(IntPtr hMonitor)
    {
        ApplicationWindow? window = Windows.FirstOrDefault();
        if (window == null)
        {
            return;
        }

        if (window.IsUWP && !string.IsNullOrEmpty(window.AppUserModelID))
        {
            AppLauncher.LaunchPackagedApp(window.AppUserModelID);
        }
        else
        {
            AppLauncher.LaunchPath(window.WinFileName, null, hMonitor);
        }
    }

    public void CloseAll()
    {
        foreach (ApplicationWindow window in Windows.ToList())
        {
            window.Close();
        }
    }

    private void Window_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(ApplicationWindow.Icon):
                OnPropertyChanged(nameof(Icon));
                break;
            case nameof(ApplicationWindow.OverlayIcon):
                OnPropertyChanged(nameof(OverlayIcon));
                break;
            case nameof(ApplicationWindow.Title):
                OnPropertyChanged(nameof(ToolTip));
                break;
            case nameof(ApplicationWindow.State):
                OnPropertyChanged(nameof(IsActive));
                OnPropertyChanged(nameof(IsFlashing));
                break;
            case nameof(ApplicationWindow.ProgressState):
            case nameof(ApplicationWindow.ProgressValue):
                OnPropertyChanged(nameof(ProgressState));
                OnPropertyChanged(nameof(ProgressFraction));
                break;
        }
    }

    private void RaiseAll()
    {
        OnPropertyChanged(string.Empty);
    }

    private void OnPropertyChanged([CallerMemberName] string? name = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    public void Dispose()
    {
        foreach (ApplicationWindow window in Windows)
        {
            Detach(window);
        }

        Windows.Clear();
        ButtonRectProvider = null;
    }
}
