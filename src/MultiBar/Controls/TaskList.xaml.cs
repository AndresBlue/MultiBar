using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using ManagedShell.Interop;
using MultiBar.Tasks;
using MultiBar.Theming;

namespace MultiBar.Controls;

/// <summary>
/// The app buttons of one bar.
/// </summary>
public partial class TaskList : UserControl
{
    private readonly DispatcherTimer _showThumbnailsTimer = new();
    private readonly DispatcherTimer _hideThumbnailsTimer = new() { Interval = TimeSpan.FromMilliseconds(300) };
    private ThumbnailFlyout? _thumbnails;
    private FrameworkElement? _hoverButton;
    private FrameworkElement? _clickedButton;

    public TaskList()
    {
        InitializeComponent();
        _showThumbnailsTimer.Tick += (_, _) =>
        {
            _showThumbnailsTimer.Stop();
            ShowThumbnails();
        };
        _hideThumbnailsTimer.Tick += (_, _) =>
        {
            _hideThumbnailsTimer.Stop();
            if (_thumbnails?.IsMouseOver != true && _hoverButton?.IsMouseOver != true)
            {
                HideThumbnails();
            }
        };
    }

    /// <summary>Show window previews when hovering a running app (otherwise a tooltip lists its windows).</summary>
    public bool ThumbnailsEnabled { get; set; } = true;

    private TaskListViewModel? ViewModel => DataContext as TaskListViewModel;

    private static TaskGroupViewModel? GroupOf(object sender) => (sender as FrameworkElement)?.DataContext as TaskGroupViewModel;

    private void TaskButton_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement button && GroupOf(sender) is TaskGroupViewModel group)
        {
            group.ButtonRectProvider = () => ScreenRectOf(button);
        }
    }

    private void TaskButton_Unloaded(object sender, RoutedEventArgs e)
    {
        if (GroupOf(sender) is TaskGroupViewModel group)
        {
            group.ButtonRectProvider = null;
        }
    }

    private static NativeMethods.ShortRect? ScreenRectOf(FrameworkElement element)
    {
        if (!element.IsLoaded || PresentationSource.FromVisual(element) == null)
        {
            return null;
        }

        Point topLeft = element.PointToScreen(new Point(0, 0));
        Point bottomRight = element.PointToScreen(new Point(element.ActualWidth, element.ActualHeight));
        return new NativeMethods.ShortRect((short)topLeft.X, (short)topLeft.Y, (short)bottomRight.X, (short)bottomRight.Y);
    }

    private void TaskButton_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        GroupOf(sender)?.RecordPressState();

        // Clicking a button closes its previews, which stay away until the mouse leaves it (as on Windows)
        _clickedButton = sender as FrameworkElement;
        _showThumbnailsTimer.Stop();
        HideThumbnails();
    }

    private void TaskButton_MouseEnter(object sender, MouseEventArgs e)
    {
        if (sender is not FrameworkElement button || GroupOf(sender) is not TaskGroupViewModel group)
        {
            return;
        }

        _hoverButton = button;
        _hideThumbnailsTimer.Stop();

        // Running apps show previews instead of a tooltip
        bool previews = ThumbnailsEnabled && group.IsRunning;
        ToolTipService.SetIsEnabled(button, !previews);
        if (!previews)
        {
            HideThumbnails();
            return;
        }

        if (_thumbnails?.IsVisible == true)
        {
            // Already showing previews: move them to this button right away
            ShowThumbnails();
        }
        else
        {
            _showThumbnailsTimer.Interval = HoverTime;
            _showThumbnailsTimer.Start();
        }
    }

    private void TaskButton_MouseLeave(object sender, MouseEventArgs e)
    {
        if (sender == _clickedButton)
        {
            _clickedButton = null;
        }

        _showThumbnailsTimer.Stop();
        if (_thumbnails?.IsVisible == true)
        {
            _hideThumbnailsTimer.Start();
        }
    }

    private void TaskButton_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        _showThumbnailsTimer.Stop();
        HideThumbnails();
    }

    /// <summary>
    /// Development aid (MultiBar --debug): shows or hides the previews of the first running app without the mouse.
    /// </summary>
    internal void DebugToggleThumbnails()
    {
        if (_thumbnails?.IsVisible == true)
        {
            HideThumbnails();
            return;
        }

        foreach (object item in Buttons.Items)
        {
            if (item is TaskGroupViewModel { IsRunning: true } &&
                Buttons.ItemContainerGenerator.ContainerFromItem(item) is ContentPresenter presenter &&
                presenter.ContentTemplate?.FindName("TaskButton", presenter) is FrameworkElement button)
            {
                ShowThumbnails(button, requireHover: false);
                return;
            }
        }
    }

    private void ShowThumbnails() => ShowThumbnails(_hoverButton, requireHover: true);

    private void ShowThumbnails(FrameworkElement? button, bool requireHover)
    {
        if (button == null || (requireHover && (button == _clickedButton || !button.IsMouseOver)) || GroupOf(button) is not TaskGroupViewModel group ||
            !group.IsRunning || ScreenRectOf(button) is not NativeMethods.ShortRect rect ||
            Window.GetWindow(this) is not Window bar)
        {
            return;
        }

        if (_thumbnails != null && _thumbnails.IsLightTheme != ThemeService.IsLightTheme)
        {
            // The DWM backdrop follows the theme it was created with
            _thumbnails.Close();
            _thumbnails = null;
        }

        if (_thumbnails == null)
        {
            IntPtr barHandle = new WindowInteropHelper(bar).Handle;
            _thumbnails = new ThumbnailFlyout(barHandle, System.Windows.Forms.Screen.FromHandle(barHandle).Bounds);
            _thumbnails.MouseEnter += (_, _) => _hideThumbnailsTimer.Stop();
            _thumbnails.MouseLeave += (_, _) => _hideThumbnailsTimer.Start();
            _thumbnails.ItemInvoked += (_, _) => HideThumbnails();
        }

        NativeMethods.GetWindowRect(new WindowInteropHelper(bar).Handle, out NativeMethods.Rect barRect);
        _thumbnails.ShowFor(group, (rect.Left + rect.Right) / 2, barRect.Top);
    }

    private void HideThumbnails()
    {
        if (_thumbnails?.IsVisible == true)
        {
            _thumbnails.HideFlyout();
        }
    }

    /// <summary>Closes the preview window (the bar is closing).</summary>
    public void CloseThumbnails()
    {
        _showThumbnailsTimer.Stop();
        _hideThumbnailsTimer.Stop();
        _thumbnails?.Close();
        _thumbnails = null;
    }

    /// <summary>How long the mouse rests on a button before previews appear (Windows' ExtendedUIHoverTime).</summary>
    private static TimeSpan HoverTime
    {
        get
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced");
            return key?.GetValue("ExtendedUIHoverTime") is int ms && ms > 0
                ? TimeSpan.FromMilliseconds(ms)
                : TimeSpan.FromMilliseconds(400);
        }
    }

    private void TaskButton_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel != null)
        {
            GroupOf(sender)?.Activate(ViewModel.HMonitor);
        }
    }

    private void TaskButton_PreviewMouseUp(object sender, MouseButtonEventArgs e)
    {
        // Middle click opens another instance, like on the Windows taskbar
        if (e.ChangedButton == MouseButton.Middle && ViewModel != null)
        {
            GroupOf(sender)?.Launch(ViewModel.HMonitor);
            e.Handled = true;
        }
    }

    private void NewInstanceMenuItem_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel != null)
        {
            GroupOf(sender)?.Launch(ViewModel.HMonitor);
        }
    }

    private void PinMenuItem_Click(object sender, RoutedEventArgs e)
    {
        if (GroupOf(sender) is TaskGroupViewModel group)
        {
            ViewModel?.Pin(group);
        }
    }

    private void UnpinMenuItem_Click(object sender, RoutedEventArgs e)
    {
        if (GroupOf(sender) is TaskGroupViewModel group)
        {
            ViewModel?.Unpin(group);
        }
    }

    private void CloseMenuItem_Click(object sender, RoutedEventArgs e)
    {
        GroupOf(sender)?.CloseAll();
    }
}
