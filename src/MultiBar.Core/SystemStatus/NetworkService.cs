using ManagedShell.Common.Logging;
using Windows.Networking.Connectivity;

namespace MultiBar.Core.SystemStatus;

public enum NetworkKind
{
    None,
    Ethernet,
    WiFi,
    Cellular
}

/// <summary>
/// The internet connection's type, signal and reachability, as the taskbar's network icon shows it.
/// Events are raised on arbitrary threads.
/// </summary>
public sealed class NetworkService : IDisposable
{
    public NetworkService()
    {
        NetworkInformation.NetworkStatusChanged += NetworkInformation_NetworkStatusChanged;
        Update();
    }

    public event EventHandler? Changed;

    public NetworkKind Kind { get; private set; }

    /// <summary>True when connected but without internet access.</summary>
    public bool IsLimited { get; private set; }

    /// <summary>Wi-Fi/cellular signal, 0..4 (null when unknown).</summary>
    public int? SignalBars { get; private set; }

    public string? Name { get; private set; }

    private void NetworkInformation_NetworkStatusChanged(object sender)
    {
        Update();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void Update()
    {
        try
        {
            ConnectionProfile? profile = NetworkInformation.GetInternetConnectionProfile();
            if (profile == null)
            {
                Kind = NetworkKind.None;
                IsLimited = false;
                SignalBars = null;
                Name = null;
                return;
            }

            Kind = profile.IsWlanConnectionProfile ? NetworkKind.WiFi
                : profile.IsWwanConnectionProfile ? NetworkKind.Cellular
                : NetworkKind.Ethernet;
            IsLimited = profile.GetNetworkConnectivityLevel() != NetworkConnectivityLevel.InternetAccess;
            SignalBars = profile.GetSignalBars();
            Name = profile.ProfileName;
        }
        catch (Exception e)
        {
            ShellLogger.Warning($"NetworkService: Unable to read the connection profile: {e.Message}");
        }
    }

    public void Dispose()
    {
        NetworkInformation.NetworkStatusChanged -= NetworkInformation_NetworkStatusChanged;
    }
}
