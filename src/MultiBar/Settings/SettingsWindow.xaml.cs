using System.Windows;
using MultiBar.Core.Monitors;
using MultiBar.Core.Services;
using MultiBar.Core.Settings;

namespace MultiBar.Settings;

/// <summary>
/// MultiBar's own settings (opened from the bar's context menu).
/// </summary>
public partial class SettingsWindow : Window
{
    private readonly AppSettings _settings;
    private readonly List<MonitorOption> _monitors;

    public SettingsWindow(AppSettings settings)
    {
        InitializeComponent();
        _settings = settings;

        // Only monitors connected right now, excluding the primary (which keeps Windows' own taskbar)
        _monitors = MonitorIdentity.QueryMonitors()
            .Where(m => !m.IsPrimary)
            .Select(m =>
            {
                string key = MonitorRegistry.ResolveKey(settings, m, MonitorIdentity.QueryMonitors());
                MonitorSettings monitorSettings = MonitorRegistry.GetMonitorSettings(settings, key);
                string name = string.IsNullOrEmpty(m.FriendlyName) ? m.GdiDeviceName : m.FriendlyName;
                return new MonitorOption($"{name} ({m.Bounds.Width}×{m.Bounds.Height})", monitorSettings) { Enabled = monitorSettings.Enabled };
            })
            .ToList();

        MonitorList.ItemsSource = _monitors;
        PrimaryOnlyCheckBox.IsChecked = settings.PrimaryTaskbarShowsOnlyPrimaryWindows;
        AutoStartCheckBox.IsChecked = AutoStart.IsEnabled;
        ThumbnailsCheckBox.IsChecked = settings.ShowThumbnails;
        BackgroundComboBox.SelectedItem = BackgroundComboBox.Items.OfType<System.Windows.Controls.ComboBoxItem>()
            .FirstOrDefault(item => (string)item.Tag == settings.BarBackground.ToString());
        RestoreButton.IsEnabled = settings.OriginalMultiMonitorTaskbar == true;
    }

    private void SaveButton_Click(object sender, RoutedEventArgs e)
    {
        foreach (MonitorOption option in _monitors)
        {
            option.Settings.Enabled = option.Enabled;
        }

        _settings.PrimaryTaskbarShowsOnlyPrimaryWindows = PrimaryOnlyCheckBox.IsChecked == true;
        _settings.ShowThumbnails = ThumbnailsCheckBox.IsChecked == true;
        if (BackgroundComboBox.SelectedItem is System.Windows.Controls.ComboBoxItem { Tag: string style })
        {
            _settings.BarBackground = Enum.Parse<BarBackgroundStyle>(style);
        }
        AutoStart.SetEnabled(AutoStartCheckBox.IsChecked == true, Environment.ProcessPath!);

        ((App)Application.Current).ApplySettings();
        Close();
    }

    private void RestoreButton_Click(object sender, RoutedEventArgs e)
    {
        Close();
        ((App)Application.Current).RestoreNativeTaskbarsAndExit();
    }

    private void ExitButton_Click(object sender, RoutedEventArgs e)
    {
        Close();
        Application.Current.Shutdown();
    }

    public sealed class MonitorOption
    {
        public MonitorOption(string label, MonitorSettings settings)
        {
            Label = label;
            Settings = settings;
        }

        public string Label { get; }

        public MonitorSettings Settings { get; }

        public bool Enabled { get; set; }
    }
}
