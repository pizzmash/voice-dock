using System;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Markup;
using System.Reflection;

namespace VoiceDock
{
    internal static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            if(Array.IndexOf(args,"--lang=en")>=0)Localize.English=true;
            else if(Array.IndexOf(args,"--lang=ja")>=0)Localize.English=false;
            bool first;
            bool bridge=Array.IndexOf(args,"--pcm-bridge")>=0;
            string scope=bridge?".Bridge":"";
            using(var reopen=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\VoiceDock.ShowWindow"+scope))
            using(var mutex=new Mutex(true,@"Local\VoiceDock.Desktop"+scope,out first)){
                if(!first){if(Array.IndexOf(args,"--tray")<0)reopen.Set();return;}
                try{
                    var app=new Application{ShutdownMode=ShutdownMode.OnMainWindowClose};
                    LoadTheme(app);
                    string folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"VoiceDock");
                    if(bridge)folder=Path.Combine(folder,"Bridge");
                    using(var studio=new Studio(folder,Array.IndexOf(args,"--demo")>=0,bridge?(Func<bool,IVoiceInput>)delegate(bool demo){
                        return demo?(IVoiceInput)new DemoInput():new AdapterInput("VoiceDock.Pcm.v1."+System.Diagnostics.Process.GetCurrentProcess().SessionId);
                    }:null)){
                        var window=new DockWindow(studio);
                        app.MainWindow=window;
                        var registration=ThreadPool.RegisterWaitForSingleObject(reopen,delegate{
                            if(!app.Dispatcher.HasShutdownStarted)app.Dispatcher.BeginInvoke(new Action(window.Restore));
                        },null,-1,false);
                        try{
                            // Run(window) schedules Show even for a tray-only sign-in.
                            if(Array.IndexOf(args,"--tray")>=0)app.Run();
                            else app.Run(window);
                        }finally{registration.Unregister(null);}
                    }
                }catch(Exception e){MessageBox.Show(e.GetBaseException().Message,"VoiceDock",MessageBoxButton.OK,MessageBoxImage.Error);}
            }
        }
        internal static void LoadTheme(Application app){
            using(var s=Assembly.GetExecutingAssembly().GetManifestResourceStream("VoiceDock.Theme.xaml"))
                app.Resources.MergedDictionaries.Add((ResourceDictionary)XamlReader.Load(s));
        }
    }
}
