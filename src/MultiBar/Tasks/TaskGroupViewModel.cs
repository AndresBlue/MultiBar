using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Media;
using System.Windows.Threading;
using ManagedShell.Interop;
using ManagedShell.WindowsTasks;
using MultiBar.Core.Services;
using MultiBar.Core.Settings;
using MultiBar.Core.Tasks;

namespace MultiBar.Tasks;

/// <summary>
/// One taskbar button: a pinned app and/or every window of one app on one monitor, combined like
/// Windows 11 does by default.
/// </summary>
public sealed class TaskGroupViewModel : INotifyPropertyChanged, IDisposable
{
    private ImageSource? _appIcon;
    private bool _appIconRequested;
    private PinnedItem? _pin;
    private ApplicationWindow? _activeAtPress;

    private readonly int _iconPixels;

    /// <param name="iconPixels">Device pixels the button's icon is drawn at on this bar's monitor.</param>
    public TaskGroupViewModel(string key, int iconPixels)
    {
        Key = key;
        _iconPixels = iconPixels;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Raised when this button starts the app, so its first window can be kept on this bar's monitor.</summary>
    public event EventHandler<IntPtr>? Launched;

    /// <summary>Group key from <see cref="AppIdentity"/>.</summary>
    public string Key { get; }

    public ObservableCollection<ApplicationWindow> Windows { get; } = new();

    /// <summary>The pin behind this button on this bar, if it is pinned.</summary>
    public PinnedItem? Pin
    {
        get => _pin;
        set
        {
            if (_pin == value)
            {
                return;
            }

            _pin = value;
            RequestAppIcon();
            RaiseAll();
        }
    }

    public bool IsPinned => _pin != null;

    /// <summary>Set once the button has played its appearing animation, so moving it doesn't play it again.</summary>
    public bool HasAppeared { get; set; }

    /// <summary>The app ID from the group key, when the app is identified by one (rather than by executable).</summary>
    public string? KeyAppId => Key.StartsWith("aumid:", StringComparison.Ordinal) ? Key.Substring("aumid:".Length) : null;

    /// <summary>
    /// The app's icon (as Windows shows it), falling back to a window icon until it is resolved.
    /// </summary>
    public ImageSource? Icon => _appIcon ?? Windows.Select(w => w.Icon).FirstOrDefault(i => i != null);

    /// <summary>
    /// Returns this button's screen rectangle, so minimize/restore animations go to the right bar.
    /// Set by the view when the button is created.
    /// </summary>
    public Func<NativeMethods.ShortRect?>? ButtonRectProvider { get; set; }

    public ImageSource? OverlayIcon => Windows.Select(w => w.OverlayIcon).FirstOrDefault(i => i != null);

    public string AppName
    {
        get
        {
            ApplicationWindow? first = Windows.FirstOrDefault();
            if (first == null)
            {
                return _pin?.DisplayName ?? string.Empty;
            }

            string description = first.WinFileDescription;
            if (!string.IsNullOrWhiteSpace(description))
            {
                return description;
            }

            return _pin?.DisplayName ?? first.Title;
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
        bool changed = false;

        foreach (ApplicationWindow removed in Windows.Except(windows).ToList())
        {
            Detach(removed);
            Windows.Remove(removed);
            changed = true;
        }

        foreach (ApplicationWindow added in windows.Except(Windows).ToList())
        {
            added.PropertyChanged += Window_PropertyChanged;
            added.GetButtonRect += Window_GetButtonRect;
            Windows.Add(added);
            changed = true;
        }

        if (changed)
        {
            RequestAppIcon();
            RaiseAll();
        }
    }

    /// <summary>
    /// Remembers which window was active when the mouse went down. Clicking the bar can take the focus away
    /// before the click completes, so <see cref="Activate"/> uses this instead of the current state.
    /// </summary>
    public void RecordPressState()
    {
        _activeAtPress = Windows.FirstOrDefault(w => w.State == ApplicationWindow.WindowState.Active);
    }

    /// <summary>
    /// Click on the button: start a pinned app, toggle a single window, or cycle through several.
    /// </summary>
    public void Activate(IntPtr hMonitor)
    {
        ApplicationWindow? activeAtPress = _activeAtPress;
        _activeAtPress = null;

        if (Windows.Count == 0)
        {
            Launch(hMonitor);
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
    /// Starts the app (pinned, or another instance of a running one) on <paramref name="hMonitor"/>.
    /// </summary>
    public void Launch(IntPtr hMonitor)
    {
        bool started = false;

        if (_pin != null)
        {
            string? target = PinResolver.GetLaunchTarget(_pin);
            started = target != null && AppLauncher.LaunchPath(target, _pin.Arguments, hMonitor);

            // An AUMID without a Start menu entry can't be launched through AppsFolder; fall back to the exe
            if (!started && _pin.Kind == PinnedItemKind.AppUserModelId && !string.IsNullOrEmpty(_pin.Path))
            {
                started = AppLauncher.LaunchPath(_pin.Path, _pin.Arguments, hMonitor);
            }
        }
        else if (Windows.FirstOrDefault() is ApplicationWindow window)
        {
            string? appId = KeyAppId ?? window.AppUserModelID;
            if (!string.IsNullOrEmpty(appId))
            {
                started = AppLauncher.LaunchPath(@"shell:AppsFolder\" + appId, null, hMonitor);
            }

            if (!started && !window.IsUWP)
            {
                started = AppLauncher.LaunchPath(window.WinFileName, null, hMonitor);
            }
        }

        if (started)
        {
            Launched?.Invoke(this, hMonitor);
        }
    }

    public void CloseAll()
    {
        foreach (ApplicationWindow window in Windows.ToList())
        {
            window.Close();
        }
    }

    private void RequestAppIcon()
    {
        if (_appIconRequested)
        {
            return;
        }

        string? aumid;
        string? path;
        if (_pin != null)
        {
            aumid = _pin.Kind == PinnedItemKind.AppUserModelId ? _pin.AppUserModelId : null;
            path = _pin.Path;
        }
        else if (Windows.FirstOrDefault() is ApplicationWindow window)
        {
            aumid = KeyAppId ?? window.AppUserModelID;
            path = window.WinFileName;
        }
        else
        {
            return;
        }

        _appIconRequested = true;
        Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
        AppIconResolver.GetIconAsync(Key, aumid, path, _iconPixels).ContinueWith(task =>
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
        Launched = null;
    }
}
