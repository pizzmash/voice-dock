using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;
using Microsoft.Win32.SafeHandles;

namespace VoiceDock
{
    internal static class LiveRpcPeer
    {
        [DllImport("kernel32.dll",SetLastError=true)]
        static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe,out uint id);
        [DllImport("wintrust.dll",ExactSpelling=true,CharSet=CharSet.Unicode)]
        static extern int WinVerifyTrust(IntPtr hwnd,[In] ref Guid action,[In] ref TrustData data);
        [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
        struct FileInfoNative
        {
            public uint size;
            [MarshalAs(UnmanagedType.LPWStr)] public string path;
            public IntPtr file,subject;
        }
        [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
        struct TrustData
        {
            public uint size;
            public IntPtr policy,sip;
            public uint ui,revocation,choice;
            public IntPtr info;
            public uint action;
            public IntPtr state,url;
            public uint flags,context;
            public IntPtr signatureSettings;
        }
        internal static bool IsDiscord(NamedPipeClientStream pipe)
        {
            uint id;
            if(!GetNamedPipeServerProcessId(pipe.SafePipeHandle,out id)) return false;
            using(var proc=Process.GetProcessById(checked((int)id)))
            {
                var path=proc.MainModule.FileName;
                if(!String.Equals(Path.GetFileName(path),"Discord.exe",StringComparison.OrdinalIgnoreCase)) return false;
                var info=new FileInfoNative {size=(uint)Marshal.SizeOf(typeof(FileInfoNative)),path=path};
                var mem=Marshal.AllocHGlobal((int)info.size);
                Marshal.StructureToPtr(info,mem,false);
                try
                {
                    var trust=new TrustData {size=(uint)Marshal.SizeOf(typeof(TrustData)),ui=2,choice=1,info=mem,
                        flags=0x1000}; // Use cached trust data without network lookup on each reconnect.
                    var policy=new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");
                    if(WinVerifyTrust(new IntPtr(-1),ref policy,ref trust)!=0) return false;
                    using(var signed=X509Certificate.CreateFromSignedFile(path))
                    using(var cert=new X509Certificate2(signed))
                        return String.Equals(cert.GetNameInfo(X509NameType.SimpleName,false).TrimEnd('.'),"Discord Inc",
                            StringComparison.OrdinalIgnoreCase);
                }
                finally
                {
                    Marshal.DestroyStructure(mem,typeof(FileInfoNative));
                    Marshal.FreeHGlobal(mem);
                }
            }
        }
    }
}
