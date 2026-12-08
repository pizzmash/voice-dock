using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;

namespace VoiceDock
{
    internal interface ILiveCall : IDisposable
    {
        LiveRpcCall Snapshot();
        string Status { get; }
        void Authorize();
        ILiveVoiceVolume Settings(string channelId,long generation);
    }

    internal sealed class DesktopCall : ILiveCall
    {
        readonly LiveRpc rpc;
        public DesktopCall(string folder) { rpc=new LiveRpc(folder); }
        public LiveRpcCall Snapshot() { return rpc.Snapshot(); }
        public string Status { get { return rpc.Status; } }
        public void Authorize() { rpc.RequestAuthorization(); }
        public ILiveVoiceVolume Settings(string channelId,long generation) { return new LiveVolumePort(rpc,channelId,generation); }
        public void Dispose() { rpc.Dispose(); }
    }

    // OBS rendering never waits for a Discord settings request or a journal write.
    internal sealed class LiveSession : IDisposable
    {
        sealed class Block { public float[] Samples; public long Time; }
        sealed class MemberState
        {
            public ChannelSettings Config;
            public bool Recovered;
            public long RetryAt;
            public int SeenVolume=-1;
            public bool SeenMute, Dirty;
        }
        sealed class Edit { public string Id; public bool Volume,Mute; public long Generation; }
        readonly string folder;
        readonly Func<string,ChannelSettings> config;
        readonly ILiveCall rpc;
        readonly Func<Action<float[],long>,IMixCapture> captureFactory;
        readonly ManualResetEvent stop=new ManualResetEvent(false);
        readonly Thread worker;
        readonly object audioLock=new object(), editLock=new object();
        readonly Queue<Block> analysis=new Queue<Block>();
        readonly Queue<Edit> edits=new Queue<Edit>();
        readonly LiveLevelEngine level=new LiveLevelEngine();
        readonly Dictionary<string,MemberState> members=new Dictionary<string,MemberState>();
        volatile ChannelView[] views=new ChannelView[0];
        volatile string captureStatus="通話待ち", notice="";
        volatile bool disposed;
        public volatile bool Pause;
        IMixCapture capture;
        LiveOwnership ownership;
        ILiveVoiceVolume port;
        string account,channel,idleAccount;
        long generation=-1, since, audioEpoch;
        bool accepting;
        public string Status { get { return rpc.Status+" / "+captureStatus+(notice.Length>0?" / "+notice:""); } }
        internal static long Now() { return (long)(Stopwatch.GetTimestamp()*(1000.0/Stopwatch.Frequency)); }

        public LiveSession(string folder,Func<string,ChannelSettings> config) : this(folder,config,
            new DesktopCall(folder), callback=>new LiveCapture(callback)) {}
        internal LiveSession(string folder,Func<string,ChannelSettings> config,ILiveCall rpc,
            Func<Action<float[],long>,IMixCapture> captureFactory)
        {
            this.folder=folder;this.config=config;this.rpc=rpc;this.captureFactory=captureFactory;
            worker=new Thread(Run){IsBackground=true,Name="VoiceDock live call"};worker.Start();
        }
        public void Authorize() { if(!disposed)rpc.Authorize(); }
        public void Edited(string id,ChannelSettings before,ChannelSettings after)
        {
            EnqueueEdit(id,before.Auto!=after.Auto || before.ManualDb!=after.ManualDb ||
                before.ManualVolume!=after.ManualVolume || before.TargetDb!=after.TargetDb,
                before.LiveMute!=after.LiveMute || before.Mute!=after.Mute);
        }
        public void Resume(string id) { EnqueueEdit(id,true,true); }
        void EnqueueEdit(string id,bool volume,bool mute)
        {
            if(disposed || (!volume && !mute))return;
            var current=rpc.Snapshot(); if(current==null)return;
            lock(editLock)edits.Enqueue(new Edit{Id=id,Volume=volume,Mute=mute,Generation=current.Generation});
        }
        void OnBlock(long epoch,float[] data,long ms)
        {
            if(data==null || data.Length!=960)return;
            lock(audioLock)
            {
                if(!accepting || epoch!=audioEpoch || ms<since || disposed)return;
                var b=new Block{Time=ms,Samples=data};
                while(analysis.Count>=8)analysis.Dequeue();
                analysis.Enqueue(b);
            }
        }
        static bool Active(LiveRpcCall call)
        { return call!=null && !String.IsNullOrEmpty(call.SelfId) && !String.IsNullOrEmpty(call.ChannelId); }
        public ChannelView[] Roster()
        {
            var call=rpc.Snapshot();
            lock(audioLock) {
                if(!accepting || !Active(call) || call.Generation!=audioEpoch) {
                    return new ChannelView[0];
                }
                var measured=views.ToDictionary(v=>v.Id);
                var roster=Array.ConvertAll(call.Members??new LiveRpcMember[0], p=>{
                    ChannelView v;
                    if(measured.TryGetValue(p.Id,out v))v=v.Copy();
                    else v=new ChannelView{Id=p.Id,Measurement="測定待ち"};
                    v.Name=p.Name;v.Avatar=p.Avatar;v.Speaking=p.Speaking;v.Settings=config(p.Id);
                    v.AppliedVolume=p.SettingsKnown?p.Volume:-1;v.DiscordMuted=p.Mute;return v;
                });
                if(call.LocalMember!=null){
                    var self=call.LocalMember;Array.Resize(ref roster,roster.Length+1);
                    roster[roster.Length-1]=new ChannelView{Local=true,Id=self.Id,Name=self.Name,Avatar=self.Avatar,
                        Speaking=self.Speaking,Settings=config(self.Id),Measurement="自分のマイク ・ 表示のみ"};
                }
                return roster;
            }
        }
        void Leave()
        {
            lock(audioLock){accepting=false;analysis.Clear();views=new ChannelView[0];}
            if(capture!=null){capture.Dispose();capture=null;}
            captureStatus="通話待ち";
            if(ownership!=null){
                int pending=ownership.PendingIds.Length;
                notice=pending>0?"元の設定 "+pending+" 人分は次回の接続時に復元します。":"";
                ownership.Dispose();ownership=null;
            }
            generation=-1;account=channel=null;port=null;members.Clear();level.Reset();
        }
        void Enter(LiveRpcCall call)
        {
            Leave();
            idleAccount=null;generation=call.Generation;channel=call.ChannelId;account=call.SelfId;
            ownership=new LiveOwnership(folder,account);
            port=rpc.Settings(channel,generation);
            long epoch=generation;
            lock(audioLock){since=Now();audioEpoch=epoch;accepting=true;}
            capture=captureFactory((samples,time)=>OnBlock(epoch,samples,time));capture.Start();
        }
        static bool? MuteFor(ChannelSettings c) { return c.LiveMute ?? (c.Mute ? (bool?)true : null); }
        void HandleEdits()
        {
            lock(editLock)while(edits.Count>0) {
                var e=edits.Dequeue();MemberState m;
                if(e.Generation!=generation || !members.TryGetValue(e.Id,out m))continue;
                ownership.ReleaseExternal(e.Id,e.Volume,e.Mute);
                if(e.Volume)level.ResetUser(e.Id);
                m.RetryAt=0;m.SeenVolume=-1;m.Dirty=true;
            }
        }
        void SyncMember(LiveRpcMember member,MemberState m,long now)
        {
            if(!member.SettingsKnown || now<m.RetryAt)return;
            string id=member.Id;
            if(!m.Recovered) {
                if(!ownership.Restore(id,port)){m.RetryAt=now+4000;return;}
                m.Recovered=true;
                // Recovery can have changed the remote value. Wait for its confirmed snapshot.
                m.RetryAt=now+120;return;
            }
            if(!ownership.Observe(id,new LiveVoiceValue(member.Volume,member.Mute),port)){m.RetryAt=now+3000;return;}
            if(m.SeenVolume>=0){
                bool ev=member.Volume!=m.SeenVolume && !ownership.Owns(id,true,false);
                bool em=member.Mute!=m.SeenMute && !ownership.Owns(id,false,true);
                if(ev || em){
                    LiveVoiceValue actual;
                    if(!port.Read(id,out actual)){m.RetryAt=now+2500;return;}
                    if(actual.Volume!=member.Volume || actual.Mute!=member.Mute)return;
                    ownership.MarkExternal(id,ev,em);
                }
            }
            m.SeenVolume=member.Volume;m.SeenMute=member.Mute;
            var cfg=config(id);
            if(Object.ReferenceEquals(cfg,m.Config) && !m.Dirty)return;
            bool restoreVolume=!cfg.Auto && (cfg.ManualVolume<0 || (m.Config!=null && m.Config.Auto));
            bool? mute=MuteFor(cfg);
            bool willRestore=ownership.Owns(id,restoreVolume,!mute.HasValue);
            if(!ownership.Restore(id,port,restoreVolume,!mute.HasValue)){m.RetryAt=now+4000;return;}
            int? manual=!cfg.Auto && cfg.ManualVolume>=0 && !ownership.IsExternal(id,true,false)?(int?)cfg.ManualVolume:null;
            if(ownership.IsExternal(id,false,true))mute=null;
            if((manual.HasValue || mute.HasValue) && !ownership.Apply(id,manual,mute,port)){m.RetryAt=now+4000;return;}
            if(willRestore || (manual.HasValue && manual!=member.Volume) || (mute.HasValue && mute!=member.Mute)){
                LiveVoiceValue actual;
                if(port.Read(id,out actual)){m.SeenVolume=actual.Volume;m.SeenMute=actual.Mute;}
                else m.SeenVolume=-1;
            }
            level.ResetUser(id);m.Config=cfg;m.Dirty=false;
        }
        void Tick(LiveRpcCall call)
        {
            var list=call.Members ?? new LiveRpcMember[0];
            var ids=new HashSet<string>(list.Select(m=>m.Id));
            foreach(string id in members.Keys.Where(k=>!ids.Contains(k)).ToArray()){
                members.Remove(id);level.ResetUser(id);
            }
            foreach(var person in list) if(!members.ContainsKey(person.Id))members.Add(person.Id,new MemberState());
            HandleEdits();
            long now=Now();
            foreach(var person in list) {
                if(stop.WaitOne(0))return;
                SyncMember(person,members[person.Id],now);
            }
            var fresh=rpc.Snapshot();
            if(!Active(fresh) || fresh.Generation!=generation || fresh.Revision!=call.Revision)return;
            var byId=list.ToDictionary(m=>m.Id);
            level.SetSpeakers(call.SpeechChangedMs,list.Where(m=>m.Speaking).Select(m=>m.Id),call.Contaminated || Pause);
            Block[] blocks;
            lock(audioLock){blocks=analysis.ToArray();analysis.Clear();}
            foreach(var b in blocks){
                if(now-b.Time>220)continue;
                var d=level.Measure(b.Time,b.Samples,config,id=>{
                    var m=byId[id];return m.Mute ? 0 : m.SettingsKnown ? m.Volume : -1;
                });
                if(d!=null && members[d.Id].Recovered && members[d.Id].RetryAt<=now && !ownership.IsExternal(d.Id,true,false)){
                    var latest=rpc.Snapshot();
                    if(!Active(latest) || latest.Generation!=generation || latest.SpeechChangedMs!=call.SpeechChangedMs ||
                        latest.Contaminated || Pause || !config(d.Id).Auto)break;
                    ownership.Apply(d.Id,d.Volume,null,port);
                    break;
                }
            }
            captureStatus=capture.Status;
            notice=ownership.Notice;
            if(ownership.PendingIds.Any(id=>!ids.Contains(id)))notice+=" 退出者の設定は再参加時に復元します。";
            var updated=new List<ChannelView>(list.Length);
            foreach(var p in list){
                var v=level.View(p.Id);string status=Pause?"測定を一時停止":!capture.Connected?"音声入力待ち":v.Status;
                if(ownership.IsExternal(p.Id,true,false))status="Discord側の音量変更を保持";
                else if(ownership.IsExternal(p.Id,false,true))status+=" / Discord側のミュートを保持";
                string time=v.LastMeasuredMs<0?null:DateTime.Now.AddMilliseconds(-Math.Max(0,Now()-v.LastMeasuredMs)).ToString("HH:mm:ss");
                updated.Add(new ChannelView{Id=p.Id,Name=p.Name,Avatar=p.Avatar,Speaking=p.Speaking,
                    Settings=config(p.Id),AppliedVolume=p.SettingsKnown?p.Volume:-1,DiscordMuted=p.Mute,
                    EstimatedDb=v.EstimateDb,LastMeasurement=time,Measurement=status,Confidence=v.Confidence,CorrectionPoints=v.CorrectionPoints});
            }
            views=updated.ToArray();
        }
        void Run()
        {
            try {
                while(!stop.WaitOne(0)){
                    try {
                        var c=rpc.Snapshot();
                        if(Active(c)){
                            if(c.Generation!=generation || channel!=c.ChannelId || account!=c.SelfId)Enter(c);
                            Tick(c);
                        }else {
                            if(generation!=-1)Leave();
                            string signedIn=c==null?null:c.SelfId;
                            if(!String.IsNullOrEmpty(signedIn) && signedIn!=idleAccount){
                                idleAccount=signedIn;
                                using(var journal=new LiveOwnership(folder,signedIn)){
                                    int pending=journal.PendingIds.Length;
                                    notice=pending==0?journal.Notice:"復元待ち "+pending+" 人。相手と同じ通話に参加すると復元します。";
                                }
                            }
                        }
                    }catch(Exception ex){Leave();notice="通話連携を再試行します ("+ex.GetType().Name+")";if(stop.WaitOne(1000))break;}
                    stop.WaitOne(20);
                }
            } finally {
                try {
                    var c=rpc.Snapshot();
                    if(Active(c) && c.Generation==generation && ownership!=null)
                        ownership.Recover((c.Members??new LiveRpcMember[0]).Select(m=>m.Id),port);
                } finally { Leave(); }
            }
        }
        public void Dispose()
        {
            disposed=true;stop.Set();worker.Join();rpc.Dispose();stop.Dispose();
        }
    }
}
