// Ported from RetroBar (https://github.com/dremin/RetroBar), RetroBar/Utilities/StartMenuMonitor.cs,
// licensed under the Apache License 2.0. Interface definitions originally c/o
// https://github.com/MishaProductions/CustomShell/. These are undocumented Windows interfaces.

using System.Runtime.InteropServices;

namespace MultiBar.Core.Native;

internal static class ImmersiveLauncherInterop
{
    public static Guid CLSID_ImmersiveMonitorManager = new("47094e3a-0cf2-430f-806f-cf9e4f0f12dd");
    public static Guid IID_ImmersiveMonitorManager = new("4d4c1e64-e410-4faa-bafa-59ca069bfec2");
    public static Guid CLSID_ImmersiveLauncher = new("6f86e01c-c649-4d61-be23-f1322ddeca9d");
    public static Guid IID_ImmersiveLauncher_Win10RS1 = new("d8d60399-a0f1-f987-5551-321fd1b49864");

    public enum IMMERSIVE_MONITOR_FILTER_FLAGS
    {
        IMMERSIVE_MONITOR_FILTER_FLAGS_NONE = 0x0,
        IMMERSIVE_MONITOR_FILTER_FLAGS_DISABLE_TRAY = 0x1,
    }

    [ComImport]
    [Guid("880b26f8-9197-43d0-8045-8702d0d72000")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IImmersiveMonitor
    {
        int GetIdentity(out uint pIdentity);
        int Append(object unknown);
        int GetHandle(out nint phMonitor);
        int IsConnected(out bool pfConnected);
        int IsPrimary(out bool pfPrimary);
        int GetTrustLevel(out uint level);
        int GetDisplayRect(out User32Extra.RECT prcDisplayRect);
        int GetOrientation(out uint pdwOrientation);
        int GetWorkArea(out User32Extra.RECT prcWorkArea);
        int IsEqual(IImmersiveMonitor pMonitor, out bool pfEqual);
        int GetTrustLevel2(out uint level);
        int GetEffectiveDpi(out uint dpiX, out uint dpiY);
        int GetFilterFlags(out IMMERSIVE_MONITOR_FILTER_FLAGS flags);
    }

    public enum IMMERSIVE_MONITOR_MOVE_DIRECTION
    {
        IMMD_PREVIOUS = 0,
        IMMD_NEXT = 1
    }

    [ComImport]
    [Guid("4d4c1e64-e410-4faa-bafa-59ca069bfec2")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IImmersiveMonitorManager
    {
        int GetCount(out uint pcMonitors);
        int GetConnectedCount(out uint pcMonitors);
        int GetAt(uint idxMonitor, out IImmersiveMonitor monitor);
        int GetFromHandle(nint monitor, out IImmersiveMonitor monitor2);
        int GetFromIdentity(uint identity, out IImmersiveMonitor monitor);
        int GetImmersiveProxyMonitor(out IImmersiveMonitor monitor);
        int QueryService(nint monit, ref Guid guidService, ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object service);
        int QueryServiceByIdentity(uint monit, ref Guid guidService, ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object service);
        int QueryServiceFromWindow(nint hwnd, ref Guid guidService, ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object service);
        int QueryServiceFromPoint(nint point, ref Guid guidService, ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object service);
        int GetNextImmersiveMonitor(IMMERSIVE_MONITOR_MOVE_DIRECTION direction, IImmersiveMonitor monitor, out IImmersiveMonitor monitorout);
        int GetMonitorArray(out object array);
        int SetFilter(object filter);
    }

    public enum IMMERSIVELAUNCHERSHOWMETHOD
    {
        ILSM_INVALID = 0x0,
        ILSM_HSHELLTASKMAN = 0x1,
        ILSM_IMMERSIVEBACKGROUND = 0x4,
        ILSM_APPCLOSED = 0x6,
        ILSM_STARTBUTTON = 0xB,
        ILSM_RETAILDEMO_EDUCATIONAPP = 0xC,
        ILSM_BACK = 0xD,
        ILSM_SESSIONONUNLOCK = 0xE
    }

    public enum IMMERSIVELAUNCHERSHOWFLAGS
    {
        ILSF_NONE = 0x0,
        ILSF_IGNORE_SET_FOREGROUND_ERROR = 0x4,
    }

    public enum IMMERSIVELAUNCHERDISMISSMETHOD
    {
        ILDM_INVALID = 0x0,
        ILDM_HSHELLTASKMAN = 0x1,
        ILDM_STARTCHARM = 0x2,
        ILDM_BACKGESTURE = 0x3,
        ILDM_ESCAPEKEY = 0x4,
        ILDM_SHOWDESKTOP = 0x5,
        ILDM_STARTTIP = 0x6,
        ILDM_GENERIC_NONANIMATING = 0x7,
    }

    [ComImport]
    [Guid("d8d60399-a0f1-f987-5551-321fd1b49864")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IImmersiveLauncher_Win10RS1
    {
        int ShowStartView(IMMERSIVELAUNCHERSHOWMETHOD showMethod, IMMERSIVELAUNCHERSHOWFLAGS showFlags);
        int Dismiss(IMMERSIVELAUNCHERDISMISSMETHOD dismissMethod);
        int Dismiss2(IMMERSIVELAUNCHERDISMISSMETHOD dismissMethod);
        int DismissSynchronouslyWithoutTransition();
        int IsVisible(out bool p0);
        int OnStartButtonPressed(IMMERSIVELAUNCHERSHOWMETHOD showMethod, IMMERSIVELAUNCHERDISMISSMETHOD dismissMethod);
        int SetForeground();
        int ConnectToMonitor(IImmersiveMonitor monitor);
        int GetMonitor(out IImmersiveMonitor monitor);
        int OnFirstSignAnimationFinished();
        int Prelaunch();
    }
}
