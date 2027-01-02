using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using ManagedShell.Common.Helpers;
using ManagedShell.Interop;
using ManagedShell.WindowsTasks;
using MultiBar.Core.Tasks;
using MultiBar.Theming;

namespace MultiBar.Controls;

/// <summary>
/// Alt+Tab for one secondary monitor: live previews of its windows, most recently used first. Lives for a single
/// Alt+Tab and never takes the focus; the keys come from <see cref="MultiBar.Core.Services.KeyboardHook"/>.
/// </summary>
public partial class AltTabSwitcher : Window
{
    private const double MaxThumbnailWidth = 288;
    private const double MaxThumbnailHeight = 180;
    private const double MinCardWidth = 150;
    private const int VK_MENU = 0x12;

    private readonly List<ThumbnailItem> _items;
    private readonly System.Drawing.Rectangle _workArea;

    // A quick Alt+Tab switches without flashing the previews
    private readonly DispatcherTimer _showTimer = new() { Interval = TimeSpan.FromMilliseconds(100) };

    // Alt's release doesn't reach the hook if it happens on the secure desktop (UAC, Ctrl+Alt+Del) or over an elevated window
    private readonly DispatcherTimer _altWatcher = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private int _selected;

    public AltTabSwitcher(IEnumerable<(ApplicationWindow Window, ImageSource? AppIcon)> windows, System.Drawing.Rectangle workArea, bool backwards)
    {
        _workArea = workArea;
        Dictionary<IntPtr, int> order = WindowOrder.TopLevelWindows().Select((hwnd, i) => (hwnd, i)).ToDictionary(w => w.hwnd, w => w.i);
        _items = windows.OrderBy(w => order.GetValueOrDefault(w.Window.Handle, int.MaxValue))
            .Select(w => new ThumbnailItem(w.Window, w.AppIcon))
            .ToList();
        _selected = WindowOrder.FirstSelection(_items.Select(i => i.Window.Handle).ToList(), WindowOrder.ActiveWindow(), backwards);
        if (_selected >= 0)
        {
            _items[_selected].IsSelected = true;
        }

        InitializeComponent();
        Items.ItemsSource = _items;

        _showTimer.Tick += (_, _) => ShowPreviews();
        _altWatcher.Tick += (_, _) =>
        {
            if (GetAsyncKeyState(VK_MENU) >= 0)
            {
                Cancelled?.Invoke(this, EventArgs.Empty);
            }
        };
        _showTimer.Start();
        _altWatcher.Start();
    }

    /// <summary>Raised when a preview was clicked (it is now the selected one).</summary>
    public event EventHandler? ItemInvoked;

    /// <summary>Raised when Alt turns out to be up although no one reported its release.</summary>
    public event EventHandler? Cancelled;

    public ApplicationWindow? SelectedWindow => _selected >= 0 ? _items[_selected].Window : null;

    private IntPtr Handle => new WindowInteropHelper(this).Handle;

    public void Step(int step)
    {
        if (_items.Count > 0)
        {
            Select(WindowOrder.Step(_selected, step, _items.Count));
        }
    }

    private void Select(int index)
    {
        _items[_selected].IsSelected = false;
        _selected = index;
        _items[_selected].IsSelected = true;
    }

    private void ShowPreviews()
    {
        _showTimer.Stop();
        if (_items.Count == 0)
        {
            return;
        }

        // Create the HWND on its monitor (in system-DPI units until it exists), so it starts with that monitor's DPI
        double systemScale = GetDpiForSystem() / 96.0;
        Left = (_workArea.Left + 16) / systemScale;
        Top = (_workArea.Top + 16) / systemScale;
        Width = 16;
        Height = 16;
        new WindowInteropHelper(this).EnsureHandle();

        foreach (ThumbnailItem item in _items)
        {
            item.Register(Handle);
        }

        double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        var content = (FrameworkElement)Content;
        var available = new Size(_workArea.Width * 0.9 / scale, _workArea.Height * 0.9 / scale);

        // Smaller previews until every row fits on the monitor
        for (double fit = 1; ; fit -= 0.1)
        {
            foreach (ThumbnailItem item in _items)
            {
                item.Layout(MaxThumbnailWidth * fit, MaxThumbnailHeight * fit, MinCardWidth * fit, 0, scale);
            }

            content.Measure(new Size(available.Width, double.PositiveInfinity));
            if (content.DesiredSize.Height <= available.Height || fit <= 0.3)
            {
                break;
            }
        }

        int width = (int)Math.Ceiling(content.DesiredSize.Width * scale);
        int height = (int)Math.Ceiling(Math.Min(content.DesiredSize.Height, available.Height) * scale);
        NativeMethods.SetWindowPos(Handle, (IntPtr)NativeMethods.WindowZOrder.HWND_TOPMOST,
            _workArea.Left + (_workArea.Width - width) / 2, _workArea.Top + (_workArea.Height - height) / 2, width, height,
            (int)NativeMethods.SetWindowPosFlags.SWP_NOACTIVATE);

        UpdateLayout();
        PlaceThumbnails();
        Show();

        // Containers are fully arranged once shown; place the previews again then
        Dispatcher.BeginInvoke(PlaceThumbnails, DispatcherPriority.Loaded);
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        // Tool window left out of Alt+Tab and Peek, that never activates
        WindowHelper.HideWindowFromTasks(Handle);
        int exStyle = NativeMethods.GetWindowLong(Handle, NativeMethods.WindowLongFlags.GWL_EXSTYLE);
        NativeMethods.SetWindowLong(Handle, NativeMethods.WindowLongFlags.GWL_EXSTYLE, exStyle | (int)NativeMethods.ExtendedWindowStyles.WS_EX_NOACTIVATE);

        if (HwndSource.FromHwnd(Handle) is HwndSource source)
        {
            Win11Backdrop.ApplyAcrylic(source, !ThemeService.IsLightTheme);
        }
    }

    private void PlaceThumbnails()
    {
        foreach (ThumbnailItem item in _items)
        {
            item.Place(Items, this, 1);
        }
    }

    private void Card_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is ThumbnailItem item)
        {
            Select(_items.IndexOf(item));
            ItemInvoked?.Invoke(this, EventArgs.Empty);
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        _showTimer.Stop();
        _altWatcher.Stop();
        foreach (ThumbnailItem item in _items)
        {
            item.Unregister();
        }

        base.OnClosed(e);
    }

    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] private static extern uint GetDpiForSystem();
}
