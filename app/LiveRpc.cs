using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading;

namespace VoiceDock
{
    internal sealed class LiveRpcMember
    {
        public string Id, Name, Avatar;
        public bool Speaking, Mute, SettingsKnown;
        public int Volume=-1;
        internal bool Streaming;
        internal long SettingsVersion;
        internal LiveRpcMember Copy() { return (LiveRpcMember)MemberwiseClone(); }
        // Discord reports fractional percentages even for slider positions that
        // look integral. Use the same whole-percent scale for display, control,
        // and comparing readbacks. Validate the original value before rounding.
        internal static bool TryVolume(object entry,out int volume)
        {
            volume=-1;
            var raw=RpcJson.Get(entry,"volume");
            if(!(raw is int || raw is long || raw is decimal || raw is double)) return false;
            double value=Convert.ToDouble(raw,CultureInfo.InvariantCulture);
            if(!(value>=0 && value<=200)) return false;
            volume=(int)Math.Round(value,MidpointRounding.AwayFromZero);
            return true;
        }
        internal static LiveRpcMember From(object entry)
        {
            var user=RpcJson.Get(entry,"user");
            string id=RpcJson.Str(user,"id");
            if (!RpcJson.Id(id)) return null;
            string name=RpcJson.Str(entry,"nick");
            if (String.IsNullOrEmpty(name)) name=RpcJson.Str(user,"global_name");
            if (String.IsNullOrEmpty(name)) name=RpcJson.Str(user,"username");
            if (String.IsNullOrEmpty(name)) name=id;
            string hash=RpcJson.Str(user,"avatar");
            int discriminator;
            int.TryParse(RpcJson.Str(user,"discriminator"),out discriminator);
            ulong index=discriminator>0?(ulong)(discriminator%5):(UInt64.Parse(id,CultureInfo.InvariantCulture)>>22)%6;
            string avatar=hash!=null && Regex.IsMatch(hash,@"\A(?:a_)?[0-9a-fA-F]{32}\z")?
                "https://cdn.discordapp.com/avatars/"+id+"/"+hash+".png?size=64":
                "https://cdn.discordapp.com/embed/avatars/"+index+".png";
            // Nested voice_state.mute is the server voice flag. Only the outer mute
            // represents this listener's per-user preference.
            int volume;
            object mute=RpcJson.Get(entry,"mute");
            bool known=TryVolume(entry,out volume) && mute is bool;
            return new LiveRpcMember {Id=id,Name=name,Avatar=avatar,Volume=known?volume:-1,
                Mute=mute is bool && (bool)mute,SettingsKnown=known,Streaming=RpcJson.IsTrue(RpcJson.Get(entry,"voice_state"),"self_stream") ||
                    RpcJson.IsTrue(entry,"self_stream") };
        }
    }
    internal sealed class LiveRpcCall
    {
        public string ChannelId="", SelfId="";
        public string AccountId {get {return SelfId;}}
        public LiveRpcMember[] Members=new LiveRpcMember[0];
        public bool Contaminated;
        public LiveRpcMember LocalMember;
        public long Generation, Revision, SpeechChangedMs;
    }

    internal sealed class LiveRpc : IDisposable
    {
        static readonly string[] Events={"VOICE_STATE_CREATE","VOICE_STATE_UPDATE","VOICE_STATE_DELETE","SPEAKING_START","SPEAKING_STOP"};
        readonly object sync=new object(), control=new object();
        readonly AutoResetEvent wake=new AutoResetEvent(false);
        readonly Dictionary<string,LiveRpcMember> members=new Dictionary<string,LiveRpcMember>();
        readonly Func<Action<string,object>,Func<bool>,LiveRpcWire> connect;
        readonly Func<LiveRpcWire,bool,RpcLogin> authenticate;
        readonly Thread worker;
        volatile bool stopping, connected;
        volatile string status="Discord を確認中";
        bool authorize, selfStreaming, ready, syncCall;
        long generation, revision, speechChanged=Now, wireId;
        LiveRpcWire wire;
        LiveRpcMember local;
        string self="", channel="", target;
        List<KeyValuePair<string,object>> buffer;
        public string Status {get {return status;}}
        public bool Connected {get {return connected;}}
        internal static long Now {get {return (long)(Stopwatch.GetTimestamp()*(1000.0/Stopwatch.Frequency));}}
        internal LiveRpc(string folder) : this(LiveRpcWire.Connect,new LiveRpcAuth(folder).Authenticate) {}
        internal LiveRpc(Func<Action<string,object>,Func<bool>,LiveRpcWire> opener,Func<LiveRpcWire,bool,RpcLogin> login)
        {
            connect=opener; authenticate=login;
            worker=new Thread(Run) {IsBackground=true,Name="VoiceDock Discord connection"};
            worker.Start();
        }
        internal void RequestAuthorization()
        {
            lock(sync) { if(stopping) return; authorize=true; wake.Set(); }
        }
        void ClearCall()
        {
            generation++; revision++; speechChanged=Now;
            members.Clear(); local=null; selfStreaming=false; channel=""; ready=false; buffer=null; target=null;
        }
        internal LiveRpcCall Snapshot()
        {
            lock(sync)
            {
                var result=new LiveRpcCall { ChannelId=channel, SelfId=self, Generation=generation, Revision=revision,
                    SpeechChangedMs=speechChanged, LocalMember=local==null?null:local.Copy(), Contaminated=selfStreaming, Members=new LiveRpcMember[members.Count] };
                int i=0;
                foreach(var member in members.Values)
                {
                    result.Members[i++]=member.Copy();
                    if(member.Streaming) result.Contaminated=true;
                }
                return result;
            }
        }

        void Apply(string evt,object data)
        {
            string id=RpcJson.Str(RpcJson.Get(data,"user"),"id") ?? RpcJson.Str(data,"user_id");
            if(!RpcJson.Id(id)) return;
            LiveRpcMember prev;
            if(id==self) prev=local; else members.TryGetValue(id,out prev);
            if(evt=="VOICE_STATE_DELETE")
            {
                if(id==self && local!=null) {local=null; selfStreaming=false;revision++;speechChanged=Now;}
                if(members.Remove(id)) {revision++; speechChanged=Now;}
            }
            else if(evt=="SPEAKING_START" || evt=="SPEAKING_STOP")
            {
                bool speaking=evt=="SPEAKING_START";
                if (prev!=null && prev.Speaking!=speaking) {prev.Speaking=speaking; revision++; if(id!=self) speechChanged=Now;}
            }
            else
            {
                var next=LiveRpcMember.From(data);
                if(next==null) return;
                next.Speaking=prev!=null && prev.Speaking;
                next.SettingsVersion=++revision;
                if(id==self)
                {
                    local=next;
                    if(next.Streaming!=selfStreaming) {selfStreaming=next.Streaming; revision++; speechChanged=Now;}
                    return;
                }
                if(prev==null || next.Streaming!=prev.Streaming) speechChanged=Now;
                members[id]=next;
            }
        }
        void Dispatch(long serial,string evt,object data)
        {
            lock(sync)
            {
                if(stopping || wireId!=serial) return;
                if(evt=="VOICE_CHANNEL_SELECT")
                {
                    ClearCall(); syncCall=true; wake.Set(); return;
                }
                if(Array.IndexOf(Events,evt)<0 || target==null) return;
                var label=RpcJson.Str(data,"channel_id") ?? RpcJson.Str(RpcJson.Get(data,"voice_state"),"channel_id");
                if(label!=null && label!=target) return;
                if(buffer!=null)
                {
                    if(buffer.Count>=4096) throw new InvalidDataException("Discord event backlog");
                    buffer.Add(new KeyValuePair<string,object>(evt,data));
                }
                else if(ready) Apply(evt,data);
            }
        }
        void Synchronize(LiveRpcWire session,List<KeyValuePair<string,string>> subscribed)
        {
            long epoch;
            lock(sync) {syncCall=false; epoch=generation;}
            foreach(var old in subscribed) session.Request("UNSUBSCRIBE",new {channel_id=old.Value},old.Key);
            subscribed.Clear();
            var initial=session.Request("GET_SELECTED_VOICE_CHANNEL",null);
            string id=RpcJson.Str(initial,"id");
            lock(sync)
            {
                if(epoch!=generation || stopping) return;
                if(initial==null) {status="Discord 接続済み • 通話待機中";return;}
                if(!RpcJson.Id(id)) throw new InvalidDataException("Discord 通話の形式が不正です");
                target=id; buffer=new List<KeyValuePair<string,object>>();
            }
            foreach(var evt in Events)
            {
                session.Request("SUBSCRIBE",new {channel_id=id},evt);
                subscribed.Add(new KeyValuePair<string,string>(evt,id));
                lock(sync) if(epoch!=generation || stopping) return;
            }
            var earlierSpeech=new Dictionary<string,KeyValuePair<string,object>>();
            lock(sync)
            {
                if(epoch!=generation) return;
                foreach(var item in buffer)
                {
                    string who=RpcJson.Str(item.Value,"user_id") ?? RpcJson.Str(RpcJson.Get(item.Value,"user"),"id");
                    if(who==null) continue;
                    if(item.Key.StartsWith("SPEAKING_",StringComparison.Ordinal)) earlierSpeech[who]=item;
                    else if(item.Key=="VOICE_STATE_DELETE") earlierSpeech.Remove(who);
                }
                buffer.Clear();
            }
            var current=session.Request("GET_SELECTED_VOICE_CHANNEL",null);
            lock(sync)
            {
                if(epoch!=generation || stopping) return;
                if(RpcJson.Str(current,"id")!=id) {ClearCall(); syncCall=true; wake.Set(); return;}
                var rows=RpcJson.Get(current,"voice_states") as IList;
                if(rows==null) throw new InvalidDataException("Discord の通話名簿を取得できません");
                foreach(var row in rows) Apply("VOICE_STATE_CREATE",row);
                foreach(var item in earlierSpeech.Values) Apply(item.Key,item.Value);
                foreach(var item in buffer) Apply(item.Key,item.Value);
                buffer=null; channel=id; ready=true; revision++; speechChanged=Now;
                status="Discord 接続済み • 通話中";
            }
        }

        void PollSettings(LiveRpcWire session)
        {
            long epoch;string room;
            var versions=new Dictionary<string,long>();
            lock(sync)
            {
                if(!ready || stopping) return;
                epoch=generation; room=channel;
                foreach(var pair in members) versions.Add(pair.Key,pair.Value.SettingsVersion);
            }
            // A local slider change is not guaranteed to generate a dispatch. A newer
            // dispatch or verified control write always wins over this polling read.
            var snapshot=session.Request("GET_SELECTED_VOICE_CHANNEL",null);
            lock(sync)
            {
                if(stopping || epoch!=generation || !ready) return;
                if(RpcJson.Str(snapshot,"id")!=room) {ClearCall();syncCall=true;wake.Set();return;}
                var rows=RpcJson.Get(snapshot,"voice_states") as IList;
                if(rows==null) return;
                foreach(var row in rows)
                {
                    string id=RpcJson.Str(RpcJson.Get(row,"user"),"id");
                    LiveRpcMember member; long version; int volume;
                    object mute=RpcJson.Get(row,"mute");
                    if(id==null || !members.TryGetValue(id,out member) || !versions.TryGetValue(id,out version) ||
                        version!=member.SettingsVersion) continue;
                    bool known=LiveRpcMember.TryVolume(row,out volume) && mute is bool;
                    if(known!=member.SettingsKnown || (known && volume!=member.Volume) || (mute is bool && (bool)mute!=member.Mute))
                    {
                        member.SettingsKnown=known;member.Volume=known?volume:-1;member.Mute=mute is bool && (bool)mute;
                        member.SettingsVersion=++revision;
                    }
                }
            }
        }
        void Run()
        {
            while(!stopping)
            {
                bool needsClick=false;
                long serial;
                lock(sync) {serial=++wireId;}
                LiveRpcWire session=null;
                try
                {
                    session=connect(delegate(string evt,object data){Dispatch(serial,evt,data);},delegate{return stopping;});
                    bool interactive;
                    lock(sync)
                    {
                        if(stopping) break;
                        wire=session;
                    }
                    session.Handshake(LiveRpcAuth.ClientId);
                    lock(sync) { interactive=authorize; authorize=false; }
                    if(interactive) status="Discord で VoiceDock を認証してください";
                    var login=authenticate(session,interactive);
                    session.Request("SUBSCRIBE",null,"VOICE_CHANNEL_SELECT");
                    lock(sync) {self=login.SelfId; connected=true; syncCall=true;}
                    var subscribed=new List<KeyValuePair<string,string>>();
                    long nextRead=Now+4000;
                    while(!stopping && !session.Closed)
                    {
                        bool resync,reauthorize;
                        lock(sync) {resync=syncCall; reauthorize=authorize;}
                        if(reauthorize) break;
                        if(resync) {Synchronize(session,subscribed);continue;}
                        if(login.Expires<=DateTime.UtcNow.AddMinutes(1))
                        {
                            // AUTHORIZE belongs to a fresh, unauthenticated pipe. Rebind on the
                            // next iteration so expiry and a Discord restart share the recovery path.
                            status="Discord の認証を更新中"; break;
                        }
                        if(Now>=nextRead) {PollSettings(session);nextRead=Now+4000;}
                        wake.WaitOne(175);
                    }
                    if(!stopping) status="Discord に再接続しています";
                }
                catch(RpcLoginRequired ex) {status=ex.Message; needsClick=true;}
                catch(DiscordCommandError ex)
                {
                    needsClick=ex.Message.StartsWith("AUTHORIZE",StringComparison.Ordinal);
                    status=needsClick?"Discord の認証が拒否されました ("+ex.Code+")。「Discord と連携」で再試行できます":ex.Message;
                }
                catch(InvalidDataException) {status="Discord の応答形式を確認できません";}
                catch(IOException ex) {status="Discord 接続待機中 • "+ex.Message;}
                catch(TimeoutException) {status="Discord が応答しません。再接続しています";}
                catch(Exception ex) {status="Discord 接続エラー ("+ex.GetType().Name+")";}
                finally
                {
                    lock(sync) {wireId++; wire=null; connected=false; self=""; ClearCall();}
                    if(session!=null) session.Dispose();
                }
                while(needsClick && !stopping)
                {
                    lock(sync) if(authorize) break;
                    wake.WaitOne(500);
                }
                if(!stopping && !needsClick) wake.WaitOne(1800);
            }
        }

        bool Capture(string room,string id,long? expectedGeneration,out LiveRpcWire session,out long epoch)
        {
            lock(sync)
            {
                session=wire; epoch=generation;
                return (!expectedGeneration.HasValue || expectedGeneration==epoch) && !stopping && connected && ready && channel==room && id!=self && members.ContainsKey(id) &&
                    session!=null && !session.Closed;
            }
        }
        bool Same(LiveRpcWire session,long epoch,string room,string id)
        {
            lock(sync) return !stopping && connected && ready && session==wire && !session.Closed && generation==epoch &&
                channel==room && members.ContainsKey(id);
        }
        bool ReadCurrent(LiveRpcWire session,long epoch,string room,string id,out int volume,out bool mute)
        {
            volume=-1;mute=false;
            var state=session.Request("GET_SELECTED_VOICE_CHANNEL",null);
            if(RpcJson.Str(state,"id")!=room || !Same(session,epoch,room,id)) return false;
            var rows=RpcJson.Get(state,"voice_states") as IList;
            if(rows==null) return false;
            foreach(var row in rows)
            {
                if(RpcJson.Str(RpcJson.Get(row,"user"),"id")!=id) continue;
                var parsed=LiveRpcMember.From(row);
                if(parsed==null || !parsed.SettingsKnown) return false;
                volume=parsed.Volume; mute=parsed.Mute;
                return true;
            }
            return false;
        }
        internal bool TryReadSettings(string room,string id,out int volume,out bool mute,long? expectedGeneration=null)
        {
            volume=-1; mute=false;
            lock(control)
            {
                LiveRpcWire session; long epoch;
                if(!Capture(room,id,expectedGeneration,out session,out epoch)) return false;
                try {return ReadCurrent(session,epoch,room,id,out volume,out mute);}
                catch(Exception) {return false;}
            }
        }
        internal bool TrySetSettings(string room,string id,int? volume,bool? mute,out int verifiedVolume,out bool verifiedMute)
        {
            return TrySetSettings(room,id,volume,mute,null,null,out verifiedVolume,out verifiedMute);
        }
        internal bool TrySetSettings(string room,string id,int? volume,bool? mute,int? expectedVolume,bool? expectedMute,
            out int verifiedVolume,out bool verifiedMute,long? expectedGeneration=null)
        {
            verifiedVolume=-1; verifiedMute=false;
            if(!mute.HasValue && !volume.HasValue || volume<0 || volume>200) return false;
            lock(control)
            {
                LiveRpcWire session; long epoch;
                if(!Capture(room,id,expectedGeneration,out session,out epoch)) return false;
                try
                {
                    if(!ReadCurrent(session,epoch,room,id,out verifiedVolume,out verifiedMute)) return false;
                    if(expectedVolume.HasValue && expectedVolume!=verifiedVolume || expectedMute.HasValue && expectedMute!=verifiedMute)
                        return false;
                    var args=new Dictionary<string,object>{{"user_id",id}};
                    if(volume.HasValue && volume!=verifiedVolume) args.Add("volume",volume.Value);
                    if(mute.HasValue && mute!=verifiedMute) args.Add("mute",mute.Value);
                    if(args.Count==1) return true;
                    if(!Same(session,epoch,room,id)) return false;
                    session.Request("SET_USER_VOICE_SETTINGS",args);
                    bool valid=ReadCurrent(session,epoch,room,id,out verifiedVolume,out verifiedMute);
                    if(!valid) return false;
                    // Discord may not echo a local write as a voice-state update.
                    lock(sync)
                    {
                        if(!Same(session,epoch,room,id)) return false;
                        var member=members[id];
                        member.Volume=verifiedVolume; member.Mute=verifiedMute; member.SettingsKnown=true; member.SettingsVersion=++revision;
                    }
                    return (!volume.HasValue || volume==verifiedVolume) && (!mute.HasValue || mute==verifiedMute);
                }
                catch(Exception) {return false;}
            }
        }
        public void Dispose()
        {
            LiveRpcWire current;
            lock(sync) {if(stopping)return; stopping=true; current=wire; wake.Set();}
            if(current!=null) current.Dispose();
            if(worker.Join(14000)) wake.Dispose();
        }
    }
}
