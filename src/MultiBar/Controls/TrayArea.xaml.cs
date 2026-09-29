// Mouse handling follows RetroBar (https://github.com/dremin/RetroBar), RetroBar/Controls/NotifyIcon.xaml.cs,
// licensed under the Apache License 2.0.

using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using ManagedShell.Common.Helpers;
using ManagedShell.Interop;
using ManagedShell.WindowsTray;
using MultiBar.Core.Tray;
using NotifyIcon = ManagedShell.WindowsTray.NotifyIcon;

namespace MultiBar.Controls;

/// <summary>
/// The notification area of one bar: icons Windows shows on the taskbar, plus the "^" flyout with the rest.
/// Every icon also stays on Explorer's own tray (ManagedShell's coexist mode forwards everything).
/// </summary>
public partial class TrayArea : UserControl
{
    // Explorer's system icons; MultiBar draws its own volume/network/battery instead
    private static readonly HashSet<Guid> SystemIconGuids = new[]
    {
        NotificationArea.VOLUME_GUID, NotificationArea.NETWORK_GUID, NotificationArea.POWER_GUID,
        NotificationArea.HEALTH_GUID, NotificationArea.MEETNOW_GUID
    }.Select(g => new Guid(g)).ToHashSet();

    private ListCollectionView? _promoted;
    private ListCollectionView? _overflow;
    private TrayPromotionSettings? _promotion;
    private Action? _beforeInteraction;

    public TrayArea()
    {
        InitializeComponent();
    }

    /// <summary>
    /// Shows <paramref name="area"/>'s icons. <paramref name="beforeInteraction"/> runs before an icon is clicked,
    /// to move the hidden tray window onto this bar so apps position their menus here.
    /// </summary>
    public void Attach(NotificationArea area, TrayPromotionSettings promotion, Action beforeInteraction)
    {
        _promotion = promotion;
        _beforeInteraction = beforeInteraction;

        _promoted = CreateView(area, promoted: true);
        _overflow = CreateView(area, promoted: false);
        ((INotifyCollectionChanged)_overflow).CollectionChanged += Overflow_CollectionChanged;

        PromotedIcons.ItemsSource = _promoted;
        OverflowIcons.ItemsSource = _overflow;
        UpdateOverflowButton();
    }

    /// <summary>
    /// Re-applies Windows' show/hide choices after they change.
    /// </summary>
    public void RefreshPromotion()
    {
        _promoted?.Refresh();
        _overflow?.Refresh();
        UpdateOverflowButton();
    }

    public void Detach()
    {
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

    private void Overflow_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e) => UpdateOverflowButton();

    private void UpdateOverflowButton()
    {
        OverflowButton.Visibility = _overflow is { Count: > 0 } ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OverflowButton_Click(object sender, RoutedEventArgs e)
    {
        OverflowPopup.IsOpen = !OverflowPopup.IsOpen;
    }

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
        IconOf(sender)?.IconMouseMove(MouseHelper.GetCursorPositionParam());
    }

    private void Icon_MouseDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        _beforeInteraction?.Invoke();

        // Left clicks are sent on mouse up, as Explorer does
        if (e.ChangedButton != MouseButton.Left)
        {
            IconOf(sender)?.IconMouseDown(e.ChangedButton, MouseHelper.GetCursorPositionParam(), System.Windows.Forms.SystemInformation.DoubleClickTime);
        }
    }

    private void Icon_MouseUp(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (IconOf(sender) is not NotifyIcon icon)
        {
            return;
        }

        uint position = MouseHelper.GetCursorPositionParam();
        int doubleClickTime = System.Windows.Forms.SystemInformation.DoubleClickTime;
        if (e.ChangedButton == MouseButton.Left)
        {
            icon.IconMouseDown(e.ChangedButton, position, doubleClickTime);
        }

        icon.IconMouseUp(e.ChangedButton, position, doubleClickTime);

        // The app shows its own UI now; close the overflow flyout like Windows does
        OverflowPopup.IsOpen = false;
    }
}
