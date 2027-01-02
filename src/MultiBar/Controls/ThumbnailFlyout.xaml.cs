using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using ManagedShell.Common.Helpers;
using ManagedShell.Interop;
using ManagedShell.WindowsTasks;
using Microsoft.Win32;
using MultiBar.Tasks;
using MultiBar.Theming;

namespace MultiBar.Controls;

/// <summary>
/// Live previews of an app's windows above its taskbar button, drawn by DWM like Windows 11's.
/// Never takes the focus, so clicking a preview doesn't change which window is active.
/// </summary>
public partial class ThumbnailFlyout : Window
{
    private const double MaxThumbnailWidth = 224;
    private const double MaxThumbnailHeight = 128;
    private const double MinCardWidth = 150;

    /// <summary>Space between the bar and the flyout (DIP), as for Windows' own taskbar flyouts.</summary>
    private const double GapAboveBar = 12;

    /// <summary>Card padding and margin around its content (DIP); must match the XAML.</summary>
    private const double CardChromeWidth = 8 + 2 + 2 * 2;

    /// <summary>Right margin of the preview slot inside the card (DIP); must match the XAML.</summary>
    private const double SlotRightMargin = 6;

    /// <summary>Outer margin of the card list (DIP); must match the XAML.</summary>
    private const double FlyoutChromeWidth = 2 * 6;

    // Animations: the window rises into place while its content and previews fade in, glides to another app's
    // button, and sinks back while fading out. (WPF refuses whole-window opacity on non-transparent windows, so the
    // acrylic itself can't fade.)
    private static readonly TimeSpan ShowTime = TimeSpan.FromMilliseconds(180);
    private static readonly TimeSpan MoveTime = TimeSpan.FromMilliseconds(200);
    private static readonly TimeSpan HideTime = TimeSpan.FromMilliseconds(110);
    private const double ShowSlide = 14;
    private const double HideSlide = 6;
    private const double SwitchOpacity = 0.35;

    private readonly ObservableCollection<ThumbnailItem> _items = new();
    private readonly DispatcherTimer _refreshTimer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private readonly DispatcherTimer _peekTimer = new();
    private readonly IntPtr _barHandle;
    private TaskGroupViewModel? _group;
    private int _anchorCenterX;
    private int _barTop;
    private ThumbnailItem? _peekCandidate;
    private bool _peeking;

    private readonly Stopwatch _animationClock = new();
    private TimeSpan _animationTime;
    private Action? _animationCompleted;
    private bool _animating;
    private bool _closing;
    private int _x, _y, _fromX, _fromY, _toX, _toY;
    private double _opacity = 1, _fromOpacity, _toOpacity;

    /// <param name="barHandle">The bar that owns the flyout (kept visible during Peek).</param>
    /// <param name="monitorBounds">Bounds of the bar's monitor in pixels, so the window starts with its DPI.</param>
    public ThumbnailFlyout(IntPtr barHandle, System.Drawing.Rectangle monitorBounds)
    {
        _barHandle = barHandle;
        InitializeComponent();
        Items.ItemsSource = _items;

        // Create the HWND on the bar's monitor (in system-DPI units until it exists), like the bar itself
        double systemScale = GetDpiForSystem() / 96.0;
        Left = (monitorBounds.Left + 16) / systemScale;
        Top = (monitorBounds.Top + 16) / systemScale;
        Width = 16;
        Height = 16;
        new WindowInteropHelper(this).EnsureHandle();

        _refreshTimer.Tick += (_, _) => Refresh();
        _peekTimer.Tick += PeekTimer_Tick;
    }

    /// <summary>Raised after a preview was clicked, so the bar can close the flyout.</summary>
    public event EventHandler? ItemInvoked;

    public TaskGroupViewModel? Group => _group;

    /// <summary>The flyout's rectangle on screen, in pixels.</summary>
    public NativeMethods.Rect ScreenBounds
    {
        get
        {
            NativeMethods.GetWindowRect(Handle, out NativeMethods.Rect rect);
            return rect;
        }
    }

    /// <summary>The theme the backdrop was created for.</summary>
    public bool IsLightTheme { get; } = ThemeService.IsLightTheme;

    private IntPtr Handle => new WindowInteropHelper(this).Handle;

    private double DpiScale => VisualTreeHelper.GetDpi(this).DpiScaleX;

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        // Tool window left out of Alt+Tab and Peek, that never activates
        WindowHelper.HideWindowFromTasks(Handle);
        int exStyle = NativeMethods.GetWindowLong(Handle, NativeMethods.WindowLongFlags.GWL_EXSTYLE);
        NativeMethods.SetWindowLong(Handle, NativeMethods.WindowLongFlags.GWL_EXSTYLE, exStyle | (int)NativeMethods.ExtendedWindowStyles.WS_EX_NOACTIVATE);

        // Acrylic like Windows' flyouts. The window opts out of WPF's Fluent theme (ThemeMode="None" in XAML), which
        // would give it Mica instead, and Mica turns flat gray on windows that aren't active.
        // (PresentationSource.FromVisual is still null here when the handle comes from EnsureHandle.)
        if (HwndSource.FromHwnd(Handle) is HwndSource source)
        {
            Win11Backdrop.ApplyAcrylic(source, !IsLightTheme);
        }
    }

    /// <summary>
    /// Shows the previews of <paramref name="group"/>'s windows, centered over <paramref name="anchorCenterX"/>
    /// and above <paramref name="barTop"/> (screen pixels).
    /// </summary>
    public void ShowFor(TaskGroupViewModel group, int anchorCenterX, int barTop)
    {
        if (_group == group && IsOpen && _anchorCenterX == anchorCenterX && _barTop == barTop)
        {
            // Back on the same button: keep what's shown (window changes rebuild it anyway)
            return;
        }

        // Asked for again while fading out: stay
        _closing = false;
        _animationCompleted = null;

        if (_group != group)
        {
            DetachGroup();
            _group = group;
            ((INotifyCollectionChanged)group.Windows).CollectionChanged += Windows_CollectionChanged;
        }

        _anchorCenterX = anchorCenterX;
        _barTop = barTop;
        Rebuild();
    }

    /// <summary>Shown and not on its way out.</summary>
    public bool IsOpen => IsVisible && !_closing;

    public void HideFlyout(bool animate = true)
    {
        EndPeek();
        _refreshTimer.Stop();

        if (!IsVisible || !animate)
        {
            FinishHide();
        }
        else if (!_closing)
        {
            _closing = true;
            Animate(_x, _y + (int)Math.Round(HideSlide * DpiScale), 0, HideTime, FinishHide);
        }
    }

    private void FinishHide()
    {
        StopAnimation();
        _closing = false;
        DetachGroup();
        ClearItems();
        Hide();
    }

    /// <summary>
    /// Moves the window to (<paramref name="x"/>, <paramref name="y"/>) and its content to
    /// <paramref name="opacity"/> over <paramref name="time"/>, easing out from wherever they are now.
    /// </summary>
    private void Animate(int x, int y, double opacity, TimeSpan time, Action? completed = null)
    {
        _fromX = _x;
        _fromY = _y;
        _fromOpacity = _opacity;
        _toX = x;
        _toY = y;
        _toOpacity = opacity;
        _animationTime = time;
        _animationCompleted = completed;
        _animationClock.Restart();

        if (!_animating)
        {
            _animating = true;
            CompositionTarget.Rendering += Animation_Frame;
        }
    }

    private void StopAnimation()
    {
        if (_animating)
        {
            _animating = false;
            CompositionTarget.Rendering -= Animation_Frame;
        }

        _animationCompleted = null;
    }

    private void Animation_Frame(object? sender, EventArgs e)
    {
        double progress = Math.Min(1, _animationClock.Elapsed.TotalMilliseconds / _animationTime.TotalMilliseconds);
        double eased = 1 - Math.Pow(1 - progress, 3);

        int x = (int)Math.Round(_fromX + (_toX - _fromX) * eased);
        int y = (int)Math.Round(_fromY + (_toY - _fromY) * eased);
        if (x != _x || y != _y)
        {
            _x = x;
            _y = y;
            NativeMethods.SetWindowPos(Handle, IntPtr.Zero, x, y, 0, 0, (int)(NativeMethods.SetWindowPosFlags.SWP_NOSIZE |
                NativeMethods.SetWindowPosFlags.SWP_NOZORDER | NativeMethods.SetWindowPosFlags.SWP_NOACTIVATE));
        }

        // The content settles a little before the window does, so the card isn't seen empty
        double fade = 1 - Math.Pow(1 - Math.Min(1, progress * 1.5), 3);
        SetOpacity(_fromOpacity + (_toOpacity - _fromOpacity) * fade);

        if (progress >= 1)
        {
            Action? completed = _animationCompleted;
            StopAnimation();
            completed?.Invoke();
        }
    }

    /// <summary>Opacity of the cards and of the DWM previews drawn over them.</summary>
    private void SetOpacity(double opacity)
    {
        if (opacity == _opacity)
        {
            return;
        }

        _opacity = opacity;
        Items.Opacity = opacity;

        var props = new NativeMethods.DWM_THUMBNAIL_PROPERTIES
        {
            dwFlags = NativeMethods.DWM_TNP_OPACITY,
            opacity = (byte)Math.Round(opacity * 255)
        };
        foreach (ThumbnailItem item in _items)
        {
            if (item.Thumbnail != IntPtr.Zero)
            {
                NativeMethods.DwmUpdateThumbnailProperties(item.Thumbnail, ref props);
            }
        }
    }

    private void SetBounds(int x, int y, int width, int height)
    {
        _x = x;
        _y = y;
        NativeMethods.SetWindowPos(Handle, (IntPtr)NativeMethods.WindowZOrder.HWND_TOPMOST, x, y, width, height,
            (int)NativeMethods.SetWindowPosFlags.SWP_NOACTIVATE);
    }

    private void DetachGroup()
    {
        if (_group != null)
        {
            ((INotifyCollectionChanged)_group.Windows).CollectionChanged -= Windows_CollectionChanged;
            _group = null;
        }
    }

    private void Windows_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        // Rebuild after the collection change completes
        Dispatcher.BeginInvoke(() =>
        {
            if (_group != null && IsOpen)
            {
                Rebuild();
            }
        });
    }

    private void Rebuild()
    {
        EndPeek();
        ClearItems();

        if (_group == null || _group.Windows.Count == 0)
        {
            HideFlyout();
            return;
        }

        foreach (ApplicationWindow window in _group.Windows)
        {
            var item = new ThumbnailItem(window, _group.Icon);
            item.Register(Handle);
            _items.Add(item);
        }

        Relayout(contentChanged: true);
        _refreshTimer.Start();

        // Containers are fully arranged once shown; place the previews again then
        Dispatcher.BeginInvoke(UpdateThumbnails, DispatcherPriority.Loaded);
    }

    private void ClearItems()
    {
        foreach (ThumbnailItem item in _items)
        {
            item.Unregister();
        }

        _items.Clear();
    }

    /// <summary>
    /// Sizes the previews (shrinking them if they don't fit on the monitor), then sizes the window and animates it
    /// into place. <paramref name="contentChanged"/> also fades the new content in.
    /// </summary>
    private void Relayout(bool contentChanged)
    {
        double scale = DpiScale;
        System.Drawing.Rectangle workArea = System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point(_anchorCenterX, _barTop - 1)).WorkingArea;
        double available = workArea.Width / scale - 16 - FlyoutChromeWidth;

        double fit = 1;
        for (int pass = 0; pass < 3; pass++)
        {
            double total = 0;
            foreach (ThumbnailItem item in _items)
            {
                item.Layout(MaxThumbnailWidth * fit, MaxThumbnailHeight * fit, MinCardWidth * fit, SlotRightMargin, scale);
                total += item.CardWidth + CardChromeWidth;
            }

            if (total <= available || fit <= 0.3)
            {
                break;
            }

            fit = Math.Max(0.3, fit * available / total);
        }

        var content = (FrameworkElement)Content;
        content.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        int width = (int)Math.Ceiling(content.DesiredSize.Width * scale);
        int height = (int)Math.Ceiling(content.DesiredSize.Height * scale);

        int margin = (int)Math.Round(8 * scale);
        int x = _anchorCenterX - width / 2;
        x = Math.Max(workArea.Left + margin, Math.Min(x, workArea.Right - margin - width));
        int y = _barTop - (int)Math.Round(GapAboveBar * scale) - height;

        if (!IsVisible)
        {
            // Rise into place while fading in
            SetBounds(x, y + (int)Math.Round(ShowSlide * scale), width, height);
            SetOpacity(0);
            UpdateLayout();
            UpdateThumbnails();
            Show();
            Animate(x, y, 1, ShowTime);
        }
        else
        {
            // Already open (another app, or its windows changed): resize around where it is now, then glide over
            NativeMethods.GetWindowRect(Handle, out NativeMethods.Rect current);
            SetBounds((current.Left + current.Right) / 2 - width / 2, current.Bottom - height, width, height);
            if (contentChanged)
            {
                SetOpacity(Math.Min(_opacity, SwitchOpacity));
            }

            UpdateLayout();
            UpdateThumbnails();
            Animate(x, y, 1, MoveTime);
        }
    }

    /// <summary>Points each DWM preview at its slot in the card.</summary>
    private void UpdateThumbnails()
    {
        foreach (ThumbnailItem item in _items)
        {
            item.Place(Items, this, _opacity);
        }
    }

    private void Refresh()
    {
        // Windows resize while the flyout is open; follow their new aspect ratio
        bool changed = false;
        foreach (ThumbnailItem item in _items)
        {
            if (item.Thumbnail == IntPtr.Zero)
            {
                continue;
            }

            Size size = ThumbnailItem.QuerySourceSize(item.Thumbnail);
            if (!size.IsEmpty && (Math.Abs(size.Width - item.SourceSize.Width) > 2 || Math.Abs(size.Height - item.SourceSize.Height) > 2))
            {
                item.SourceSize = size;
                changed = true;
            }
        }

        if (changed)
        {
            Relayout(contentChanged: false);
        }
    }

    private static ThumbnailItem? ItemOf(object sender) => (sender as FrameworkElement)?.DataContext as ThumbnailItem;

    private void Card_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_closing || ItemOf(sender) is not ThumbnailItem item)
        {
            return;
        }

        EndPeek();

        // Like Windows: clicking the active window's preview minimizes it, any other brings it up
        ApplicationWindow window = item.Window;
        if (window.State == ApplicationWindow.WindowState.Active && !window.IsMinimized && window.CanMinimize)
        {
            window.Minimize();
        }
        else
        {
            window.BringToFront();
        }

        ItemInvoked?.Invoke(this, EventArgs.Empty);
    }

    private void Card_MouseUp(object sender, MouseButtonEventArgs e)
    {
        // Middle click closes the window, as on Windows
        if (!_closing && e.ChangedButton == MouseButton.Middle && ItemOf(sender) is ThumbnailItem item)
        {
            EndPeek();
            item.Window.Close();
            e.Handled = true;
        }
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e)
    {
        if (!_closing && ItemOf(sender) is ThumbnailItem item)
        {
            EndPeek();
            item.Window.Close();
        }
    }

    private void Card_MouseEnter(object sender, MouseEventArgs e) => SchedulePeek(ItemOf(sender));

    private void Card_MouseLeave(object sender, MouseEventArgs e) => SchedulePeek(null);

    private void SchedulePeek(ThumbnailItem? item)
    {
        if (!PeekSettings.Enabled)
        {
            return;
        }

        // Peek after resting on a preview; switch right away when already peeking, and end it shortly after leaving
        // (so moving between previews doesn't flash the desktop)
        _peekCandidate = item;
        _peekTimer.Stop();
        _peekTimer.Interval = item == null ? TimeSpan.FromMilliseconds(100)
            : _peeking ? TimeSpan.FromMilliseconds(50)
            : PeekSettings.Delay;
        _peekTimer.Start();
    }

    private void PeekTimer_Tick(object? sender, EventArgs e)
    {
        _peekTimer.Stop();
        if (_peekCandidate == null || !IsVisible)
        {
            EndPeek();
            return;
        }

        WindowHelper.PeekWindow(true, _peekCandidate.Window.Handle, _barHandle);
        _peeking = true;
    }

    private void EndPeek()
    {
        _peekTimer.Stop();
        _peekCandidate = null;
        if (_peeking)
        {
            WindowHelper.PeekWindow(false, IntPtr.Zero, _barHandle);
            _peeking = false;
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        HideFlyout(animate: false);
        base.OnClosed(e);
    }


    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetDpiForSystem();

    /// <summary>Windows' Aero Peek settings for taskbar previews.</summary>
    private static class PeekSettings
    {
        public static bool Enabled
        {
            get
            {
                // "Turn off Aero Peek window previews" policy
                using RegistryKey? policy = Registry.CurrentUser.OpenSubKey(@"Software\Policies\Microsoft\Windows\Explorer");
                return policy?.GetValue("DisablePreviewWindow") is not int disabled || disabled == 0;
            }
        }

        public static TimeSpan Delay
        {
            get
            {
                using RegistryKey? advanced = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced");
                return advanced?.GetValue("ThumbnailLivePreviewHoverTime") is int ms && ms > 0
                    ? TimeSpan.FromMilliseconds(ms)
                    : TimeSpan.FromMilliseconds(800);
            }
        }
    }
}

/// <summary>One window's card in the <see cref="ThumbnailFlyout"/> or the <see cref="AltTabSwitcher"/>.</summary>
public sealed class ThumbnailItem : INotifyPropertyChanged
{
    private readonly ImageSource? _appIcon;
    private double _thumbnailWidth;
    private double _thumbnailHeight;
    private double _cardWidth;
    private bool _hasPreview;
    private bool _isSelected;

    public ThumbnailItem(ApplicationWindow window, ImageSource? appIcon)
    {
        Window = window;
        _appIcon = appIcon;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public ApplicationWindow Window { get; }

    public ImageSource? Icon => Window.Icon ?? _appIcon;

    /// <summary>DWM thumbnail handle, or zero when the preview couldn't be registered.</summary>
    public IntPtr Thumbnail { get; private set; }

    /// <summary>Size of the window's preview in pixels.</summary>
    public Size SourceSize { get; set; } = Size.Empty;

    public double ThumbnailWidth { get => _thumbnailWidth; private set => Set(ref _thumbnailWidth, value); }

    public double ThumbnailHeight { get => _thumbnailHeight; private set => Set(ref _thumbnailHeight, value); }

    public double CardWidth { get => _cardWidth; private set => Set(ref _cardWidth, value); }

    /// <summary>False when DWM has nothing to show (the card shows the app icon instead).</summary>
    public bool HasPreview { get => _hasPreview; private set => Set(ref _hasPreview, value); }

    /// <summary>The window Alt+Tab would switch to.</summary>
    public bool IsSelected { get => _isSelected; set => Set(ref _isSelected, value); }

    /// <summary>Starts drawing the window's live preview on <paramref name="host"/>.</summary>
    public void Register(IntPtr host)
    {
        if (NativeMethods.DwmRegisterThumbnail(host, Window.Handle, out IntPtr thumbnail) == 0)
        {
            Thumbnail = thumbnail;
            SourceSize = QuerySourceSize(thumbnail);
        }
    }

    public void Unregister()
    {
        if (Thumbnail != IntPtr.Zero)
        {
            NativeMethods.DwmUnregisterThumbnail(Thumbnail);
            Thumbnail = IntPtr.Zero;
        }
    }

    public static Size QuerySourceSize(IntPtr thumbnail)
    {
        return NativeMethods.DwmQueryThumbnailSourceSize(thumbnail, out NativeMethods.PSIZE size) == 0
            ? new Size(size.x, size.y)
            : Size.Empty;
    }

    /// <summary>Points the live preview at the "ThumbnailSlot" of this item's card in <paramref name="list"/>.</summary>
    public void Place(ItemsControl list, Window window, double opacity)
    {
        if (Thumbnail == IntPtr.Zero)
        {
            return;
        }

        double scale = VisualTreeHelper.GetDpi(window).DpiScaleX;
        var props = new NativeMethods.DWM_THUMBNAIL_PROPERTIES
        {
            dwFlags = NativeMethods.DWM_TNP_VISIBLE | NativeMethods.DWM_TNP_RECTDESTINATION |
                      NativeMethods.DWM_TNP_OPACITY | NativeMethods.DWM_TNP_SOURCECLIENTAREAONLY,
            opacity = (byte)Math.Round(opacity * 255),
            fSourceClientAreaOnly = false
        };

        if (HasPreview && FindSlot(list) is FrameworkElement slot && slot.IsVisible)
        {
            Point topLeft = slot.TransformToAncestor(window).Transform(new Point(0, 0));
            props.fVisible = true;
            props.rcDestination = new NativeMethods.Rect(
                (int)Math.Round(topLeft.X * scale),
                (int)Math.Round(topLeft.Y * scale),
                (int)Math.Round((topLeft.X + slot.ActualWidth) * scale),
                (int)Math.Round((topLeft.Y + slot.ActualHeight) * scale));
        }

        NativeMethods.DwmUpdateThumbnailProperties(Thumbnail, ref props);
    }

    private FrameworkElement? FindSlot(ItemsControl list)
    {
        if (list.ItemContainerGenerator.ContainerFromItem(this) is not ContentPresenter presenter)
        {
            return null;
        }

        presenter.ApplyTemplate();
        return presenter.ContentTemplate?.FindName("ThumbnailSlot", presenter) as FrameworkElement;
    }

    /// <summary>Fits the preview in <paramref name="maxWidth"/> × <paramref name="maxHeight"/> DIPs, keeping its aspect ratio.</summary>
    public void Layout(double maxWidth, double maxHeight, double minCardWidth, double slotMargin, double scale)
    {
        double width = SourceSize.IsEmpty ? 0 : SourceSize.Width / scale;
        double height = SourceSize.IsEmpty ? 0 : SourceSize.Height / scale;
        HasPreview = Thumbnail != IntPtr.Zero && width >= 8 && height >= 8;

        if (HasPreview)
        {
            double factor = Math.Min(1, Math.Min(maxWidth / width, maxHeight / height));
            ThumbnailWidth = Math.Max(1, Math.Round(width * factor));
            ThumbnailHeight = Math.Max(1, Math.Round(height * factor));
        }
        else
        {
            ThumbnailWidth = Math.Round(maxWidth * 0.7);
            ThumbnailHeight = Math.Round(maxHeight * 0.7);
        }

        CardWidth = Math.Max(ThumbnailWidth + slotMargin, minCardWidth);
    }

    private void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (!EqualityComparer<T>.Default.Equals(field, value))
        {
            field = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }
    }
}
