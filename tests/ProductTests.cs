using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Net;
using System.IO.Pipes;
using System.Text;

namespace VoiceDock
{
    static class ProductTests
    {
        static void Check(bool condition,string message) { if (!condition) throw new Exception(message); }
        static void Wait(Func<bool> condition,string message)
        {
            var clock=Stopwatch.StartNew();
            while(!condition()) { if(clock.ElapsedMilliseconds>5000) throw new Exception(message); Thread.Sleep(20); }
        }
        static void TestMicLevel()
        {
            var window = new ObsMicLevel();
            Check(!window.Observe(0).HasValue, "silence contributed a sample");
            for (int i=0; i<23; i++) Check(!window.Observe(0.1).HasValue, "short speech window");
            Check(Math.Abs(window.Observe(1).Value + 20) < 0.01, "peak changed typical speech level");
            Check(ObsMicLevel.Next(0,-16,-22) == -1, "loud mic step");
            Check(ObsMicLevel.Next(0,-22,-22) == 0, "balanced mic drift");
            Check(ObsMicLevel.Next(0,-32,-22) == 1, "quiet mic step");
            Check(ObsMicLevel.Next(6,-32,-22) == 6, "boost limit");
            Check(ObsMicLevel.Next(-100,-40,-22) == -100, "zero mic raised");
            Console.WriteLine("OBS mic PASS: speech median, shared target, deadband and gain limits");
        }

        static void MicFixture(int port)
        {
            var config = new ObsMicSettings { Enabled=true, Microphone="FixtureMic", Port=port };
            config.SetPassword(Environment.GetEnvironmentVariable("VOICEDOCK_FIXTURE_PASSWORD"));
            int speech = 0;
            using (var mic = new ObsMicControl(config, () => Volatile.Read(ref speech) == 1, () => -22))
            {
                string line;
                while ((line = Console.ReadLine()) != null)
                {
                    if (line == "quit") break;
                    Interlocked.Exchange(ref speech, line == "speak" ? 1 : 0);
                }
            }
        }

        static void TestSettings(string dir)
        {
            var first=new SettingsFile(dir);
            first.Data.Users["persistent"]=new ChannelSettings {ManualDb=-7,Mute=true};
            first.Save();first.Save();
            Check(String.IsNullOrEmpty(first.Notice),"save failed");
            File.WriteAllText(Path.Combine(dir,"settings.json"),"{broken");
            var recovered=new SettingsFile(dir);
            Check(recovered.Data.Users["persistent"].Mute && recovered.Data.Users["persistent"].ManualDb==-7,"backup restore failed");
            Console.WriteLine("Settings PASS: restore after invalid primary JSON");
        }
        static void Field(BinaryWriter writer,string text)
        {
            byte[] bytes=Encoding.UTF8.GetBytes(text);
            writer.Write((ushort)bytes.Length);writer.Write(bytes);
        }
        static void Member(BinaryWriter writer,string id,float sample)
        {
            Field(writer,id);Field(writer,"Test");Field(writer,"");writer.Write((byte)1);
            for(int j=0;j<960;j++)writer.Write(sample);
        }
        static void TestPipe()
        {
            string name="VoiceDock-Test-"+Guid.NewGuid().ToString("N");
            var input=new AdapterInput(name);
            try
            {
                using(var pipe=new NamedPipeClientStream(".",name,PipeDirection.Out))
                {
                    pipe.Connect(5000);
                    using(var w=new BinaryWriter(pipe))
                    {
                        w.Write(AdapterInput.Magic);w.Write((ushort)2);
                        Member(w,"12345",0.125f);Member(w,"23456",-0.25f);w.Flush();
                        Wait(delegate {
                            var f=input.Read(0);
                            return f.Count==2 && f[0].Id=="12345" && f[0].Samples[0]==0.125f && f[1].Samples[959]==-0.25f;
                        },"local adapter never delivered independent samples");
                        var silent=input.Read(1);
                        Check(silent.Count==2 && !silent[0].Speaking && silent[1].Samples[10]==0,"underrun repeated voice");
                        w.Write(AdapterInput.MetadataMagic);w.Write((ushort)1);
                        Field(w,"12345");Field(w,"RPC Member");Field(w,"");w.Write((byte)1);w.Flush();
                        Wait(delegate {var f=input.Read(0);return f.Count==1 && f[0].Samples==null && f[0].Speaking;},
                            "metadata not delivered separately from PCM");
                        Check(input.Read(1)[0].Speaking,"event state expired between heartbeats");
                        w.Write(AdapterInput.Magic);w.Write((ushort)1);Member(w,"12345",0.25f);w.Flush();
                        Wait(delegate {var f=input.Read(0);return f.Count==1 && f[0].Samples!=null && f[0].Samples[0]==0.25f;},
                            "switch from metadata to PCM failed");
                        Check(!input.Read(0)[0].Speaking,"metadata event survived transition to PCM");
                        w.Write(AdapterInput.Magic);w.Write((ushort)2);
                        Member(w,"12345",0);Member(w,"12345",0);w.Flush();
                        Wait(()=>input.Read(0).Count==0,"invalid IDs kept state");
                    }
                }
                using(var pipe=new NamedPipeClientStream(".",name,PipeDirection.Out))
                {
                    pipe.Connect(5000);
                    var w=new BinaryWriter(pipe);
                    w.Write(AdapterInput.Magic);w.Write((ushort)1);Member(w,"12345",0.5f);w.Flush();
                    Wait(delegate {var f=input.Read(0);return f.Count==1 && f[0].Samples[0]==0.5f;},
                        "adapter reconnection failed");
                    Wait(()=>input.Read(0).Count==0,"stalled adapter did not clear roster");
                }
            }
            finally {input.Dispose();}
            Console.WriteLine("Adapter PASS: two ID-routed buses, underrun, corrupt packet, reconnect, stall");
        }
        sealed class EmptyInput : IVoiceInput {
            public string Status {get{return "通話待ち";}}
            public System.Collections.Generic.IList<PcmFrame> Read(long tick){return new PcmFrame[0];}
            public void Dispose(){}
        }
        static void TestIntegration(string dir)
        {
            const string waiting="通話待ち / 復元待ち 1 人。相手と同じ通話に参加すると復元します。";
            Check(DockWindow.MixerStatus(waiting)=="通話待ち","routine restoration leaked into mixer");
            Check(DockWindow.MixerStatus("通話待ち / 元の設定 2 人分は次回の接続時に復元します。 / 元のDiscord設定の復元待ちです。")=="通話待ち","other restoration notices");
            const string error="復元記録を書き込めません。Discordへの設定変更を停止しました。";
            Check(DockWindow.MixerStatus(waiting+" / "+error+" 退出者の設定は再参加時に復元します。 / OBS の接続キーを再作成しました。")
                =="通話待ち / "+error+" / OBS の接続キーを再作成しました。","preserve actionable warnings");
            using(var studio=new Studio(dir,false, demo=>demo?(IVoiceInput)new DemoInput():new EmptyInput()))
            {
                using(var client=new WebClient())
                    Check(client.DownloadString(studio.ObsUrl+"/overlay").Length>25,"overlay missing");
                Check(studio.Snapshot().Length==0,"unexpected live roster");
                studio.SetDemo(true);
                Wait(()=>studio.Snapshot().Length==3,"demo did not connect");
                var selected=studio.Snapshot()[1];
                studio.SetSettings(selected.Id,new ChannelSettings {ManualDb=-12,Mute=true});
                Wait(()=>studio.Snapshot()[1].DiscordMuted && studio.Snapshot()[1].Settings.Mute,"muted output still active");
                studio.SetDemo(false);
                Wait(()=>studio.Snapshot().Length==0,"stale participants after switching");
                studio.SetDemo(true);
                Wait(()=>studio.Snapshot().Length==3 && studio.Snapshot()[1].Settings.Mute,"rejoin settings not restored");
            }
            using(var next=new Studio(dir,true))
                Wait(()=>next.Snapshot().Length==3 && next.Snapshot()[1].Settings.Mute,"restart lost mute");
            Console.WriteLine("Studio PASS: HTTP, source switching, mute, rejoin, persistence, shutdown and restart");
        }
        // Count-only verification through the product's adapter and Studio. The caller
        // controls the observation period by closing stdin. No IDs or names are logged.
        static void ObserveRoster(string dir,Guid runId)
        {
            string name="VoiceDock-Observe-"+runId.ToString("N");
            using(var studio=new Studio(dir,false, demo=> new AdapterInput(name)))
            {
                Console.WriteLine("READY");
                bool received=false, sawSpeech=false, sawSpeechStop=false;
                int maximum=0;
                var speaking=new System.Collections.Generic.HashSet<string>();
                var ended=System.Threading.Tasks.Task.Factory.StartNew(()=>Console.ReadLine());
                var clock=Stopwatch.StartNew();
                while(!ended.IsCompleted && clock.ElapsedMilliseconds<120000)
                {
                    if(studio.SourceStatus.Contains("参加者・発話状態を受信中"))received=true;
                    var rows=studio.Snapshot();
                    maximum=Math.Max(maximum,rows.Length);
                    var next=new System.Collections.Generic.HashSet<string>();
                    foreach(var row in rows)
                    {
                        if(row.Speaking){sawSpeech=true;next.Add(row.Id);}
                        else if(speaking.Contains(row.Id))sawSpeechStop=true;
                        Check(Double.IsNaN(row.EstimatedDb),"unexpected level in metadata-only mode");
                    }
                    speaking=next;
                    Thread.Sleep(10);
                }
                Console.WriteLine("STUDIO "+(received?"metadata":"no-input")+" membersMax="+maximum+
                    " speaking="+sawSpeech+" speakingStop="+sawSpeechStop);
                if (!received) Console.Error.WriteLine("Observation elapsedMs="+clock.ElapsedMilliseconds+" "+studio.SourceStatus);
                Check(received,"no metadata frame reached Studio");
            }
        }
        [STAThread]
        static int Main(string[] args)
        {
            if(Array.IndexOf(args,"--ui-en")>=0){Localize.English=true;args[Array.IndexOf(args,"--ui-en")]=args.Length==2?"--ui-capture":"--ui";}
            string dir=Path.Combine(Path.GetTempPath(),"voicedock-test-"+Guid.NewGuid().ToString("N"));
            try {
                if(args.Length==1 && args[0]=="--rpc-live")LiveRpcTests.Live(false);
                else if(args.Length==2 && args[0]=="--ui-capture")DesignSmoke.Run(dir,Path.GetFullPath(args[1]));
                else if(args.Length==1 && args[0]=="--ui")DesignSmoke.Run(dir,null);
                else if(args.Length==1 && (args[0]=="--portable-idle" || args[0]=="--portable-fixture")) PortableMetadataStatus.Check(args[0]=="--portable-idle");
                else if(args.Length==2 && args[0]=="--observe") ObserveRoster(dir,Guid.ParseExact(args[1],"N"));
                else if(args.Length==2 && args[0]=="--obs-mic-fixture") MicFixture(Int32.Parse(args[1]));
                else {TestMicLevel();TestSettings(dir);TestPipe();TestIntegration(dir);
                    LiveRpcTests.Run(); if(LiveLevelOwnershipTests.Main()!=0)throw new Exception("live control tests failed"); LiveProductTests.Run(dir);}
                return 0;
            }
            catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
            finally {if(Directory.Exists(dir))Directory.Delete(dir,true);}
        }
    }
}
