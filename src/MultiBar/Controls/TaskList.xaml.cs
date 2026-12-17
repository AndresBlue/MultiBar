using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using ManagedShell.Interop;
using MultiBar.Core.Tasks;
using MultiBar.Tasks;
using MultiBar.Theming;

namespace MultiBar.Controls;

/// <summary>
/// The app buttons of one bar.
/// </summary>
public partial class TaskList : UserControl
{
    /// <summary>How long open previews stay after the mouse leaves both the button and the previews.</summary>
    private static readonly TimeSpan LingerTime = TimeSpan.FromMilliseconds(500);

    /// <summary>How long the mouse rests on another app before open previews switch to it.</summary>
    private static readonly TimeSpan SwitchTime = TimeSpan.FromMilliseconds(250);

    /// <summary>Slack (DIP) on each side of the previews when judging whether the mouse is heading to them.</summary>
    private const double AimSlack = 24;

    private readonly DispatcherTimer _showThumbnailsTimer = new();
    private readonly DispatcherTimer _hideThumbnailsTimer = new() { Interval = LingerTime };
    private ThumbnailFlyout? _thumbnails;
    private FrameworkElement? _hoverButton;
    private FrameworkElement? _clickedButton;

    /// <summary>The button whose previews are open.</summary>
    private FrameworkElement? _previewButton;

    /// <summary>Where the mouse last was on <see cref="_previewButton"/> (screen pixels); null once it reached the previews.</summary>
    private Point? _aimOrigin;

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
            if (_thumbnails?.IsMouseOver != true && _previewButton?.IsMouseOver != true)
            {
                HideThumbnails();
            }
        };
    }

    /// <summary>Show window previews when hovering a running app (otherwise a tooltip lists its windows).</summary>
    public bool ThumbnailsEnabled { get; set; } = true;

    /// <summary>The elements laid out for each app button, in order (for layout animations).</summary>
    public IEnumerable<FrameworkElement> ButtonContainers
    {
        get
        {
            foreach (object item in Buttons.Items)
            {
                if (Buttons.ItemContainerGenerator.ContainerFromItem(item) is FrameworkElement container)
                {
                    yield return container;
                }
            }
        }
    }

    private TaskListViewModel? ViewModel => DataContext as TaskListViewModel;

    private static TaskGroupViewModel? GroupOf(object sender) => (sender as FrameworkElement)?.DataContext as TaskGroupViewModel;

    private void TaskButton_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement button || GroupOf(sender) is not TaskGroupViewModel group)
        {
            return;
        }

        group.ButtonRectProvider = () => ScreenRectOf(button);

        // New buttons pop in. Once per app: a button that is dragged to another place is loaded again
        if (!group.HasAppeared && button is ContentControl { Content: FrameworkElement content })
        {
            group.HasAppeared = true;
            var scale = new ScaleTransform(0.6, 0.6);
            var ease = (IEasingFunction)FindResource("SmoothEase");
            content.RenderTransform = scale;
            content.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(200)));
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(300)) { EasingFunction = ease });
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(300)) { EasingFunction = ease });
        }
    }

    // ---- Dragging a button along the bar to put it somewhere else, like on the Windows taskbar ----

    /// <summary>How far (DIP) the mouse moves with the button down before the button starts following it.</summary>
    private const double DragThreshold = 6;

    private FrameworkElement? _pressedContainer;
    private Point _pressPoint;
    private bool _dragging;
    private List<FrameworkElement> _dragContainers = new();
    private int _dragIndex;
    private int _dropIndex;
    private double _slotWidth;

    private FrameworkElement? ContainerOf(object button) =>
        GroupOf(button) is TaskGroupViewModel group ? Buttons.ItemContainerGenerator.ContainerFromItem(group) as FrameworkElement : null;

    private void TaskButton_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed)
        {
            _pressedContainer = null;
        }

        if (_dragging || _pressedContainer == null || Math.Abs(e.GetPosition(this).X - _pressPoint.X) < DragThreshold)
        {
            return;
        }

        _dragContainers = ButtonContainers.ToList();
        _dragIndex = _dragContainers.IndexOf(_pressedContainer);
        if (_dragIndex < 0)
        {
            _pressedContainer = null;
            return;
        }

        _dropIndex = _dragIndex;
        _slotWidth = _pressedContainer.ActualWidth;
        _dragging = true;
        Panel.SetZIndex(_pressedContainer, 1);

        // Taking the mouse from the button also keeps the drag from ending in a click
        CaptureMouse();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!_dragging || _pressedContainer == null)
        {
            return;
        }

        // The button follows the mouse, within the row of buttons
        int last = _dragContainers.Count - 1;
        double offset = Math.Clamp(e.GetPosition(this).X - _pressPoint.X, -_dragIndex * _slotWidth, (last - _dragIndex) * _slotWidth);
        SlideAnimator.SetOffset(_pressedContainer, offset);

        int dropIndex = Math.Clamp((int)Math.Round(_dragIndex + offset / _slotWidth), 0, last);
        if (dropIndex == _dropIndex)
        {
            return;
        }

        // The buttons it passes over step aside to show where it would land
        _dropIndex = dropIndex;
        for (int i = 0; i <= last; i++)
        {
            if (i != _dragIndex)
            {
                double aside = _dragIndex < i && i <= dropIndex ? -_slotWidth
                    : dropIndex <= i && i < _dragIndex ? _slotWidth
                    : 0;
                SlideAnimator.SlideTo(_dragContainers[i], aside);
            }
        }
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        _pressedContainer = _dragging ? _pressedContainer : null;
        if (_dragging)
        {
            EndDrag(drop: true);
            e.Handled = true;
        }
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        // LostMouseCapture bubbles: the button losing the mouse to us when the drag starts arrives here too
        if (_dragging && e.OriginalSource == this)
        {
            // Something else took the mouse (Alt+Tab, a dialog): put everything back
            EndDrag(drop: false);
        }
    }

    private void EndDrag(bool drop)
    {
        FrameworkElement? container = _pressedContainer;
        _dragging = false;
        _pressedContainer = null;
        ReleaseMouseCapture();

        if (container == null)
        {
            return;
        }

        Panel.SetZIndex(container, 0);

        if (drop && _dropIndex != _dragIndex && ViewModel != null && container.DataContext is TaskGroupViewModel group)
        {
            // The layout animation settles every button from where it is drawn now into its new place
            ViewModel.Move(group, _dropIndex);
        }
        else
        {
            foreach (FrameworkElement element in _dragContainers)
            {
                SlideAnimator.SlideTo(element, 0);
            }
        }

        _dragContainers = new List<FrameworkElement>();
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
        _pressedContainer = ContainerOf(sender);
        _pressPoint = e.GetPosition(this);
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

        // Running apps show previews instead of a tooltip
        bool previews = ThumbnailsEnabled && group.IsRunning;
        ToolTipService.SetIsEnabled(button, !previews);

        if (_thumbnails?.IsOpen != true)
        {
            if (previews)
            {
                _showThumbnailsTimer.Interval = HoverTime;
                _showThumbnailsTimer.Start();
            }

            return;
        }

        if (button == _previewButton)
        {
            // Back on the button whose previews are open
            _showThumbnailsTimer.Stop();
            _hideThumbnailsTimer.Stop();
        }
        else if (previews)
        {
            // Another running app: its previews replace the open ones only if the mouse stays on it,
            // so crossing it on the way to the open previews doesn't switch them
            _hideThumbnailsTimer.Stop();
            _showThumbnailsTimer.Interval = SwitchTime;
            _showThumbnailsTimer.Start();
        }

        // Over a button without previews, the open ones time out (the mouse left them or their button to get here)
    }

    private void TaskButton_MouseMove(object sender, MouseEventArgs e)
    {
        if (_thumbnails?.IsOpen != true)
        {
            return;
        }

        Point position = PointToScreen(e.GetPosition(this));
        if (sender == _previewButton)
        {
            _aimOrigin = position;
        }
        else if (_showThumbnailsTimer.IsEnabled && _aimOrigin is Point origin && IsHeadingToPreviews(origin, position))
        {
            // Still on its way to the open previews: don't switch while it keeps moving towards them
            _showThumbnailsTimer.Stop();
            _showThumbnailsTimer.Start();
        }
    }

    /// <summary>
    /// Whether the mouse, now at <paramref name="position"/>, is travelling from the previewed button to the open
    /// previews (screen pixels).
    /// </summary>
    private bool IsHeadingToPreviews(Point origin, Point position)
    {
        if (_thumbnails == null)
        {
            return false;
        }

        NativeMethods.Rect previews = _thumbnails.ScreenBounds;
        return PreviewAim.IsHeadingToPreviews(origin.X, origin.Y, position.X, position.Y,
            previews.Left, previews.Right, previews.Bottom, AimSlack * VisualTreeHelper.GetDpi(this).DpiScaleX);
    }

    private void TaskButton_MouseLeave(object sender, MouseEventArgs e)
    {
        if (sender == _clickedButton)
        {
            _clickedButton = null;
        }

        _showThumbnailsTimer.Stop();
        if (_thumbnails?.IsOpen == true)
        {
            // Give the mouse time to reach the previews, or to come back
            _hideThumbnailsTimer.Stop();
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
        if (_thumbnails?.IsOpen == true)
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
            _thumbnails.MouseEnter += (_, _) =>
            {
                // Reached the previews: they stay, and coming back down from them is no longer "heading to them"
                _hideThumbnailsTimer.Stop();
                _showThumbnailsTimer.Stop();
                _aimOrigin = null;
            };
            _thumbnails.MouseLeave += (_, _) =>
            {
                _hideThumbnailsTimer.Stop();
                _hideThumbnailsTimer.Start();
            };
            _thumbnails.ItemInvoked += (_, _) => HideThumbnails();
        }

        NativeMethods.GetWindowRect(new WindowInteropHelper(bar).Handle, out NativeMethods.Rect barRect);
        _hideThumbnailsTimer.Stop();
        _previewButton = button;
        _aimOrigin = button.IsMouseOver ? PointToScreen(Mouse.GetPosition(this)) : null;
        _thumbnails.ShowFor(group, (rect.Left + rect.Right) / 2, barRect.Top);
    }

    private void HideThumbnails()
    {
        _hideThumbnailsTimer.Stop();
        _previewButton = null;
        _aimOrigin = null;
        if (_thumbnails?.IsOpen == true)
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
        if (e.ChangedButton == MouseButton.Left && !_dragging)
        {
            // A plain click: nothing to drag any more
            _pressedContainer = null;
        }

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
