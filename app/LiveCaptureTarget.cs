using System;
using System.Diagnostics;
using System.IO;
using System.Management;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;

namespace VoiceDock
{
    internal static class LiveCaptureTarget
    {
        internal static Process Find()
        {
            int session;
            using (var self = Process.GetCurrentProcess()) session = self.SessionId;
            // Evaluate the Chromium renderer switch inside WMI. Do not retrieve command lines.
            string query = "SELECT ProcessId FROM Win32_Process WHERE Name='Discord.exe' AND SessionId=" +
                session + " AND NOT (CommandLine LIKE '%--type=%')";
            Process result = null;
            try
            {
                using (var search = new ManagementObjectSearcher(query))
                using (var matches = search.Get())
                foreach (var item in matches)
                using (item)
                {
                    Process process = null;
                    try
                    {
                        process = Process.GetProcessById(Convert.ToInt32(item["ProcessId"]));
                        // Pin the process object across capture and reconnects, including PID reuse.
                        if (process.Handle == IntPtr.Zero || process.HasExited || !IsOfficial(process.MainModule.FileName)) continue;
                        if (result != null) throw new InvalidOperationException("複数の Discord メインプロセスを検出");
                        result = process;
                        process = null;
                    }
                    catch (ArgumentException) { } // PID already exited.
                    catch (System.ComponentModel.Win32Exception) { }
                    finally { if (process != null) process.Dispose(); }
                }
                return result;
            }
            catch { if (result != null) result.Dispose(); throw; }
        }

        static bool IsOfficial(string file)
        {
            // Match the publisher only after Windows has verified the file signature.
            if (!String.Equals(Path.GetFileName(file), "Discord.exe", StringComparison.OrdinalIgnoreCase)) return false;
            var trustFile = new TrustFile { Size = (uint)Marshal.SizeOf(typeof(TrustFile)), Path = file };
            IntPtr pointer = Marshal.AllocHGlobal(Marshal.SizeOf(trustFile));
            try
            {
                Marshal.StructureToPtr(trustFile, pointer, false);
                var data = new TrustData { Size = (uint)Marshal.SizeOf(typeof(TrustData)), Ui = 2, Choice = 1,
                    File = pointer, Flags = 0x1000 }; // cache-only verification, no network retrieval
                Guid action = new Guid("00AAC56B-CD44-11D0-8CC2-00C04FC295EE");
                if (WinVerifyTrust(new IntPtr(-1), ref action, ref data) != 0) return false;
                using (var signedFile = X509Certificate.CreateFromSignedFile(file))
                using (var certificate = new X509Certificate2(signedFile))
                    return String.Equals(certificate.GetNameInfo(X509NameType.SimpleName, false), "Discord Inc.", StringComparison.Ordinal);
            }
            finally { Marshal.DestroyStructure(pointer, typeof(TrustFile)); Marshal.FreeHGlobal(pointer); }
        }

        [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)]
        struct TrustFile { public uint Size; [MarshalAs(UnmanagedType.LPWStr)] public string Path; public IntPtr Handle, Subject; }
        [StructLayout(LayoutKind.Sequential)]
        struct TrustData
        {
            public uint Size; public IntPtr Policy, Sip; public uint Ui, Revocation, Choice; public IntPtr File;
            public uint StateAction; public IntPtr State, Url; public uint Flags, Context; public IntPtr SignatureSettings;
        }
        [DllImport("wintrust.dll", ExactSpelling=true)]
        static extern int WinVerifyTrust(IntPtr window, ref Guid action, ref TrustData data);
    }
}
