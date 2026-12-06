using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace VoiceDock
{
    // Only the output worker owns the audio client. A busy or disconnected endpoint
    // must never hold up the producer, OBS distribution, or the UI.
    public sealed class AudioOutput : IDisposable
    {
        private readonly object queueLock = new object();
        private readonly float[] queue = new float[48000 / 20]; // 50 ms maximum
        private readonly AutoResetEvent wake = new AutoResetEvent(false);
        private readonly Thread worker;
        private int readIndex, queued;
        private volatile string selected = "";
        private volatile string status = "出力を準備中";
        private volatile bool stopping;
        private long framesWritten;

        public AudioOutput()
        {
            worker = new Thread(Run) { IsBackground = true, Name = "VoiceDock WASAPI" };
            worker.SetApartmentState(ApartmentState.MTA);
            worker.Start();
        }

        public string Status { get { return status; } }
        public long FramesWritten { get { return Interlocked.Read(ref framesWritten); } }

        public static Dictionary<string, string> Devices()
        {
            var result = new Dictionary<string, string>();
            result.Add("", "Windows の既定の出力");
            IDevices devices = null;
            IDeviceEnumerator enumerator = null;
            try
            {
                enumerator = (IDeviceEnumerator)new Enumerator();
                enumerator.EnumAudioEndpoints(0, 1, out devices);
                uint count;
                devices.GetCount(out count);
                for (uint index = 0; index < count; index++)
                {
                    IDevice device = null;
                    try
                    {
                        devices.Item(index, out device);
                        string id;
                        device.GetId(out id);
                        result[id] = NameOf(device);
                    }
                    catch (COMException) { /* Endpoint removed during enumeration. */ }
                    finally { Release(device); }
                }
            }
            catch (COMException) { /* Windows Audio may be restarting. */ }
            finally { Release(devices); Release(enumerator); }
            return result;
        }

        public void Select(string id)
        {
            id = id ?? "";
            lock (queueLock)
            {
                if (stopping || String.Equals(selected, id, StringComparison.Ordinal)) return;
                selected = id;
                queued = 0;
                wake.Set();
            }
        }

        public void Push(float[] mono)
        {
            if (mono == null || mono.Length == 0 || !Monitor.TryEnter(queueLock)) return;
            try
            {
                if (stopping) return;
                int count = Math.Min(queue.Length, mono.Length);
                int skipped = Math.Max(0, queued + count - queue.Length);
                readIndex = (readIndex + skipped) % queue.Length;
                queued -= skipped;
                int writeIndex = (readIndex + queued) % queue.Length;
                int first = Math.Min(count, queue.Length - writeIndex);
                Array.Copy(mono, mono.Length - count, queue, writeIndex, first);
                Array.Copy(mono, mono.Length - count + first, queue, 0, count - first);
                queued += count;
                wake.Set();
            }
            finally { Monitor.Exit(queueLock); }
        }

        private int ReadStereo(float[] stereo, int maxFrames)
        {
            lock (queueLock)
            {
                int count = Math.Min(queued, maxFrames);
                for (int i = 0; i < count; i++)
                {
                    float sample = queue[readIndex];
                    stereo[i * 2] = sample;
                    stereo[i * 2 + 1] = sample;
                    readIndex = (readIndex + 1) % queue.Length;
                }
                queued -= count;
                return count;
            }
        }

        private void Run()
        {
            while (!stopping)
            {
                string choice = selected;
                try { Render(choice); }
                catch (Exception ex)
                {
                    status = String.Format("出力を再接続中 (0x{0:X8})", ex.HResult);
                    lock (queueLock) { queued = 0; }
                    var retry = Stopwatch.StartNew();
                    while (!stopping && selected == choice && retry.ElapsedMilliseconds < 1000)
                        wake.WaitOne(100);
                }
            }
            status = "出力停止";
        }

        private void Render(string choice)
        {
            IDeviceEnumerator devices = null;
            IDevice endpoint = null;
            IAudioClient client = null;
            IRenderClient render = null;
            bool started = false;
            try
            {
                devices = (IDeviceEnumerator)new Enumerator();
                if (choice.Length == 0) devices.GetDefaultAudioEndpoint(0, 1, out endpoint);
                else devices.GetDevice(choice, out endpoint);
                string endpointId;
                endpoint.GetId(out endpointId);
                string name = NameOf(endpoint);
                Guid clientId = typeof(IAudioClient).GUID;
                endpoint.Activate(ref clientId, 23, IntPtr.Zero, out client);
                var format = new WaveFormat { Tag = 3, Channels = 2, Rate = 48000,
                    BytesPerSecond = 384000, BlockAlign = 8, Bits = 32 };
                const uint convert = 0x80000000u;
                const uint quality = 0x08000000u;
                client.Initialize(0, convert | quality, 300000L, 0, ref format, IntPtr.Zero);
                uint bufferFrames;
                client.GetBufferSize(out bufferFrames);
                Guid renderId = typeof(IRenderClient).GUID;
                client.GetService(ref renderId, out render);
                var stereo = new float[checked((int)bufferFrames * 2)];
                client.Start();
                started = true;
                status = "出力準備完了 · " + name;
                var deviceCheck = Stopwatch.StartNew();
                while (!stopping && selected == choice)
                {
                    uint padding;
                    client.GetCurrentPadding(out padding);
                    int frames = ReadStereo(stereo, (int)(bufferFrames - padding));
                    if (frames > 0)
                    {
                        IntPtr target;
                        render.GetBuffer((uint)frames, out target);
                        Marshal.Copy(stereo, 0, target, frames * 2);
                        render.ReleaseBuffer((uint)frames, 0);
                        Interlocked.Add(ref framesWritten, frames);
                    }
                    if (choice.Length == 0 && deviceCheck.ElapsedMilliseconds >= 1000)
                    {
                        if (!IsDefault(devices, endpointId)) break;
                        deviceCheck.Restart();
                    }
                    wake.WaitOne(4);
                }
            }
            finally
            {
                if (started)
                {
                    try { client.Stop(); } catch (COMException) {}
                }
                Release(render); Release(client); Release(endpoint); Release(devices);
            }
        }

        private static bool IsDefault(IDeviceEnumerator devices, string id)
        {
            IDevice current = null;
            try
            {
                devices.GetDefaultAudioEndpoint(0, 1, out current);
                string currentId;
                current.GetId(out currentId);
                return String.Equals(currentId, id, StringComparison.Ordinal);
            }
            finally { Release(current); }
        }

        private static string NameOf(IDevice device)
        {
            IPropertyStore store = null;
            var value = new Variant();
            try
            {
                device.OpenPropertyStore(0, out store);
                var key = new Key { Format = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), Id = 14 };
                store.GetValue(ref key, out value);
                return value.Type == 31 ? Marshal.PtrToStringUni(value.Pointer) : "オーディオ出力";
            }
            finally { PropVariantClear(ref value); Release(store); }
        }

        public void Dispose()
        {
            lock (queueLock)
            {
                if (stopping) return;
                stopping = true;
                wake.Set();
            }
            worker.Join();
            wake.Dispose();
        }

        private static void Release(object com)
        {
            if (com != null) Marshal.ReleaseComObject(com);
        }

        [StructLayout(LayoutKind.Sequential, Pack = 2)]
        private struct WaveFormat
        {
            public ushort Tag, Channels;
            public uint Rate, BytesPerSecond;
            public ushort BlockAlign, Bits, Extra;
        }
        [StructLayout(LayoutKind.Sequential)]
        private struct Key { public Guid Format; public uint Id; }
        [StructLayout(LayoutKind.Explicit, Size = 24)]
        private struct Variant
        {
            [FieldOffset(0)] public ushort Type;
            [FieldOffset(8)] public IntPtr Pointer;
        }
        [DllImport("ole32.dll")] private static extern int PropVariantClear(ref Variant value);

        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] private class Enumerator {}
        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IDeviceEnumerator
        {
            void EnumAudioEndpoints(int flow, uint mask, out IDevices endpoints);
            void GetDefaultAudioEndpoint(int flow, int role, out IDevice endpoint);
            void GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IDevice endpoint);
        }
        [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IDevices
        {
            void GetCount(out uint count); void Item(uint index, out IDevice endpoint);
        }
        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IDevice
        {
            void Activate(ref Guid iid, uint context, IntPtr args, [MarshalAs(UnmanagedType.Interface)] out IAudioClient client);
            void OpenPropertyStore(uint mode, out IPropertyStore store);
            void GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
        }
        [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IPropertyStore
        {
            void GetCount(out uint count); void GetAt(uint index, out Key key);
            void GetValue(ref Key key, out Variant value);
        }
        [ComImport, Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioClient
        {
            void Initialize(int mode, uint flags, long duration, long periodicity, ref WaveFormat format, IntPtr session);
            void GetBufferSize(out uint frames); void GetStreamLatency(out long latency);
            void GetCurrentPadding(out uint frames); void IsFormatSupported(); void GetMixFormat();
            void GetDevicePeriod(); void Start(); void Stop(); void Reset(); void SetEventHandle(IntPtr handle);
            void GetService(ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out IRenderClient service);
        }
        [ComImport, Guid("F294ACFC-3146-4483-A7BF-ADDCA7C260E2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IRenderClient
        {
            void GetBuffer(uint frames, out IntPtr data); void ReleaseBuffer(uint frames, uint flags);
        }
    }
}
