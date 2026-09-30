// Mouse handling follows RetroBar (https://github.com/dremin/RetroBar), RetroBar/Controls/NotifyIcon.xaml.cs,
// licensed under the Apache License 2.0.

using System.Collections.Specialized;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using ManagedShell.Common.Helpers;
using ManagedShell.Interop;
using ManagedShell.WindowsTray;
using MultiBar.Core.Tray;
using NotifyIcon = ManagedShell.WindowsTray.NotifyIcon;

namespace MultiBar.Controls;

/// <summary>
/// The notification area of one bar: icons shown on the taskbar, plus the "^" flyout with the rest. Icons can be
/// dragged between the two. Every icon also stays on Explorer's own tray (ManagedShell's coexist mode forwards everything).
/// </summary>
public partial class TrayArea : UserControl
{
    private const string DragFormat = "MultiBar.TrayIconKey";

    // Explorer's system icons; MultiBar draws its own volume/network/battery instead
    private static readonly HashSet<Guid> SystemIconGuids = new[]
    {
        NotificationArea.VOLUME_GUID, NotificationArea.NETWORK_GUID, NotificationArea.POWER_GUID,
        NotificationArea.HEALTH_GUID, NotificationArea.MEETNOW_GUID
    }.Select(g => new Guid(g)).ToHashSet();

    private readonly DispatcherTimer _outsideClickWatcher = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private ListCollectionView? _promoted;
    private ListCollectionView? _overflow;
    private TrayPromotionSettings? _promotion;
    private Action? _beforeInteraction;
    private Action<string, bool>? _setPromoted;
    private Point? _dragStart;
    private bool _dragged;
    private bool _isDragging;

    public TrayArea()
    {
        InitializeComponent();

        // Centered above the chevron, floating 12 px above the bar (the chevron starts 4 px below the bar's top)
        OverflowPopup.CustomPopupPlacementCallback = (popupSize, targetSize, _) =>
        {
            double scale = PresentationSource.FromVisual(this)?.CompositionTarget.TransformToDevice.M11 ?? 1;
            return new[]
            {
                new CustomPopupPlacement(new Point((targetSize.Width - popupSize.Width) / 2, -popupSize.Height - 16 * scale), PopupPrimaryAxis.Horizontal)
            };
        };
        _outsideClickWatcher.Tick += OutsideClickWatcher_Tick;
    }

    /// <summary>
    /// Shows <paramref name="area"/>'s icons. <paramref name="beforeInteraction"/> runs before an icon is clicked,
    /// to move the hidden tray window onto this bar so apps position their menus here. <paramref name="setPromoted"/>
    /// saves an icon dragged between the bar and the flyout.
    /// </summary>
    public void Attach(NotificationArea area, TrayPromotionSettings promotion, Action beforeInteraction, Action<string, bool> setPromoted)
    {
        _promotion = promotion;
        _beforeInteraction = beforeInteraction;
        _setPromoted = setPromoted;

        _promoted = CreateView(area, promoted: true);
        _overflow = CreateView(area, promoted: false);
        ((INotifyCollectionChanged)_overflow).CollectionChanged += Overflow_CollectionChanged;

        PromotedIcons.ItemsSource = _promoted;
        OverflowIcons.ItemsSource = _overflow;
        UpdateOverflowButton();
    }

    /// <summary>
    /// Re-applies the show/hide choices after they change.
    /// </summary>
    public void RefreshPromotion()
    {
        _promoted?.Refresh();
        _overflow?.Refresh();
        UpdateOverflowButton();
    }

    public void Detach()
    {
        _outsideClickWatcher.Stop();
        if (_overflow != null)
        {
            ((INotifyCollectionChanged)_overflow).CollectionChanged -= Overflow_CollectionChanged;
        }

        _promoted?.DetachFromSourceCollection();
        _overflow?.DetachFromSourceCollection();
        PromotedIcons.ItemsSource = null;
        OverflowIcons.ItemsSource = null;
    }

    private ListCollectionView CreateView(NotificationArea area, bool promoted)
    {
        var view = new ListCollectionView(area.TrayIcons)
        {
            Filter = item => item is NotifyIcon icon && !icon.IsHidden && !SystemIconGuids.Contains(icon.GUID) &&
                             IsPromoted(icon) == promoted
        };

        if (view is ICollectionViewLiveShaping live && live.CanChangeLiveFiltering)
        {
            live.IsLiveFiltering = true;
            live.LiveFilteringProperties.Add(nameof(NotifyIcon.IsHidden));
        }

        return view;
    }

    private bool IsPromoted(NotifyIcon icon) => _promotion?.IsPromoted(icon.GUID, icon.Path, icon.UID) == true;

    private static string KeyOf(NotifyIcon icon) => TrayPromotionSettings.KeyFor(icon.GUID, icon.Path, icon.UID);

    private void Overflow_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e) => UpdateOverflowButton();

    private void UpdateOverflowButton()
    {
        // Keep the chevron while dragging so an icon can be dropped back into an empty flyout
        OverflowButton.Visibility = _overflow is { Count: > 0 } || OverflowPopup.IsOpen || _isDragging ? Visibility.Visible : Visibility.Collapsed;
    }

    #region Overflow flyout

    private void OverflowButton_Click(object sender, RoutedEventArgs e)
    {
        OverflowPopup.IsOpen = !OverflowPopup.IsOpen;
    }

    private void OverflowButton_DragEnter(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DragFormat))
        {
            OverflowPopup.IsOpen = true;
        }
    }

    private void OverflowPopup_Opened(object? sender, EventArgs e)
    {
        if (PresentationSource.FromVisual(OverflowPopup.Child) is System.Windows.Interop.HwndSource source)
        {
            MultiBar.Theming.Win11Backdrop.ApplyAcrylic(source, !MultiBar.Theming.ThemeService.IsLightTheme);
            CenterOverChevron(source.Handle);

            // Again once the flyout has its final size
            IntPtr popupHwnd = source.Handle;
            Dispatcher.BeginInvoke(() => CenterOverChevron(popupHwnd), System.Windows.Threading.DispatcherPriority.Loaded);
        }

        // The chevron stays highlighted while its flyout is open, like the native one
        OverflowButton.Background = (System.Windows.Media.Brush)FindResource("TaskbarButtonHover");
        ToolTipService.SetIsEnabled(OverflowButton, false);

        // Windows 11 flyouts slide up and fade in
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        OverflowSlide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(40, 0, TimeSpan.FromMilliseconds(250)) { EasingFunction = ease });
        OverflowIcons.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180)));
        ChevronRotation.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(180, TimeSpan.FromMilliseconds(200)) { EasingFunction = ease });
        _outsideClickWatcher.Start();
    }

    /// <summary>
    /// Places the flyout exactly centered over the chevron, 12 px above the bar (WPF's placement is off by a
    /// few pixels for windowed popups).
    /// </summary>
    private void CenterOverChevron(IntPtr popupHwnd)
    {
        if (PresentationSource.FromVisual(OverflowButton) == null || !GetWindowRect(popupHwnd, out RECT popup))
        {
            return;
        }

        double scale = PresentationSource.FromVisual(this)?.CompositionTarget.TransformToDevice.M11 ?? 1;
        Point chevronTopLeft = OverflowButton.PointToScreen(new Point(0, 0));
        Point chevronBottomRight = OverflowButton.PointToScreen(new Point(OverflowButton.ActualWidth, OverflowButton.ActualHeight));

        int width = popup.Right - popup.Left;
        int height = popup.Bottom - popup.Top;
        int x = (int)Math.Round((chevronTopLeft.X + chevronBottomRight.X) / 2 - width / 2.0);
        int barTop = (int)Math.Round(chevronTopLeft.Y - 4 * scale);
        int y = barTop - (int)Math.Round(12 * scale) - height;

        SetWindowPos(popupHwnd, IntPtr.Zero, x, y, 0, 0, 0x0001 /* NOSIZE */ | 0x0004 /* NOZORDER */ | 0x0010 /* NOACTIVATE */);
    }

    private void OverflowPopup_Closed(object? sender, EventArgs e)
    {
        OverflowButton.Background = System.Windows.Media.Brushes.Transparent;
        ToolTipService.SetIsEnabled(OverflowButton, true);
        _outsideClickWatcher.Stop();
        ChevronRotation.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(200)));
        UpdateOverflowButton();
    }

    // The flyout stays open while an icon's own menu is up (StaysOpen), and closes on a click anywhere else
    private void OutsideClickWatcher_Tick(object? sender, EventArgs e)
    {
        // While an icon is being dragged the button is down on purpose
        if (_isDragging)
        {
            return;
        }

        bool buttonDown = (GetAsyncKeyState(0x01) & 0x8000) != 0 || (GetAsyncKeyState(0x02) & 0x8000) != 0;
        if (!buttonDown || !OverflowPopup.IsOpen)
        {
            return;
        }

        GetCursorPos(out POINT cursor);
        if (IsOver(OverflowPanel, cursor) || IsOver(OverflowButton, cursor) || IsMenuAt(cursor))
        {
            return;
        }

        OverflowPopup.IsOpen = false;
    }

    private static bool IsOver(FrameworkElement element, POINT cursor)
    {
        if (!element.IsVisible || PresentationSource.FromVisual(element) == null)
        {
            return false;
        }

        Point topLeft = element.PointToScreen(new Point(0, 0));
        Point bottomRight = element.PointToScreen(new Point(element.ActualWidth, element.ActualHeight));
        return cursor.X >= topLeft.X && cursor.X <= bottomRight.X && cursor.Y >= topLeft.Y && cursor.Y <= bottomRight.Y;
    }

    // Win32 popup menus (class #32768), as opened by tray icons on right-click
    private static bool IsMenuAt(POINT cursor)
    {
        IntPtr hwnd = WindowFromPoint(cursor);
        var className = new System.Text.StringBuilder(32);
        GetClassName(hwnd, className, className.Capacity);
        return className.ToString() == "#32768";
    }

    #endregion

    #region Dragging icons between the bar and the flyout

    private void Promoted_DragOver(object sender, DragEventArgs e) => AcceptIconDrag(e);

    private void Overflow_DragOver(object sender, DragEventArgs e) => AcceptIconDrag(e);

    private static void AcceptIconDrag(DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DragFormat) ? DragDropEffects.Move : DragDropEffects.None;
        e.Handled = true;
    }

    private void Promoted_Drop(object sender, DragEventArgs e) => DropIcon(e, promoted: true);

    private void Overflow_Drop(object sender, DragEventArgs e) => DropIcon(e, promoted: false);

    private void DropIcon(DragEventArgs e, bool promoted)
    {
        if (e.Data.GetData(DragFormat) is string key)
        {
            _setPromoted?.Invoke(key, promoted);
            e.Handled = true;
        }
    }

    #endregion

    #region Icon mouse input

    private static NotifyIcon? IconOf(object sender) => (sender as FrameworkElement)?.DataContext as NotifyIcon;

    private void Icon_MouseEnter(object sender, MouseEventArgs e)
    {
        e.Handled = true;
        if (sender is not FrameworkElement element || IconOf(sender) is not NotifyIcon icon)
        {
            return;
        }

        // Where the icon is, for Shell_NotifyIconGetRect (apps use it to place their flyouts and menus)
        Point topLeft = element.PointToScreen(new Point(0, 0));
        Point bottomRight = element.PointToScreen(new Point(element.ActualWidth, element.ActualHeight));
        icon.Placement = new NativeMethods.Rect
        {
            Left = (int)topLeft.X,
            Top = (int)topLeft.Y,
            Right = (int)bottomRight.X,
            Bottom = (int)bottomRight.Y
        };

        icon.IconMouseEnter(MouseHelper.GetCursorPositionParam());
    }

    private void Icon_MouseLeave(object sender, MouseEventArgs e)
    {
        e.Handled = true;
        IconOf(sender)?.IconMouseLeave(MouseHelper.GetCursorPositionParam());
    }

    private void Icon_MouseMove(object sender, MouseEventArgs e)
    {
        e.Handled = true;
        if (IconOf(sender) is not NotifyIcon icon)
        {
            return;
        }

        if (e.LeftButton == MouseButtonState.Pressed && _dragStart is Point start && sender is FrameworkElement element)
        {
            Vector moved = e.GetPosition(this) - start;
            if (Math.Abs(moved.X) > SystemParameters.MinimumHorizontalDragDistance || Math.Abs(moved.Y) > SystemParameters.MinimumVerticalDragDistance)
            {
                // A drag, not a click: don't forward it to the app
                _dragStart = null;
                _dragged = true;
                _isDragging = true;

                // Keep the chevron available as a drop target even when the flyout is empty
                OverflowButton.Visibility = Visibility.Visible;
                try
                {
                    DragDrop.DoDragDrop(element, new DataObject(DragFormat, KeyOf(icon)), DragDropEffects.Move);
                }
                finally
                {
                    _isDragging = false;
                    UpdateOverflowButton();
                }

                return;
            }
        }

        icon.IconMouseMove(MouseHelper.GetCursorPositionParam());
    }

    private void Icon_MouseDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        _beforeInteraction?.Invoke();

        if (e.ChangedButton == MouseButton.Left)
        {
            // Left clicks are sent on mouse up, as Explorer does, unless this turns into a drag
            _dragStart = e.GetPosition(this);
            _dragged = false;
            return;
        }

        IconOf(sender)?.IconMouseDown(e.ChangedButton, MouseHelper.GetCursorPositionParam(), System.Windows.Forms.SystemInformation.DoubleClickTime);
    }

    private void Icon_MouseUp(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        _dragStart = null;
        if (IconOf(sender) is not NotifyIcon icon || (e.ChangedButton == MouseButton.Left && _dragged))
        {
            _dragged = false;
            return;
        }

        uint position = MouseHelper.GetCursorPositionParam();
        int doubleClickTime = System.Windows.Forms.SystemInformation.DoubleClickTime;
        if (e.ChangedButton == MouseButton.Left)
        {
            icon.IconMouseDown(e.ChangedButton, position, doubleClickTime);
        }

        icon.IconMouseUp(e.ChangedButton, position, doubleClickTime);

        // A left click opens the app's UI, so the flyout closes like Windows does; right-click menus keep it open
        if (e.ChangedButton == MouseButton.Left)
        {
            OverflowPopup.IsOpen = false;
        }
    }

    #endregion

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT point);
    [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(POINT point);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr hWnd, System.Text.StringBuilder name, int max);
}
