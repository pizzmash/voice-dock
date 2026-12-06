using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace VoiceDock.Research
{
    // Windows Core Audio vtable order follows mmdeviceapi.h and audiopolicy.h.
    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    class MMDeviceEnumerator {}

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDeviceEnumerator { void EnumAudioEndpoints(int flow, uint states, out IDevices devices); }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDevices { void GetCount(out uint count); void Item(uint index, out IDevice device); }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDevice { void Activate(ref Guid iid, uint context, IntPtr args, [MarshalAs(UnmanagedType.Interface)] out IManager manager); }

    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IManager {
        void GetAudioSessionControl(); void GetSimpleAudioVolume(); // Unused slots
        void GetSessionEnumerator(out ISessions sessions);
    }

    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ISessions {
        void GetCount(out int count);
        void GetSession(int index, [MarshalAs(UnmanagedType.IUnknown)] out object session);
    }

    [ComImport, Guid("bfb7ff88-7239-4fc9-8fa2-07c950be9c6d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IControl {
        void GetState(out int state);
        void GetDisplayName(); void SetDisplayName(); void GetIconPath(); void SetIconPath();
        void GetGroupingParam(); void SetGroupingParam(); void RegisterAudioSessionNotification();
        void UnregisterAudioSessionNotification(); void GetSessionIdentifier(); void GetSessionInstanceIdentifier();
        [PreserveSig] int GetProcessId(out uint processId);
    }

    public class RenderSessions {
        public int Endpoints, Sessions, DiscordSessions, DiscordActive, AmbiguousOwner, Errors;
        public static RenderSessions Inspect(uint[] discordPids) {
            var result = new RenderSessions();
            var target = new HashSet<uint>(discordPids);
            var enumerator = (IDeviceEnumerator)new MMDeviceEnumerator();
            IDevices devices;
            enumerator.EnumAudioEndpoints(0, 1, out devices); // Render, active endpoints
            uint count;
            devices.GetCount(out count);
            for (uint i = 0; i < count; i++) {
                try {
                    IDevice device;
                    devices.Item(i, out device);
                    IManager manager;
                    var iid = typeof(IManager).GUID;
                    device.Activate(ref iid, 23, IntPtr.Zero, out manager);
                    ISessions sessions;
                    manager.GetSessionEnumerator(out sessions);
                    int n;
                    sessions.GetCount(out n);
                    result.Endpoints++;
                    for (int j = 0; j < n; j++) {
                        object entry;
                        sessions.GetSession(j, out entry);
                        var control = (IControl)entry;
                        uint pid;
                        int hr = control.GetProcessId(out pid);
                        result.Sessions++;
                        if (hr < 0) { result.Errors++; continue; }
                        if (hr != 0) { result.AmbiguousOwner++; continue; }
                        if (!target.Contains(pid)) continue;
                        result.DiscordSessions++;
                        int state;
                        control.GetState(out state);
                        if (state == 1) result.DiscordActive++;
                    }
                } catch (COMException) { result.Errors++; }
            }
            return result;
        }
    }
}
