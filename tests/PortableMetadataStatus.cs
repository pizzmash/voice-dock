using System;
using System.Text;
using System.Diagnostics;
using System.Runtime.InteropServices;
internal static class PortableMetadataStatus {
    public static bool Found(int pid) {
        using(var process=Process.GetProcessById(pid)){
            IntPtr window=process.MainWindowHandle;if(window==IntPtr.Zero)return false;
            var root=System.Windows.Automation.AutomationElement.FromHandle(window);
            return root.Current.HelpText.Contains("参加者・発話状態を受信中");
        }
    }

    public static void Check(bool idle) {
        System.Threading.Mutex guard;if(System.Threading.Mutex.TryOpenExisting(@"Local\VoiceDock.Desktop.Bridge",out guard)){guard.Dispose();throw new Exception("Developer bridge already active");}
        string dist=AppDomain.CurrentDomain.BaseDirectory;
        string repo=System.IO.Directory.GetParent(dist.TrimEnd('\\')).FullName;
        Process app=null, helper=null;
        try {
            app=Start(System.IO.Path.Combine(dist,"VoiceDock.exe"),"--pcm-bridge",repo);
            System.Threading.Thread.Sleep(800);
            helper=Start("node.exe",idle?"integrations/discord/connect.mjs --silent --idle-only":"tests/discord-portable-input.mjs",repo);
            var clock=Stopwatch.StartNew();
            while(clock.ElapsedMilliseconds<28000 && !helper.HasExited && !app.HasExited){
                if(Found(app.Id)){Console.WriteLine(idle?"PASS: real Discord idle roster reached portable VoiceDock.exe":"PASS: fixture roster reached portable VoiceDock.exe");return;}
                System.Threading.Thread.Sleep(200);
            }
            if(helper.HasExited) Console.Error.WriteLine("Helper exited "+helper.ExitCode+" "+helper.StandardError.ReadToEnd());
            if(app.HasExited) Console.Error.WriteLine("Desktop exited "+app.ExitCode);
            throw new Exception("Portable EXE did not report receipt of metadata");
        } finally {
            foreach(var child in new Process[]{helper,app}) if(child!=null){
                if(!child.HasExited){child.Kill();child.WaitForExit(3000);}
                child.Dispose();
            }
        }
    }
    static Process Start(string file,string args,string repo) {
        return Process.Start(new ProcessStartInfo(file,args){WorkingDirectory=repo,
            UseShellExecute=false,CreateNoWindow=true,RedirectStandardError=file=="node.exe"});
    }
}
