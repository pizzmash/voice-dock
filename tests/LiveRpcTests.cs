using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Text;
using System.Threading;

namespace VoiceDock
{
    internal static class LiveRpcTests
    {
        const string Room="101", Other="202", Self="17", User="23";
        static void Check(bool ok,string label) { if(!ok) throw new Exception("RPC: "+label); }
        static void Until(Func<bool> condition,string label,int timeout=4500)
        {
            var clock=Stopwatch.StartNew();
            while(!condition()) {if(clock.ElapsedMilliseconds>=timeout) throw new Exception("RPC timeout: "+label);Thread.Sleep(10);}
        }
        internal sealed class Peer : IDisposable
        {
            readonly NamedPipeServerStream server;
            readonly object output=new object();
            internal readonly LiveRpcWire Wire;
            internal volatile string Channel=Room;
            internal volatile int Volume=85, Writes;
            internal volatile bool Mute;
            internal volatile bool BadReadback;
            internal Peer(Action<string,object> dispatch)
            {
                string name="voicedock-test-"+Guid.NewGuid().ToString("N");
                server=new NamedPipeServerStream(name,PipeDirection.InOut,1,PipeTransmissionMode.Byte,PipeOptions.Asynchronous);
                var wait=server.BeginWaitForConnection(null,null);
                var client=new NamedPipeClientStream(".",name,PipeDirection.InOut,PipeOptions.Asynchronous);
                client.Connect(1000); server.EndWaitForConnection(wait);
                Wire=new LiveRpcWire(client,dispatch);
                new Thread(Serve){IsBackground=true}.Start();
            }
            byte[] Read(int n)
            {
                var b=new byte[n];
                for(int offset=0;offset<n;)
                {
                    int read=server.Read(b,offset,n-offset);
                    if(read==0)throw new EndOfStreamException();
                    offset+=read;
                }
                return b;
            }
            void Send(object msg)
            {
                byte[] body=Encoding.UTF8.GetBytes(RpcJson.Serializer().Serialize(msg));
                byte[] header=new byte[8];header[0]=1;
                Buffer.BlockCopy(BitConverter.GetBytes(body.Length),0,header,4,4);
                lock(output)
                {
                    // The receiver must handle fragmented header and body.
                    server.Write(header,0,3);server.Write(header,3,5);
                    int half=body.Length/2;
                    server.Write(body,0,half);server.Write(body,half,body.Length-half);
                }
            }
            internal void Event(string evt,object data) { Send(new {cmd="DISPATCH",evt=evt,data=data}); }
            internal object Row(string id,bool sharing)
            {
                return new {user=new {id=id,username=id},nick="fixture",
                    voice_state=new {mute=true,self_stream=sharing},volume=Volume+0.25375366210938,mute=Mute};
            }
            void Serve()
            {
                try
                {
                    while(true)
                    {
                        byte[] header=Read(8);
                        int op=BitConverter.ToInt32(header,0),n=BitConverter.ToInt32(header,4);
                        var frame=RpcJson.Serializer().DeserializeObject(Encoding.UTF8.GetString(Read(n)));
                        if(op==0){Event("READY",new {v=1});continue;}
                        string cmd=RpcJson.Str(frame,"cmd");
                        var args=RpcJson.Get(frame,"args");object data=null;
                        if(cmd=="GET_SELECTED_VOICE_CHANNEL" && Channel!=null)
                            data=new {id=Channel,voice_states=new object[]{Row(Self,false),Row(User,false)}};
                        else if(cmd=="SET_USER_VOICE_SETTINGS")
                        {
                            Writes++;
                            if(!BadReadback)
                            {
                                int value;
                                if(RpcJson.Integer(args,"volume",out value)) Volume=value;
                                if(RpcJson.Get(args,"mute") is bool) Mute=(bool)RpcJson.Get(args,"mute");
                            }
                            data=new {user_id=User, volume=Volume, mute=Mute};
                        }
                        Send(new {cmd=cmd,nonce=RpcJson.Str(frame,"nonce"),data=data,evt=RpcJson.Str(frame,"evt")});
                    }
                }
                catch(IOException) {} catch(ObjectDisposedException) {}
            }
            public void Dispose(){Wire.Dispose();server.Dispose();}
        }
        static LiveRpcMember Member(object data)
        {
            return LiveRpcMember.From(RpcJson.Serializer().DeserializeObject(RpcJson.Serializer().Serialize(data)));
        }
        internal static void Run()
        {
            var bad=Member(new {user=new {id=User},voice_state=new {mute=false},volume=75});
            Check(!bad.SettingsKnown && bad.Volume==-1,"nested server mute must not impersonate local preference");
            var unknown=Member(new {user=new {id=User},mute=false,volume=221});
            Check(!unknown.SettingsKnown,"out-of-range volume");
            var fractional=Member(new {user=new {id=User},mute=false,volume=142.73287963867188});
            Check(fractional.SettingsKnown && fractional.Volume==143,"fractional Discord slider rounds to nearest percent");
            foreach(object value in new object[]{-0.1,200.1,"100",null,true})
                Check(!Member(new {user=new {id=User},mute=false,volume=value}).SettingsKnown,"invalid volume before rounding");
            foreach(int value in new[]{0,100,200})
                Check(Member(new {user=new {id=User},mute=false,volume=value}).Volume==value,"integer slider boundary");
            var avatar=Member(new {user=new {id=User,avatar="../../bad"},mute=false,volume=85});
            Check(avatar.Avatar.Contains("/embed/avatars/"),"untrusted avatar path rejected");

            // Preserve the collaborator's real cache, tokens and call: all test peers are local fixtures.
            var peers=new List<Peer>();
            var guard=new object();
            Func<Action<string,object>,Func<bool>,LiveRpcWire> open=delegate(Action<string,object> dispatch,Func<bool> stopping)
            {var p=new Peer(dispatch);lock(guard)peers.Add(p);return p.Wire;};
            Func<LiveRpcWire,bool,RpcLogin> login=delegate{return new RpcLogin{SelfId=Self,Expires=DateTime.UtcNow.AddHours(1)};};
            try
            {
                using(var rpc=new LiveRpc(open,login))
                {
                    Until(()=>rpc.Snapshot().ChannelId==Room,"roster snapshot");
                    Peer peer;lock(guard)peer=peers[0];
                    var first=rpc.Snapshot();
                    Check(first.LocalMember!=null && first.LocalMember.Id==Self && first.Members.Length==1 && first.Members[0].Id==User && first.Members[0].Volume==85 &&
                        !first.Members[0].Mute,"exclude local microphone, read listener's preferences");
                    peer.Event("SPEAKING_START",new {user_id=Self});
                    Until(()=>rpc.Snapshot().LocalMember.Speaking,"local speaking for overlay");
                    peer.Event("SPEAKING_START",new {user_id=User});
                    Until(()=>rpc.Snapshot().Members.Any(member=>member.Speaking),"speech start");
                    long boundary=rpc.Snapshot().SpeechChangedMs;
                    peer.Volume=77; // Direct Discord slider change without any dispatch.
                    Until(()=>rpc.Snapshot().Members[0].Volume==77,"background settings readback",6500);
                    Check(rpc.Snapshot().Members[0].Speaking && rpc.Snapshot().SpeechChangedMs==boundary,"poll preserves speech timeline");
                    peer.Volume=85;
                    peer.Event("SPEAKING_STOP",new {user_id=User});
                    Until(()=>rpc.Snapshot().Members.All(member=>!member.Speaking),"speech stop");
                    peer.Event("VOICE_STATE_UPDATE",peer.Row(Self,true));
                    Until(()=>rpc.Snapshot().Contaminated,"screen share");
                    int v; bool m;
                    Check(rpc.TryReadSettings(Room,User,out v,out m) && v==85 && !m,"fresh read");
                    Check(!rpc.TrySetSettings(Room,User,90,null,70,false,out v,out m) && peer.Writes==0,
                        "manual change wins compare-before-write");
                    Check(rpc.TrySetSettings(Room,User,90,true,85,false,out v,out m) && peer.Writes==1 && v==90 && m,"write/readback");
                    Check(rpc.TrySetSettings(Room,User,90,true,out v,out m) && peer.Writes==1,"no redundant writes");
                    peer.BadReadback=true;
                    Check(!rpc.TrySetSettings(Room,User,98,null,out v,out m) && v==90,"mismatched readback");
                    peer.Channel=Other;peer.Event("VOICE_CHANNEL_SELECT",new {channel_id=Other});
                    Until(()=>rpc.Snapshot().ChannelId==Other,"channel switch");
                    Check(rpc.Snapshot().Generation>first.Generation && !rpc.TrySetSettings(Room,User,55,null,out v,out m),"stale call");
                    peer.Channel=null;peer.Event("VOICE_CHANNEL_SELECT",new {channel_id=(string)null});
                    Until(()=>rpc.Snapshot().Members.Length==0 && rpc.Snapshot().ChannelId=="","leave");
                    peer.Dispose();
                    Until(()=>rpc.Snapshot().ChannelId==Room && rpc.Snapshot().Members.Length==1,"pipe reconnect",6500);
                    Check(!rpc.TryReadSettings(Room,User,out v,out m,first.Generation) &&
                        !rpc.TrySetSettings(Room,User,120,null,null,null,out v,out m,first.Generation),
                        "previous session cannot read or write in a rejoined same-ID call");
                }
            }
            finally {lock(guard)foreach(var peer in peers)peer.Dispose();}
            // No running client, then launch Discord, then one explicit consent click.
            bool available=false;
            int attempts=0;
            Peer loginPeer=null;
            Func<Action<string,object>,Func<bool>,LiveRpcWire> offline=delegate(Action<string,object> receive,Func<bool> stopping)
            {
                Interlocked.Increment(ref attempts);
                if(!Volatile.Read(ref available)) throw new IOException("fixture offline");
                var p=new Peer(receive); lock(guard){if(loginPeer!=null)loginPeer.Dispose();loginPeer=p;}
                return p.Wire;
            };
            try
            {
                using(var rpc=new LiveRpc(offline,delegate(LiveRpcWire ignored,bool interactive)
                {
                    if(!interactive)throw new RpcLoginRequired("fixture needs consent");
                    return new RpcLogin {SelfId=Self,Expires=DateTime.UtcNow.AddHours(1)};
                }))
                {
                    Until(()=>Volatile.Read(ref attempts)>0 && !rpc.Connected,"client absent");
                    Volatile.Write(ref available,true);
                    Until(()=>rpc.Status=="fixture needs consent","started client needs consent");
                    rpc.RequestAuthorization();
                    Until(()=>rpc.Snapshot().ChannelId==Room,"consent click resumes connection");
                }
            }
            finally {lock(guard)if(loginPeer!=null)loginPeer.Dispose();}
            string folder=Path.Combine(Path.GetTempPath(),"voicedock-rpc-"+Guid.NewGuid().ToString("N"));
            try
            {
                var cache=new LiveRpcAuth(folder);
                cache.Save(new LiveRpcAuth.Token {Access="fixture-secret-access",Refresh="fixture-secret-refresh",ExpiresTicks=12345});
                cache.Save(new LiveRpcAuth.Token {Access="fixture-replaced",Refresh="fixture-refresh",ExpiresTicks=67890});
                var bytes=File.ReadAllBytes(Path.Combine(folder,"discord-auth.dpapi"));
                Check(!Encoding.UTF8.GetString(bytes).Contains("fixture"),"no plaintext on disk");
                var token=cache.Load();
                Check(token.Access=="fixture-replaced" && token.ExpiresTicks==67890,"DPAPI rotation");
            }
            finally {if(Directory.Exists(folder))Directory.Delete(folder,true);}
        }

        // Explicit opt-in Windows integration check. No call is joined and no user settings are sent.
        static LiveRpcWire OpenVerified()
        {
            for(int i=0;;i++)
            {
                var wire=LiveRpcWire.Connect(delegate{},delegate{return false;});
                try { wire.Handshake(LiveRpcAuth.ClientId); return wire; }
                catch(TimeoutException)
                {
                    wire.Dispose();
                    if(i>=2) throw;
                    Thread.Sleep(3000);
                }
                catch {wire.Dispose();throw;}
            }
        }
        internal static void Live(bool exerciseExpiry)
        {
            string folder=Path.Combine(Path.GetTempPath(),"voicedock-rpc-live-"+Guid.NewGuid().ToString("N"));
            try
            {
                var auth=new LiveRpcAuth(folder);
                for(int i=0;i<2;i++)
                {
                    if(i==1 && exerciseExpiry)
                    {
                        // Age this test's isolated local cache; rebind the expired connection
                        // just as the product does before attempting OAuth renewal.
                        var entry=auth.Load(); Check(!String.IsNullOrEmpty(entry.Refresh),"refresh token returned");
                        entry.ExpiresTicks=DateTime.UtcNow.Ticks; auth.Save(entry);
                    }
                    using(var wire=OpenVerified())
                    {
                        Console.WriteLine("PASS signed Discord IPC READY");
                        var login=auth.Authenticate(wire,i==0,true);
                        Check(login.Expires>DateTime.UtcNow,"valid expiration");
                        Console.WriteLine(i==0?"PASS PKCE / token exchange / three scopes":
                            exerciseExpiry?"PASS renewed access token / three scopes / "+login.TokenSource:"PASS DPAPI cache reconnect / three scopes");
                        wire.Request("SUBSCRIBE",null,"VOICE_CHANNEL_SELECT");
                        var channel=wire.Request("GET_SELECTED_VOICE_CHANNEL",null);
                        Console.WriteLine(channel==null?"PASS current voice channel = none":"PASS current voice channel present");
                        wire.Request("UNSUBSCRIBE",null,"VOICE_CHANNEL_SELECT");
                    }
                }
            }
            finally {if(Directory.Exists(folder)) Directory.Delete(folder,true);}
        }
        static int Main(string[] args)
        {
            try
            {
                if(args.Length==1 && (args[0]=="--live" || args[0]=="--live-refresh")) Live(args[0]=="--live-refresh"); else Run();
                Console.WriteLine("PASS Windows RPC checks");return 0;
            }
            catch(Exception ex)
            {
                Console.Error.WriteLine(ex.GetType().Name+": "+ex.Message);return 1;
            }
        }
    }
}
