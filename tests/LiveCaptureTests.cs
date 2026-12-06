using System;
using System.Diagnostics;


using System.Reflection;
using System.Threading;

namespace VoiceDock
{
    internal static class LiveCaptureTests
    {
        static void Require(bool condition, string message) { if (!condition) throw new Exception(message); }
        static int Main(string[] args)
        {
            try
            {
                if (args.Length == 2 && args[0] == "--tone") { Tone(int.Parse(args[1])); return 0; }
                if (args.Length == 2 && args[0] == "--tree")
                {
                    using (Process child = Launch("--tone " + args[1])) { Console.WriteLine("ready"); Console.Out.Flush(); Console.ReadLine(); End(child); }
                    return 0;
                }
                Frames();
                if (args.Length > 0 && args[0] == "--discovery")
                {
                    using (Process target = LiveCaptureTarget.Find())
                    {
                        Require(target != null, "No signed Discord main process found.");
                        var client = LiveCaptureCom.Activate(target.Id);
                        LiveCaptureCom.Release(client);
                        Console.WriteLine("Signed Discord root found and Windows activated its process-loopback device. No stream started.");
                    }
                }
                if (args.Length > 0 && args[0] == "--audio") Signal(args.Length == 2 ? int.Parse(args[1]) : 10);
                return 0;
            }
            catch (Exception error) { Console.Error.WriteLine(error); return 1; }
        }

        static void Frames()
        {
            int outputs = 0;
            long last = -1;
            short[] stereo = new short[1920];
            for (int i = 0; i < stereo.Length; i += 2) { stereo[i] = 16384; stereo[i+1] = 0; }
            var sender = new LiveCaptureFrames(delegate(float[] samples, long time)
            {
                Require(samples.Length == 960 && time > last, "Frame size or timestamps");
                Require(samples[0] == (outputs == 1 ? 0f : 0.25f), "Mono average or silence");
                last = time; outputs++;
            });
            ulong baseQpc = 900000000000;
            sender.Push(stereo, 480, false, 0, baseQpc, 0);
            sender.Push(stereo, 480, false, 480, baseQpc+100000, 0);
            sender.Push(stereo, 960, true, 960, baseQpc+200000, 0);
            sender.Push(stereo, 480, false, 1920, baseQpc+400000, 0);
            sender.Push(stereo, 480, false, 3000, baseQpc+500000, 1);
            sender.Push(stereo, 480, false, 3480, 0, 4);
            Require(outputs == 2, "Discontinuity or timestamp error combined incomplete frames");
            sender.Push(stereo, 960, false, 3960, baseQpc+800000, 0);
            Require(outputs == 3 && last == (long)baseQpc/10000 + 80, "Clock after gap");
            int packetsAtZero = 0;
            var virtualDevice = new LiveCaptureFrames(delegate(float[] _, long time) { Require(time == (long)(baseQpc/10000) + packetsAtZero*20, "Virtual-device QPC"); packetsAtZero++; });
            for (int p=0; p<100; p++) virtualDevice.Push(stereo, 480, false, 0, baseQpc+(ulong)p*100000, 0);
            virtualDevice.Push(stereo, 960, false, 0, baseQpc, 1);
            Require(packetsAtZero == 50, "Valid virtual-device packets may all report position zero");
            Console.WriteLine("PASS capture frame assembly, stereo downmix, gap, bad timestamp, silence.");
        }

        static Process Launch(string args)
        {
            var process = Process.Start(new ProcessStartInfo(Assembly.GetExecutingAssembly().Location, args)
                { UseShellExecute=false, RedirectStandardInput=true, RedirectStandardOutput=true, CreateNoWindow=true });
            var ready = process.StandardOutput.ReadLineAsync();
            if (!ready.Wait(30000) || ready.Result != "ready") { End(process); process.Dispose(); throw new Exception("Test audio renderer never became ready"); }
            return process;
        }
        static void End(Process process)
        {
            if (process == null || process.HasExited) return;
            process.StandardInput.WriteLine("stop");
            Require(process.WaitForExit(5000), "Fixture process did not stop");
        }

        static void Tone(int hz)
        {
            using (var endpoint = new AudioOutput())
            using (var stop = new ManualResetEvent(false))
            {
                var input = new Thread(delegate() { Console.ReadLine(); stop.Set(); }) { IsBackground=true };
                input.Start();
                float[] buffer = new float[480];
                for (int i = 0; i < buffer.Length; i++) buffer[i] = (float)(0.031*Math.Sin(2*Math.PI*hz*i/48000));
                var warmup = Stopwatch.StartNew();
                bool ready = false;
                while (!stop.WaitOne(0))
                {
                    endpoint.Push(buffer);
                    if (!ready && endpoint.FramesWritten > 4800)
                    {
                        Console.WriteLine("ready"); Console.Out.Flush(); ready = true;
                    }
                    if (!ready && warmup.ElapsedMilliseconds > 10000)
                        throw new Exception("Test render endpoint: " + endpoint.Status);
                    stop.WaitOne(10);
                }
            }
        }

        static double Projection(float[] samples, int hz)
        {
            double x=0, y=0;
            for (int i=0; i<samples.Length; i++)
            {
                double a=2*Math.PI*i*hz/48000;
                x+=samples[i]*Math.Cos(a); y+=samples[i]*Math.Sin(a);
            }
            return 2*Math.Sqrt(x*x+y*y)/samples.Length;
        }

        static void Signal(int seconds)
        {
            Require(seconds >= 2 && seconds <= 3600, "Use 2 to 3600 seconds");
            using (Process outside = Launch("--tone 1500"))
            using (Process first = Launch("--tree 600"))
            {
                Process second = null;
                int current = first.Id, accepted = 0, leaks = 0, oddTimestamps = 0;
                double peakA = 0, peakB = 0;
                int desired = 600;
                long previousTime = -1;
                object sync = new object();
                try
                {
                    using (var capture = new LiveCapture(delegate(float[] frame, long qpc)
                    {
                        lock (sync)
                        {
                            double a = Projection(frame, desired), b = Projection(frame, 1500);
                            peakA = Math.Max(a,peakA); peakB = Math.Max(b,peakB);
                            if (a > .002) accepted++;
                            if (b > .002) leaks++;
                            if ((previousTime >= 0 && qpc < previousTime) || Math.Abs(LiveCapture.NowMilliseconds()-qpc)>1000) oddTimestamps++;
                            previousTime = qpc;
                        }
                    }, delegate {
                        int target = Volatile.Read(ref current);
                        if (target == 0) return null;
                        try { return Process.GetProcessById(target); } catch (ArgumentException) { return null; }
                    }))
                    {
                        capture.Start();
                        Thread.Sleep(seconds*1000);
                        lock (sync)
                        {
                            Console.WriteLine("A frames={0} desired={1} leaks={2} badClock={3} peak={4:F4}/{5:F4} errors={6} gaps={7} status={8}",
                                capture.Frames, accepted, leaks, oddTimestamps, peakA, peakB, capture.TimestampErrors, capture.Discontinuities, capture.Status);
                            Console.WriteLine("packets={0} pos={1} qpcSpan={2} ms", capture.Packets, capture.DevicePosition, (capture.LastPacketQpc-capture.FirstPacketQpc)/10000);
                            Require(accepted >= 40 && leaks == 0 && oddTimestamps == 0, "Target-tree tone isolation/clock failed");
                        }
                        Volatile.Write(ref current, 0);
                        End(first);
                        var wait = Stopwatch.StartNew();
                        while (capture.Connected && wait.ElapsedMilliseconds < 4000) Thread.Sleep(30);
                        Require(!capture.Connected, "Exit not detected");
                        second = Launch("--tree 900");
                        lock (sync) { desired = 900; accepted = 0; }
                        Volatile.Write(ref current, second.Id);
                        wait.Restart();
                        while (wait.ElapsedMilliseconds < 6000)
                        {
                            lock (sync) if (accepted > 40) break;
                            Thread.Sleep(100);
                        }
                        lock (sync)
                        {
                            Require(capture.ProcessId == second.Id && accepted > 40 && leaks == 0 && oddTimestamps == 0, "Reconnection failed");
                            Console.WriteLine("B frames accepted={0} reconnect={1}ms", accepted, wait.ElapsedMilliseconds);
                        }
                    }
                }
                finally { End(second); if (second != null) second.Dispose(); End(first); End(outside); }
            }
        }
    }
}
