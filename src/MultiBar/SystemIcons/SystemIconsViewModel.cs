using System.ComponentModel;
using System.Windows.Threading;
using MultiBar.Core.SystemStatus;

namespace MultiBar.SystemIcons;

/// <summary>
/// The network / volume / battery group next to the clock, drawn with Segoe Fluent Icons like Windows 11.
/// </summary>
public sealed class SystemIconsViewModel : INotifyPropertyChanged, IDisposable
{
    private readonly AudioService? _audio;
    private readonly NetworkService? _network;
    private readonly Dispatcher _dispatcher;
    private readonly DispatcherTimer _batteryTimer = new() { Interval = TimeSpan.FromSeconds(30) };

    public SystemIconsViewModel(AudioService? audio, NetworkService? network)
    {
        _audio = audio;
        _network = network;
        _dispatcher = Dispatcher.CurrentDispatcher;

        if (_audio != null)
        {
            _audio.Changed += Service_Changed;
        }

        if (_network != null)
        {
            _network.Changed += Service_Changed;
        }

        _batteryTimer.Tick += (_, _) => Raise();
        _batteryTimer.Start();
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public string NetworkGlyph => _network?.Kind switch
    {
        null or NetworkKind.None => "",
        _ when _network.IsLimited => "",
        NetworkKind.Ethernet => "",
        NetworkKind.Cellular => "",
        _ => _network.SignalBars switch
        {
            <= 1 => "",
            2 => "",
            3 => "",
            _ => ""
        }
    };

    public string NetworkToolTip => _network switch
    {
        null or { Kind: NetworkKind.None } => "Sin conexión a Internet",
        { IsLimited: true } => $"{_network.Name}\nSin acceso a Internet",
        _ => $"{_network.Name}\nAcceso a Internet"
    };

    public string VolumeGlyph
    {
        get
        {
            if (_audio == null || !_audio.HasDevice || _audio.IsMuted)
            {
                return "";
            }

            float volume = _audio.Volume;
            return volume switch
            {
                <= 0f => "",
                < 0.34f => "",
                < 0.67f => "",
                _ => ""
            };
        }
    }

    public string VolumeToolTip => _audio is { HasDevice: true }
        ? $"Volumen: {(_audio.IsMuted ? "silenciado" : $"{Math.Round(_audio.Volume * 100)}%")}"
        : "No hay dispositivos de audio";

    public bool HasBattery => BatteryService.HasBattery;

    public string BatteryGlyph
    {
        get
        {
            int tenth = (int)Math.Round(Math.Clamp(BatteryService.Level, 0f, 1f) * 10);
            return BatteryService.IsCharging
                ? ((char)(0xEBAB + tenth)).ToString()
                : tenth >= 10 ? "" : ((char)(0xE850 + tenth)).ToString();
        }
    }

    public string BatteryToolTip => $"Batería: {Math.Round(BatteryService.Level * 100)}%{(BatteryService.IsCharging ? " (cargando)" : string.Empty)}";

    /// <summary>
    /// Mouse wheel over the icons changes the volume in 2% steps, like Windows 11.
    /// </summary>
    public void StepVolume(int wheelDelta)
    {
        _audio?.Step(wheelDelta > 0 ? 0.02f : -0.02f);
    }

    private void Service_Changed(object? sender, EventArgs e)
    {
        _dispatcher.BeginInvoke(Raise);
    }

    private void Raise()
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
    }

    public void Dispose()
    {
        _batteryTimer.Stop();
        if (_audio != null)
        {
            _audio.Changed -= Service_Changed;
        }

        if (_network != null)
        {
            _network.Changed -= Service_Changed;
        }
    }
}
