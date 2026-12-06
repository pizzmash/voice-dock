using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.WebSockets;
using System.Threading;

namespace VoiceDock
{
    internal static class LiveProductTests
    {
        sealed class Call : ILiveCall, ILiveVoiceVolume
        {
            public readonly object Gate=new object();
            string channel="";
            long epoch,change,rev;
            public int Volume=92,Writes;
            public bool Mute,OtherSpeaking;
            public string Status {get{return "fixture";}}
            public void Select(string id){lock(Gate){channel=id;epoch++;rev++;change=LiveSession.Now();}}
            public void Overlap(){lock(Gate){OtherSpeaking=true;rev++;change=LiveSession.Now();}}
            public void External(int v){lock(Gate){Volume=v;rev++;}}
            public LiveRpcCall Snapshot(){lock(Gate){
                var a=new LiveRpcMember{Id="301",Name="A",Volume=Volume,Mute=Mute,Speaking=true,SettingsKnown=true};
                var b=new LiveRpcMember{Id="302",Name="B",Volume=100,Speaking=OtherSpeaking,SettingsKnown=true};
                return new LiveRpcCall{ChannelId=channel,SelfId="310",Generation=epoch,Revision=rev,
                    SpeechChangedMs=change,LocalMember=channel.Length==0?null:new LiveRpcMember{Id="310",Name="self",Speaking=true},Members=channel.Length==0?new LiveRpcMember[0]:new[]{a,b}};
            }}
            public ILiveVoiceVolume Settings(string id,long generation){return this;}
            public bool Read(string id,out LiveVoiceValue v){lock(Gate){
                v=id=="301"?new LiveVoiceValue(Volume,Mute):new LiveVoiceValue(100,false);return channel.Length!=0;}}
            public bool CompareSet(string id,int? volume,bool? mute,int? expect,bool? expectMute,out LiveVoiceValue v){
                lock(Gate){
                    Read(id,out v);
                    if(id!="301" || channel.Length==0 || (expect.HasValue && expect!=Volume) || (expectMute.HasValue && expectMute!=Mute))return false;
                    Volume=volume??Volume;Mute=mute??Mute;rev++;Writes++;
                    v=new LiveVoiceValue(Volume,Mute);return true;
                }
            }
            public void Authorize(){} public void Dispose(){}
        }
        sealed class Sound : IMixCapture
        {
            readonly Action<float[],long> emit;
            readonly ManualResetEvent quit=new ManualResetEvent(false);
            Thread thread;
            public string Status{get{return "合成ミックス";}} public bool Connected{get{return thread!=null;}}
            public Sound(Action<float[],long> callback){emit=callback;}
            public void Start(){thread=new Thread(delegate(){
                long next=LiveSession.Now();int tick=0;
                while(!quit.WaitOne(0)){
                    long now=LiveSession.Now();
                    if(now<next){quit.WaitOne((int)(next-now));continue;}
                    double level=.026*(1+.22*Math.Sin(tick++*.35));
                    float[] data=new float[960];
                    for(int i=0;i<data.Length;i++)data[i]=(float)(level*Math.Sin(2*Math.PI*i*200/48000));
                    emit(data,now); next=Math.Max(now-10,next)+20;
                }
            });thread.IsBackground=true;thread.Start();}
            public void Dispose(){quit.Set();if(thread!=null)thread.Join();quit.Dispose();}
        }
        static void Until(Func<bool> f,string message,int timeout=5000)
        {var c=Stopwatch.StartNew();while(!f()){if(c.ElapsedMilliseconds>timeout)throw new Exception(message);Thread.Sleep(20);}}
        static void CheckOverlay(Studio studio)
        {
            using(var ws=new ClientWebSocket())using(var limit=new CancellationTokenSource(5000)){
                ws.Options.SetRequestHeader("Origin",new Uri(studio.ObsUrl).GetLeftPart(UriPartial.Authority));
                ws.ConnectAsync(new Uri(studio.ObsUrl.Replace("http:","ws:")+"/ws/overlay"),limit.Token).GetAwaiter().GetResult();
                foreach(var style in new[]{"layout=column&size=64","layout=row&size=88"}){
                    studio.OverlayOptions(style);
                    for(;;){var message=new byte[4096];var r=ws.ReceiveAsync(new ArraySegment<byte>(message),limit.Token).GetAwaiter().GetResult();
                        string text=System.Text.Encoding.UTF8.GetString(message,0,r.Count);
                        if(text.StartsWith(style+"\n") && text.Contains("\"self\"") && text.Contains("\"301\""))break;
                    }
                }
            }
        }
        public static void Run(string folder)
        {
            string dir=Path.Combine(folder,"live-product");
            var call=new Call();int starts=0;
            using(var studio=new Studio(dir,false,null,cfg=>new LiveSession(dir,cfg,call,emit=>{
                Interlocked.Increment(ref starts);return new Sound(emit);
            }))){
                if(studio.Snapshot().Length!=0 || starts!=0)throw new Exception("idle leaked audio");
                call.Select("401");
                Until(()=>studio.Snapshot().Length==3 && studio.Snapshot().Any(v=>v.Local),"missing roster/self");
                CheckOverlay(studio);

                Until(()=>call.Snapshot().Members[0].Volume>92,"no closed-loop write",14000);
                call.Overlap();
                Until(()=>studio.Snapshot().All(v=>v.Speaking) && studio.Snapshot()[0].Measurement.Contains("同時"),"overlap missing");
                int held=call.Snapshot().Members[0].Volume;Thread.Sleep(3200);
                if(call.Snapshot().Members[0].Volume!=held)throw new Exception("overlap changed gain");
                studio.SetSettings("301",new ChannelSettings{Auto=false});
                Until(()=>call.Snapshot().Members[0].Volume==92,"disable did not restore");
                studio.SetSettings("301",new ChannelSettings{Auto=false,ManualVolume=72,LiveMute=true});
                Until(()=>{var m=call.Snapshot().Members[0];return m.Volume==72 && m.Mute;},"manual settings missing");
                call.External(91);
                Until(()=>studio.Snapshot()[0].Measurement.Contains("Discord側の音量変更"),"external edit not respected");
                call.Select("");Until(()=>studio.Snapshot().Length==0,"roster retained after disconnect");
                studio.SetSettings("301",new ChannelSettings{Auto=false});
                call.Select("402");
                Until(()=>studio.Snapshot().Length==3 && !call.Snapshot().Members[0].Mute,"deferred mute not restored");
                if(call.Snapshot().Members[0].Volume!=91 || starts<2)throw new Exception("call switch overwrote external setting");
                studio.SetSettings("301",new ChannelSettings{Auto=false,LiveMute=true});
                Until(()=>call.Snapshot().Members[0].Mute,"quit baseline not set");
            }
            if(call.Snapshot().Members[0].Mute)throw new Exception("normal exit did not restore");
            Console.WriteLine("Live product PASS: synthetic call measurement and overlay, solo feedback, overlap hold, manual settings, external edit, reconnect and shutdown restore");
        }
    }
}
