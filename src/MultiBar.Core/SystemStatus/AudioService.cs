using System.Runtime.InteropServices;
using ManagedShell.Common.Logging;

namespace MultiBar.Core.SystemStatus;

/// <summary>
/// Volume and mute of the default playback device, with change notifications (Core Audio).
/// Events are raised on arbitrary threads.
/// </summary>
public sealed class AudioService : IDisposable
{
    private static readonly Guid EventContext = Guid.NewGuid();

    private readonly IMMDeviceEnumerator _enumerator;
    private readonly DeviceNotifications _deviceNotifications;
    private readonly VolumeNotifications _volumeNotifications;
    private readonly object _lock = new();
    private IAudioEndpointVolume? _endpoint;

    public AudioService()
    {
        _enumerator = (IMMDeviceEnumerator)new MMDeviceEnumerator();
        _volumeNotifications = new VolumeNotifications(this);
        _deviceNotifications = new DeviceNotifications(this);
        _enumerator.RegisterEndpointNotificationCallback(_deviceNotifications);
        AttachDefaultDevice();
    }

    /// <summary>Volume or mute changed, or the default device changed.</summary>
    public event EventHandler? Changed;

    public bool HasDevice
    {
        get
        {
            lock (_lock)
            {
                return _endpoint != null;
            }
        }
    }

    /// <summary>Master volume, 0..1.</summary>
    public float Volume
    {
        get
        {
            lock (_lock)
            {
                return _endpoint != null && _endpoint.GetMasterVolumeLevelScalar(out float level) == 0 ? level : 0;
            }
        }
    }

    public bool IsMuted
    {
        get
        {
            lock (_lock)
            {
                return _endpoint == null || (_endpoint.GetMute(out int muted) == 0 && muted != 0);
            }
        }
    }

    public void SetVolume(float level)
    {
        lock (_lock)
        {
            Guid context = EventContext;
            _endpoint?.SetMasterVolumeLevelScalar(Math.Clamp(level, 0f, 1f), ref context);
            if (level > 0 && _endpoint != null && _endpoint.GetMute(out int muted) == 0 && muted != 0)
            {
                _endpoint.SetMute(0, ref context);
            }
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Changes the volume by <paramref name="delta"/> (e.g. 0.02 per mouse wheel notch, as Windows does).
    /// </summary>
    public void Step(float delta) => SetVolume(Volume + delta);

    public void ToggleMute()
    {
        lock (_lock)
        {
            Guid context = EventContext;
            _endpoint?.SetMute(IsMuted ? 0 : 1, ref context);
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void AttachDefaultDevice()
    {
        lock (_lock)
        {
            DetachEndpoint();

            const int eRender = 0, eMultimedia = 1;
            if (_enumerator.GetDefaultAudioEndpoint(eRender, eMultimedia, out IMMDevice? device) != 0 || device == null)
            {
                return;
            }

            try
            {
                Guid iid = typeof(IAudioEndpointVolume).GUID;
                if (device.Activate(ref iid, 0x17 /* CLSCTX_ALL */, IntPtr.Zero, out object? endpoint) == 0 && endpoint is IAudioEndpointVolume volume)
                {
                    _endpoint = volume;
                    _endpoint.RegisterControlChangeNotify(_volumeNotifications);
                }
            }
            catch (COMException e)
            {
                ShellLogger.Warning($"AudioService: Unable to open the default playback device: {e.Message}");
            }
            finally
            {
                Marshal.ReleaseComObject(device);
            }
        }
    }

    private void DetachEndpoint()
    {
        if (_endpoint == null)
        {
            return;
        }

        try
        {
            _endpoint.UnregisterControlChangeNotify(_volumeNotifications);
        }
        catch (COMException)
        {
        }

        Marshal.ReleaseComObject(_endpoint);
        _endpoint = null;
    }

    private void OnDefaultDeviceChanged()
    {
        AttachDefaultDevice();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Dispose()
    {
        try
        {
            _enumerator.UnregisterEndpointNotificationCallback(_deviceNotifications);
        }
        catch (COMException)
        {
        }

        lock (_lock)
        {
            DetachEndpoint();
        }

        Marshal.ReleaseComObject(_enumerator);
    }

    #region Core Audio interop

    // Callback interfaces return HRESULTs and must keep [PreserveSig] (see the IAppVisibilityEvents crash)

    internal sealed class VolumeNotifications : IAudioEndpointVolumeCallback
    {
        private readonly AudioService _owner;

        public VolumeNotifications(AudioService owner) => _owner = owner;

        public int OnNotify(IntPtr data)
        {
            try
            {
                _owner.Changed?.Invoke(_owner, EventArgs.Empty);
            }
            catch (Exception e)
            {
                ShellLogger.Error("AudioService: Error in volume notification", e);
            }

            return 0;
        }
    }

    internal sealed class DeviceNotifications : IMMNotificationClient
    {
        private readonly AudioService _owner;

        public DeviceNotifications(AudioService owner) => _owner = owner;

        public int OnDeviceStateChanged(string deviceId, uint newState) => 0;

        public int OnDeviceAdded(string deviceId) => 0;

        public int OnDeviceRemoved(string deviceId) => 0;

        public int OnDefaultDeviceChanged(int flow, int role, string? defaultDeviceId)
        {
            // Playback (eRender = 0), multimedia role (eMultimedia = 1)
            if (flow == 0 && role == 1)
            {
                // Don't call back into Core Audio from its own notification thread
                ThreadPool.QueueUserWorkItem(_ =>
                {
                    try
                    {
                        _owner.OnDefaultDeviceChanged();
                    }
                    catch (Exception e)
                    {
                        ShellLogger.Error("AudioService: Error switching device", e);
                    }
                });
            }

            return 0;
        }

        public int OnPropertyValueChanged(string deviceId, PropertyKey key) => 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct PropertyKey
    {
        public Guid FormatId;
        public int PropertyId;
    }

    [ComImport]
    [Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    internal class MMDeviceEnumerator
    {
    }

    [ComImport]
    [Guid("A95664D2-9614-4F35-A746-DE8DB63617E6")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, out IntPtr devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice? endpoint);
        [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice? device);
        [PreserveSig] int RegisterEndpointNotificationCallback(IMMNotificationClient client);
        [PreserveSig] int UnregisterEndpointNotificationCallback(IMMNotificationClient client);
    }

    [ComImport]
    [Guid("D666063F-1587-4E43-81F1-B948E807363F")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object? instance);
        [PreserveSig] int OpenPropertyStore(int access, out IntPtr properties);
        [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
        [PreserveSig] int GetState(out int state);
    }

    [ComImport]
    [Guid("5CDF2C82-841E-4546-9722-0CF74078229A")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioEndpointVolume
    {
        [PreserveSig] int RegisterControlChangeNotify(IAudioEndpointVolumeCallback notify);
        [PreserveSig] int UnregisterControlChangeNotify(IAudioEndpointVolumeCallback notify);
        [PreserveSig] int GetChannelCount(out uint count);
        [PreserveSig] int SetMasterVolumeLevel(float levelDb, ref Guid eventContext);
        [PreserveSig] int SetMasterVolumeLevelScalar(float level, ref Guid eventContext);
        [PreserveSig] int GetMasterVolumeLevel(out float levelDb);
        [PreserveSig] int GetMasterVolumeLevelScalar(out float level);
        [PreserveSig] int SetChannelVolumeLevel(uint channel, float levelDb, ref Guid eventContext);
        [PreserveSig] int SetChannelVolumeLevelScalar(uint channel, float level, ref Guid eventContext);
        [PreserveSig] int GetChannelVolumeLevel(uint channel, out float levelDb);
        [PreserveSig] int GetChannelVolumeLevelScalar(uint channel, out float level);
        [PreserveSig] int SetMute(int mute, ref Guid eventContext);
        [PreserveSig] int GetMute(out int mute);
    }

    [ComImport]
    [Guid("657804FA-D6AD-4496-8A60-352752AF4F89")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioEndpointVolumeCallback
    {
        [PreserveSig] int OnNotify(IntPtr data);
    }

    [ComImport]
    [Guid("7991EEC9-7E89-4D85-8390-6C703CEC60C0")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMMNotificationClient
    {
        [PreserveSig] int OnDeviceStateChanged([MarshalAs(UnmanagedType.LPWStr)] string deviceId, uint newState);
        [PreserveSig] int OnDeviceAdded([MarshalAs(UnmanagedType.LPWStr)] string deviceId);
        [PreserveSig] int OnDeviceRemoved([MarshalAs(UnmanagedType.LPWStr)] string deviceId);
        [PreserveSig] int OnDefaultDeviceChanged(int flow, int role, [MarshalAs(UnmanagedType.LPWStr)] string? defaultDeviceId);
        [PreserveSig] int OnPropertyValueChanged([MarshalAs(UnmanagedType.LPWStr)] string deviceId, PropertyKey key);
    }

    #endregion
}
