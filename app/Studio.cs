using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Web.Script.Serialization;

namespace VoiceDock
{
    public sealed class Studio : IDisposable
    {
        readonly SettingsFile settings;
        volatile LiveSession live;
        volatile bool pauseLearning;
        public bool PauseLearning {get {return pauseLearning;} set {pauseLearning=value;}}
        public void Authorize() { var session=live; if(session!=null)session.Authorize(); }
        public void ResumeUser(string id) { var session=live; if(session!=null)session.Resume(id); }
        public void OverlayOptions(string query) { obs.OverlayOptions=query; }
        readonly Obs obs;
        ObsMicControl micControl;
        internal ObsMicSettings MicSettings { get { return settings.Data.ObsMic ?? new ObsMicSettings(); } }
        internal double MicLevel { get { return micControl == null ? double.NaN : micControl.LevelDb; } }
        internal string MicStatus { get { return micControl == null ? "オフ" : micControl.Status; } }
        internal void ConfigureMic(ObsMicSettings config)
        {
            if (micControl != null) { micControl.Dispose(); micControl = null; }
            settings.Data.ObsMic = config;
            settings.Save();
            StartMic(config);
        }
        void StartMic(ObsMicSettings config)
        {
            if (config.Enabled && config.Valid())
                micControl = new ObsMicControl(config,
                    () => !demo && !pauseLearning && Array.Exists(views, v => v.Local && v.Speaking),
                    () => defaults.TargetDb);
        }
        readonly ManualResetEvent stopping = new ManualResetEvent(false);
        readonly Thread worker;
        readonly Func<bool, IVoiceInput> makeInput;
        volatile bool demo;
        volatile ChannelView[] views = new ChannelView[0];
        volatile string sourceStatus = "Discord を確認中";
        volatile string fault = "";
        volatile Dictionary<string,ChannelSettings> overrides;
        volatile ChannelSettings defaults;
        readonly string dataFolder;
        readonly Func<Func<string,ChannelSettings>,LiveSession> createLive;
        public Studio(string folder,bool startDemo) : this(folder,startDemo,null) {}
        internal Studio(string folder,bool startDemo,Func<bool,IVoiceInput> factory) : this(folder,startDemo,factory,null) {}
        internal Studio(string folder,bool startDemo,Func<bool,IVoiceInput> factory,Func<Func<string,ChannelSettings>,LiveSession> liveFactory,int overlayPort=8765)
        {
            createLive=liveFactory;
            makeInput=factory; dataFolder=folder;
            settings=new SettingsFile(folder);
            defaults=settings.Data.Defaults.Copy();
            overrides=new Dictionary<string,ChannelSettings>(settings.Data.Users);
            obs=new Obs(overlayPort,folder);
            demo=startDemo;
            worker=new Thread(Run) { IsBackground=true, Name="VoiceDock presence" };
            worker.Start();
            StartMic(MicSettings);
        }
        public string ObsUrl { get { return obs.BaseUrl; } }
        public bool Demo { get { return demo; } }
        public void SetDemo(bool value) { demo=value; }
        public string SourceStatus { get { return sourceStatus + (String.IsNullOrEmpty(obs.Notice) ? "" : " / "+obs.Notice) + (String.IsNullOrEmpty(fault) ? "" : " / "+fault) +
            (String.IsNullOrEmpty(settings.Notice) ? "" : " / "+settings.Notice); } }
        public ChannelSettings Defaults { get { return defaults.Copy(); } }
        public bool SetDefaults(ChannelSettings value)
        {
            var next=value.Normalized();
            settings.Data.Defaults=next;
            settings.Save();
            if(!String.IsNullOrEmpty(settings.Notice)){
                settings.Data.Defaults=defaults;
                return false;
            }
            defaults=next;
            return true;
        }
        public void SetSettings(string id, ChannelSettings value)
        {
            var updated = new Dictionary<string,ChannelSettings>(overrides);
            var old=SettingsFor(id);
            updated[id]=value.Normalized(); overrides=updated; settings.Data.Users=updated; settings.Save();
            var session=live; if(session!=null)session.Edited(id,old,updated[id]);
        }
        ChannelSettings SettingsFor(string id) { ChannelSettings c;
            if(overrides.TryGetValue(id,out c))return c;
            if(demo && id=="demo-2"){c=defaults.Copy();c.Auto=false;c.ManualVolume=60;return c;}
            return defaults; }
        public ChannelView[] Snapshot()
        {
            return Array.ConvertAll(views, v=>v.Copy());
        }
        void Run()
        {
            var clock=Stopwatch.StartNew();
            var serializer=new JavaScriptSerializer();
            IVoiceInput input=null;
            bool activeDemo=false;
            DemoMeasurement simulation=null;
            string peopleJson="[]"; ChannelView[] lastRoster=new ChannelView[0];
            long tick=0, next=0;
            try
            {
                while (!stopping.WaitOne(0))
                {
                    try
                    {
                        bool wantDemo=demo;
                        if ((input==null && live==null) || wantDemo!=activeDemo)
                        {
                            if (input!=null) input.Dispose();
                            input=null;
                            CloseLive();
                            simulation=new DemoMeasurement();tick=0;
                            if(!wantDemo && makeInput==null) live=createLive==null ? new LiveSession(dataFolder,SettingsFor) : createLive(SettingsFor);
                            else { input=makeInput==null ? new DemoInput() : makeInput(wantDemo);
                            }
                            activeDemo=wantDemo;
                        }
                        var session=live;
                        ChannelView[] active;
                        if(session!=null){session.Pause=pauseLearning;active=session.Roster();sourceStatus=session.Status;}
                        else {active=simulation.Read(input.Read(tick++),SettingsFor,pauseLearning);sourceStatus=input.Status;}
                        bool rosterChanged=active.Length!=lastRoster.Length;
                        for(int i=0;!rosterChanged && i<active.Length;i++)
                        {
                            var a=active[i];var b=lastRoster[i];
                            rosterChanged=a.Speaking!=b.Speaking || a.Id!=b.Id || a.Name!=b.Name || a.Avatar!=b.Avatar;
                        }
                        if(rosterChanged)
                            peopleJson=serializer.Serialize(Array.ConvertAll(active,v=>new {id=v.Id,name=v.Name,avatar=v.Avatar,speaking=v.Speaking}));
                        lastRoster=active;views=active;
                        if(rosterChanged)obs.Publish(peopleJson);
                        fault="";
                    }
                    catch (Exception ex)
                    {
                        views=new ChannelView[0]; fault="処理待機中 ("+ex.GetType().Name+")";
                        if (input!=null) {input.Dispose(); input=null;}
                        CloseLive(); lastRoster=new ChannelView[0];
                        obs.Publish("[]");
                        if(stopping.WaitOne(500)) break;
                    }
                    next+=input==null?80:20;
                    long remaining=next-clock.ElapsedMilliseconds;
                    if (remaining>0) stopping.WaitOne((int)remaining);
                    else if (remaining < -20) next=clock.ElapsedMilliseconds;
                }
            }
            finally { if (input!=null) input.Dispose(); CloseLive(); }
        }
        void CloseLive() { var previous=live; live=null; if(previous!=null)previous.Dispose(); }
        public void Dispose()
        {
            if (micControl != null) micControl.Dispose();
            stopping.Set(); worker.Join(); obs.Dispose(); stopping.Dispose();
        }
    }
}
