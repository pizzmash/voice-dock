using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace VoiceDock
{
    [ComVisible(true), Guid("41D949AB-9862-444A-80F6-C261334DA5EB"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface ILiveActivationNotify
    {
        [PreserveSig] int ActivateCompleted(IntPtr operation);
    }

    [ComVisible(true), Guid("94EA2B94-E9CC-49E0-C0FF-EE64CA8F5B90"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface ILiveAgile { }

    [ComVisible(true), ClassInterface(ClassInterfaceType.None)]
    public sealed class LiveActivationNotify : ILiveActivationNotify, ILiveAgile
    {
        internal bool Completed;
        public int ActivateCompleted(IntPtr operation)
        {
            lock (this) { Completed = true; Monitor.PulseAll(this); }
            return 0;
        }
    }

    internal static class LiveCaptureCom
    {
        [DllImport("Mmdevapi.dll", ExactSpelling=true, CharSet=CharSet.Unicode)]
        static extern int ActivateAudioInterfaceAsync(string path, ref Guid iid, ref Variant parameters,
            ILiveActivationNotify callback, out IOperation operation);

        [StructLayout(LayoutKind.Explicit, Size=24)]
        struct Variant
        {
            [FieldOffset(0)] public ushort Type;
            [FieldOffset(8)] public uint Length;
            [FieldOffset(16)] public IntPtr Payload;
        }

        [ComImport, Guid("72A22D78-CDE4-431D-B8CC-843A71199B6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IOperation { void GetActivateResult(out int activation, [MarshalAs(UnmanagedType.IUnknown)] out object client); }

        [StructLayout(LayoutKind.Sequential, Pack=2)]
        internal struct WaveFormat
        {
            public ushort Format, Channels;
            public uint Rate, BytesPerSecond;
            public ushort Align, Bits, Extra;
        }

        [ComImport, Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        internal interface IClient
        {
            void Initialize(int share, uint flags, long duration, long period, ref WaveFormat format, IntPtr id);
            void GetBufferSize(out uint frames);
            void GetStreamLatency(out long value);
            void GetCurrentPadding(out uint frames);
            void IsFormatSupported(int share, IntPtr format, IntPtr closest);
            void GetMixFormat(out IntPtr format);
            void GetDevicePeriod(out long defaultPeriod, out long minimumPeriod);
            void Start();
            void Stop();
            void Reset();
            void SetEventHandle(IntPtr handle);
            void GetService(ref Guid iid, out ICapture service);
        }

        [ComImport, Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        internal interface ICapture
        {
            [PreserveSig] int GetBuffer(out IntPtr data, out uint frames, out uint flags, out ulong devicePosition, out ulong qpc);
            void ReleaseBuffer(uint frames);
            void GetNextPacketSize(out uint frames);
        }

        internal static IClient Activate(int pid)
        {
            IntPtr payload = Marshal.AllocHGlobal(12);
            IOperation operation = null;
            try
            {
                Marshal.WriteInt32(payload, 0, 1); // AUDIOCLIENT_ACTIVATION_TYPE_PROCESS_LOOPBACK
                Marshal.WriteInt32(payload, 4, pid);
                Marshal.WriteInt32(payload, 8, 0); // include this process tree
                var variant = new Variant { Type = 65, Length = 12, Payload = payload };
                Guid iid = typeof(IClient).GUID;
                var completion = new LiveActivationNotify();
                int result = ActivateAudioInterfaceAsync(@"VAD\Process_Loopback", ref iid, ref variant, completion, out operation);
                Marshal.ThrowExceptionForHR(result);
                lock (completion)
                {
                    if (!completion.Completed && !Monitor.Wait(completion, 5000))
                        throw new TimeoutException("WASAPI プロセスキャプチャの初期化がタイムアウト");
                }
                object client;
                operation.GetActivateResult(out result, out client);
                Marshal.ThrowExceptionForHR(result);
                return (IClient)client;
            }
            finally { Release(operation); Marshal.FreeHGlobal(payload); }
        }

        internal static void Release(object obj)
        {
            if (obj != null && Marshal.IsComObject(obj)) Marshal.ReleaseComObject(obj);
        }
    }
}
