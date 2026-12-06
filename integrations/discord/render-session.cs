using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Media;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using VoiceDock.Research;

namespace VoiceDock.DiscordRender {
    // First 11 slots have the order of IAudioSessionControl(2) in audiopolicy.h.
    [ComImport, Guid("bfb7ff88-7239-4fc9-8fa2-07c950be9c6d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IInstance {
        void GetState(out int state);
        void GetDisplayName(); void SetDisplayName(); void GetIconPath(); void SetIconPath();
        void GetGroupingParam(); void SetGroupingParam(); void RegisterAudioSessionNotification();
        void UnregisterAudioSessionNotification(); void GetSessionIdentifier();
        void GetSessionInstanceIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string id);
    }

    [ComImport, Guid("87ce5498-68d6-44e5-9215-6da47ef883d8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IVolume {
        void SetMasterVolume(); // unused
        void GetMasterVolume(out float volume);
        void SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid context);
        void GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
    }

    class Target {
        public string Id;
        public uint Pid;
        public IVolume Volume;
        public bool Muted { get { bool value; Volume.GetMute(out value); return value; } }
        public void Set(bool value) {
            var context = new Guid("94257afa-879c-46c9-8935-fa4cd3fcb455");
            Volume.SetMute(value, ref context);
            if (Muted != value) throw new IOException("Mute readback mismatch");
        }
    }

    class Scan {
        public int Endpoints, Sessions, Matching, Ambiguous, Errors;
        public List<Target> Active = new List<Target>();
        public void Print() {
            Console.WriteLine("endpoints={0} sessions={1} matched={2} active={3} sharedSkipped={4} errors={5}",
                Endpoints, Sessions, Matching, Active.Count, Ambiguous, Errors);
        }
    }

    class RenderProbe {
        static string ownImage = Process.GetCurrentProcess().MainModule.FileName;
        static string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

        static bool Matches(uint pid, int testPid) {
            if (pid == 0 || pid > Int32.MaxValue || (testPid != 0 && pid != testPid)) return false;
            using (var proc = Process.GetProcessById((int)pid)) {
                if (testPid != 0)
                    return String.Equals(proc.MainModule.FileName, ownImage, StringComparison.OrdinalIgnoreCase);
                // Deny targets outside the standard per-user desktop installation, including browser processes.
                string name = proc.ProcessName;
                if (!Regex.IsMatch(name, "^Discord(?:PTB|Canary)?$", RegexOptions.IgnoreCase)) return false;
                var exe = new FileInfo(proc.MainModule.FileName);
                return String.Equals(exe.Name, name + ".exe", StringComparison.OrdinalIgnoreCase)
                    && exe.Directory != null && Regex.IsMatch(exe.Directory.Name, @"^app-\d+(?:\.\d+)+$")
                    && exe.Directory.Parent != null
                    && String.Equals(exe.Directory.Parent.FullName, Path.Combine(local, name), StringComparison.OrdinalIgnoreCase);
            }
        }

        static Scan Enumerate(int testPid) {
            var scan = new Scan();
            var enumerator = (IDeviceEnumerator)new MMDeviceEnumerator();
            IDevices devices;
            enumerator.EnumAudioEndpoints(0, 1, out devices); // active render endpoints, no endpoint volume interface
            uint count; devices.GetCount(out count);
            for (uint i = 0; i < count; i++) {
                try {
                    IDevice device; devices.Item(i, out device);
                    var iid = typeof(IManager).GUID;
                    IManager manager; device.Activate(ref iid, 23, IntPtr.Zero, out manager);
                    ISessions sessions; manager.GetSessionEnumerator(out sessions);
                    int n; sessions.GetCount(out n); scan.Endpoints++;
                    for (int j = 0; j < n; j++) {
                        scan.Sessions++;
                        try {
                            object entry; sessions.GetSession(j, out entry);
                            uint pid; var control = (IControl)entry;
                            int hr = control.GetProcessId(out pid);
                            if (hr < 0) { scan.Errors++; continue; }
                            if (hr != 0) { scan.Ambiguous++; continue; }
                            if (!Matches(pid, testPid)) continue;
                            scan.Matching++;
                            int state; control.GetState(out state);
                            if (state != 1) continue;
                            string id; ((IInstance)entry).GetSessionInstanceIdentifier(out id);
                            scan.Active.Add(new Target { Id = id, Pid = pid, Volume = (IVolume)entry });
                        } catch (Exception) { scan.Errors++; }
                    }
                } catch (COMException) { scan.Errors++; }
            }
            return scan;
        }

        // The trial process alone mutes. Its parent holds the same session COM reference
        // and rolls back if the trial process terminates before its own finally.
        static int TrialWorker(string mode, int testPid, uint owner) {
            if (mode != "normal" && (mode != "crash" || testPid == 0)) return 2;
            string instance = Console.ReadLine();
            var target = Enumerate(testPid).Active.SingleOrDefault(x => x.Pid == owner && x.Id == instance);
            if (target == null || target.Muted) return 3;
            Console.WriteLine("armed");
            if (Console.ReadLine() != "commit" || target.Muted) { Console.WriteLine("skipped"); return 3; }
            try {
                target.Set(true);
                Console.WriteLine("muted");
                if (mode == "crash") Environment.Exit(17); // only available against the owned test source
                Thread.Sleep(1000);
            } finally { if (target.Muted) target.Set(false); }
            return 0;
        }

        static string ReadStatus(Process child, int timeout) {
            var line = child.StandardOutput.ReadLineAsync();
            if (!line.Wait(timeout)) throw new TimeoutException();
            return line.Result;
        }

        static void Probe(Target target, int testPid, bool simulateCrash) {
            if (target.Muted) { Console.WriteLine("skipped=already-muted restored=unchanged"); return; }
            if (target.Id.Contains("\n") || target.Id.Contains("\r")) throw new InvalidDataException();
            float originalLevel; target.Volume.GetMasterVolume(out originalLevel);
            var args = String.Format("worker {0} {1} {2}", simulateCrash ? "crash" : "normal", testPid, target.Pid);
            var settings = new ProcessStartInfo(ownImage, args) {
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardInput = true, RedirectStandardOutput = true
            };
            bool committed = false, backup = false, readback = false;
            using (var child = Process.Start(settings)) {
                try {
                    child.StandardInput.WriteLine(target.Id);
                    if (ReadStatus(child, 5000) != "armed" || target.Muted) throw new IOException("Could not arm");
                    committed = true;
                    child.StandardInput.WriteLine("commit");
                    child.StandardInput.Close();
                    string status = ReadStatus(child, 3000);
                    if (status == "skipped") committed = false;
                    if (status != "muted") throw new IOException("Missing mute acknowledgement");
                    readback = target.Muted;
                    if (!child.WaitForExit(3000)) throw new TimeoutException();
                    if (child.ExitCode != (simulateCrash ? 17 : 0)) throw new IOException("Trial worker failed");
                    if (!simulateCrash) committed = false; // normal worker verified its own restore
                } finally {
                    if (!child.HasExited) {
                        // Close stdin so an uncommitted worker exits. If a committed worker stalls,
                        // stop it before the backup restores the original mute flag.
                        try { child.StandardInput.Close(); } catch (InvalidOperationException) { }
                        if (!child.WaitForExit(1500)) {
                            child.Kill();
                            if (!child.WaitForExit(1500)) throw new TimeoutException();
                        }
                    }
                    if (committed && target.Muted) { target.Set(false); backup = true; }
                }
            }
            float level; target.Volume.GetMasterVolume(out level);
            if (!readback || target.Muted || level != originalLevel || (simulateCrash && !backup))
                throw new IOException("Independent readback failed");
            Console.WriteLine("muteReadback=true restored=true levelUnchanged=true backupRestore={0}", backup ? "true" : "false");
        }

        // Silent 16-bit mono PCM in a private playback process. No call audio is read.
        static MemoryStream SilentWave() {
            const int samples = 8000;
            var stream = new MemoryStream();
            var writer = new BinaryWriter(stream);
            writer.Write(Encoding.ASCII.GetBytes("RIFF")); writer.Write(36 + samples * 2);
            writer.Write(Encoding.ASCII.GetBytes("WAVEfmt ")); writer.Write(16); writer.Write((short)1);
            writer.Write((short)1); writer.Write(samples); writer.Write(samples * 2);
            writer.Write((short)2); writer.Write((short)16);
            writer.Write(Encoding.ASCII.GetBytes("data")); writer.Write(samples * 2); writer.Write(new byte[samples * 2]);
            writer.Flush(); stream.Position = 0;
            return stream;
        }

        static int OwnedTest() {
            int self = Process.GetCurrentProcess().Id;
            using (var audio = SilentWave())
            using (var player = new SoundPlayer(audio)) {
                player.Load(); player.PlayLooping();
                try {
                    Scan scan = null;
                    for (int i = 0; i < 20; i++) {
                        scan = Enumerate(self);
                        if (scan.Active.Count != 0) break;
                        Thread.Sleep(100);
                    }
                    scan.Print();
                    if (scan.Active.Count != 1) { Console.WriteLine("no-single-owned-session"); return 3; }
                    var target = scan.Active[0];
                    if (target.Muted) { Console.WriteLine("owned-session-started-muted"); return 3; }
                    Probe(target, self, false);
                    Probe(target, self, true);
                    try {
                        target.Set(true); Probe(target, self, false);
                        if (!target.Muted) throw new IOException("Initial mute lost");
                    } finally { if (target.Muted) target.Set(false); }
                    Console.WriteLine("owned-test=pass");
                } finally { player.Stop(); }
            }
            return 0;
        }

        [MTAThread]
        public static int Main(string[] args) {
            try {
                Console.CancelKeyPress += delegate(object sender, ConsoleCancelEventArgs ev) { ev.Cancel = true; };
                if (args.Length == 4 && args[0] == "worker")
                    return TrialWorker(args[1], Int32.Parse(args[2]), UInt32.Parse(args[3]));
                if (args.Length != 1) return 2;
                if (args[0] == "owned-test") return OwnedTest();
                if (args[0] != "inspect" && args[0] != "probe-discord") return 2;
                var scan = Enumerate(0); scan.Print();
                if (args[0] == "inspect") return scan.Errors == 0 ? 0 : 4;
                if (scan.Errors != 0 || scan.Active.Count != 1) { Console.WriteLine("skipped=ambiguous-or-unavailable"); return 3; }
                Probe(scan.Active[0], 0, false);
                return 0;
            } catch (Exception error) {
                Console.Error.WriteLine("render-probe-error={0} hresult={1:X8}", error.GetType().Name, error.HResult);
                return 1;
            }
        }
    }
}
