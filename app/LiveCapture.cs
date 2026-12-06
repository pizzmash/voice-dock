using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace VoiceDock
{
    internal sealed class LiveCapture : IMixCapture
    {
        readonly object lifecycle = new object();
        readonly ManualResetEvent stop = new ManualResetEvent(false);
        readonly Func<Process> find;
        readonly Action<float[],long> deliver;
        Thread worker;
        bool disposed;
        volatile string status = "キャプチャ停止";
        volatile int pid;
        volatile bool connected;
        long frames, discontinuities, timestampErrors, packets, lastPosition, firstPacketQpc, lastPacketQpc;

        public LiveCapture(Action<float[],long> onFrame) : this(onFrame, LiveCaptureTarget.Find) { }
        internal LiveCapture(Action<float[],long> onFrame, Func<Process> findTarget)
        {
            if (onFrame == null || findTarget == null) throw new ArgumentNullException();
            deliver = onFrame;
            find = findTarget;
        }
        public string Status { get { return status; } }
        public int ProcessId { get { return pid; } }
        public bool Connected { get { return connected; } }
        public long Packets { get { return Interlocked.Read(ref packets); } }
        internal long DevicePosition { get { return Interlocked.Read(ref lastPosition); } }
        internal long FirstPacketQpc { get { return Interlocked.Read(ref firstPacketQpc); } }
        internal long LastPacketQpc { get { return Interlocked.Read(ref lastPacketQpc); } }
        public long Frames { get { return Interlocked.Read(ref frames); } }
        public long Discontinuities { get { return Interlocked.Read(ref discontinuities); } }
        public long TimestampErrors { get { return Interlocked.Read(ref timestampErrors); } }

        public static long NowMilliseconds()
        {
            long t = Stopwatch.GetTimestamp(), f = Stopwatch.Frequency;
            return t / f * 1000 + t % f * 1000 / f;
        }

        public void Start()
        {
            lock (lifecycle)
            {
                if (disposed) throw new ObjectDisposedException("LiveCapture");
                if (worker != null) return;
                worker = new Thread(Run) { IsBackground = true, Name = "VoiceDock Discord WASAPI" };
                worker.SetApartmentState(ApartmentState.MTA);
                worker.Start();
            }
        }

        void Run()
        {
            try
            {
                while (!stop.WaitOne(0))
                {
                    try
                    {
                        using (Process target = find())
                        {
                            if (target == null) status = "Discord メインプロセスを待機中";
                            else
                            {
                                pid = target.Id;
                                status = "Discord 音声キャプチャを接続中";
                                Capture(target);
                                status = "Discord の再起動を待機中";
                            }
                        }
                    }
                    catch (Exception error)
                    {
                        status = String.Format("Discord 音声キャプチャ再接続待ち (0x{0:X8})", error.HResult);
                        if (error is InvalidOperationException || error is TimeoutException) status += " " + error.Message;
                    }
                    finally { connected = false; pid = 0; }
                    stop.WaitOne(1200);
                }
            }
            finally
            {
                connected = false; pid = 0; status = "キャプチャ停止";
                lock (lifecycle) { if (disposed) stop.Dispose(); }
            }
        }

        void Capture(Process target)
        {
            LiveCaptureCom.IClient client = null;
            LiveCaptureCom.ICapture capture = null;
            bool started = false;
            using (var ready = new AutoResetEvent(false))
            try
            {
                client = LiveCaptureCom.Activate(target.Id);
                var format = new LiveCaptureCom.WaveFormat { Format=1, Channels=2, Rate=48000, Bits=16,
                    Align=4, BytesPerSecond=192000 };
                const uint flags = 0x00020000 | 0x00040000 | 0x80000000; // loopback + event-driven + auto-convert
                client.Initialize(0, flags, 0, 0, ref format, IntPtr.Zero);
                Guid iid = typeof(LiveCaptureCom.ICapture).GUID;
                client.GetService(ref iid, out capture);
                client.SetEventHandle(ready.SafeWaitHandle.DangerousGetHandle());
                client.Start();
                started = true;
                connected = true;
                status = "Discord のミックス音声を取得中";
                var waits = new WaitHandle[] { stop, ready };
                var assemble = new LiveCaptureFrames(delegate(float[] samples, long stamp) {
                    deliver(samples, stamp);
                    Interlocked.Increment(ref frames);
                });
                short[] stereo = new short[4096];
                long nextCheck = 0;
                while (WaitHandle.WaitAny(waits, 250) != 0)
                {
                    long now = NowMilliseconds();
                    if (now >= nextCheck)
                    {
                        if (target.HasExited) return;
                        nextCheck = now + 250;
                    }
                    uint available;
                    capture.GetNextPacketSize(out available);
                    while (available != 0 && !stop.WaitOne(0))
                    {
                        IntPtr data; uint count, packetFlags; ulong position, qpc;
                        int result = capture.GetBuffer(out data, out count, out packetFlags, out position, out qpc);
                        Marshal.ThrowExceptionForHR(result);
                        if (count == 0) break;
                        Interlocked.Increment(ref packets);
                        Interlocked.Exchange(ref lastPosition, (long)position);
                        Interlocked.CompareExchange(ref firstPacketQpc, (long)qpc, 0);
                        Interlocked.Exchange(ref lastPacketQpc, (long)qpc);
                        bool silent = (packetFlags & 2) != 0;
                        try
                        {
                            int required = checked((int)count * 2);
                            if (!silent)
                            {
                                if (stereo.Length < required) stereo = new short[required];
                                Marshal.Copy(data, stereo, 0, required);
                            }
                        }
                        finally { capture.ReleaseBuffer(count); }
                        if ((packetFlags & 1) != 0) Interlocked.Increment(ref discontinuities);
                        if ((packetFlags & 4) != 0 || qpc == 0) Interlocked.Increment(ref timestampErrors);
                        assemble.Push(stereo, (int)count, silent, position, qpc, packetFlags);
                        capture.GetNextPacketSize(out available);
                    }
                }
            }
            finally
            {
                connected = false;
                if (started) try { client.Stop(); } catch (COMException) { }
                LiveCaptureCom.Release(capture);
                LiveCaptureCom.Release(client);
            }
        }

        public void Dispose()
        {
            Thread running;
            lock (lifecycle)
            {
                if (disposed) return;
                disposed = true;
                running = worker;
                stop.Set();
                if (running == null) stop.Dispose();
            }
            if (running != null && running != Thread.CurrentThread) running.Join(6000);
        }
    }

    internal sealed class LiveCaptureFrames
    {
        readonly Action<float[],long> deliver;
        float[] frame = new float[960];
        int filled;
        long start, newestStartMs = -1;
        ulong nextPosition, lastPosition;
        long nextQpc;
        bool known;
        public LiveCaptureFrames(Action<float[],long> callback) { deliver = callback; }

        public void Push(short[] stereo, int count, bool silent, ulong position, ulong qpc, uint flags)
        {
            if ((flags & 4) != 0 || qpc == 0) { filled = 0; known = false; return; }
            // The process-loopback virtual device may always report device position zero.
            // Its independently reported QPC still identifies packet start on the common clock.
            bool positionKnown = lastPosition != 0 || position != 0;
            bool positionGap = known && positionKnown && nextPosition != position;
            bool timeGap = known && Math.Abs((long)qpc - nextQpc) > 30000; // 3 ms QPC jitter tolerance
            if ((flags & 1) != 0 || positionGap || timeGap) filled = 0;
            lastPosition = position;
            nextPosition = position + (uint)count;
            nextQpc = (long)qpc + (long)count * 10000000 / 48000;
            known = true;
            for (int i = 0; i < count; i++)
            {
                if (filled == 0) start = (long)qpc + (long)i * 10000000 / 48000;
                frame[filled++] = silent ? 0 : (stereo[2*i] + stereo[2*i+1]) / 65536f;
                if (filled != frame.Length) continue;
                long stamp = start / 10000;
                if (stamp > newestStartMs)
                {
                    deliver(frame, stamp);
                    newestStartMs = stamp;
                    frame = new float[960];
                }
                filled = 0;
            }
        }
    }
}
