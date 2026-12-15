using System;
using System.Runtime.InteropServices;

namespace WindowsLive.Services;

/// <summary>
/// Tells whether any app is capturing from the default microphone right now, by asking Windows for the
/// active capture audio sessions (the same sessions the system uses for its microphone indicator).
/// </summary>
internal static class MicrophoneProbe
{
    private const int ECapture = 1;
    private const int ERole_Console = 0;
    private const int AudioSessionStateActive = 1;
    private const int ClsctxAll = 23;

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        int EnumAudioEndpoints(int dataFlow, int stateMask, out IntPtr devices);
        int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        int Activate(ref Guid iid, int clsctx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object iface);
    }

    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionManager2
    {
        int GetAudioSessionControl(IntPtr sessionGuid, int flags, out IntPtr control);
        int GetSimpleAudioVolume(IntPtr sessionGuid, int flags, out IntPtr volume);
        int GetSessionEnumerator(out IAudioSessionEnumerator sessions);
    }

    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionEnumerator
    {
        int GetCount(out int count);
        int GetSession(int index, out IAudioSessionControl session);
    }

    [ComImport, Guid("F4B1A599-7266-4319-A8CA-E70ACB11E8CD"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionControl
    {
        int GetState(out int state);
    }

    private static readonly Guid MMDeviceEnumeratorClsid = new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E");

    /// <summary>True when at least one app is recording from the default microphone. False if Windows cannot say.</summary>
    public static bool CaptureActive()
    {
        IMMDeviceEnumerator? enumerator = null;
        IMMDevice? device = null;
        IAudioSessionEnumerator? sessions = null;
        try
        {
            enumerator = (IMMDeviceEnumerator)Activator.CreateInstance(Type.GetTypeFromCLSID(MMDeviceEnumeratorClsid)!)!;
            if (enumerator.GetDefaultAudioEndpoint(ECapture, ERole_Console, out device) != 0 || device == null) return false;

            var iid = typeof(IAudioSessionManager2).GUID;
            device.Activate(ref iid, ClsctxAll, IntPtr.Zero, out object manager);
            var sessionManager = (IAudioSessionManager2)manager;
            sessionManager.GetSessionEnumerator(out sessions);

            sessions.GetCount(out int count);
            for (int i = 0; i < count; i++)
            {
                IAudioSessionControl? session = null;
                try
                {
                    sessions.GetSession(i, out session);
                    if (session != null && session.GetState(out int state) == 0 && state == AudioSessionStateActive) return true;
                }
                finally
                {
                    if (session != null) Marshal.ReleaseComObject(session);
                }
            }
            return false;
        }
        finally
        {
            if (sessions != null) Marshal.ReleaseComObject(sessions);
            if (device != null) Marshal.ReleaseComObject(device);
            if (enumerator != null) Marshal.ReleaseComObject(enumerator);
        }
    }
}