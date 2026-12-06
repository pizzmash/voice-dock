using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Threading;

namespace VoiceDock
{
    // Optional transport for an independently authorized local input provider.
    // A VDF1 snapshot has 20 ms of PCM per member. VDM1 carries only roster and speech flags.
    internal sealed class AdapterInput : IVoiceInput
    {
        internal const int Magic = 0x31464456; // little endian "VDF1"
        internal const int MetadataMagic = 0x314D4456; // little endian "VDM1"
        readonly string pipeName;
        readonly Thread receiver;
        readonly object sync = new object();
        readonly Stopwatch clock = Stopwatch.StartNew();
        readonly Queue<IList<PcmFrame>> queue = new Queue<IList<PcmFrame>>(3);
        static readonly IList<PcmFrame> none = new PcmFrame[0];
        IList<PcmFrame> silentRoster = none;
        NamedPipeServerStream server;
        volatile bool stopping;
        volatile string status = "ローカルPCMアダプター待機中";
        long lastPacket;
        public string Status { get { return status; } }
        public AdapterInput(string name)
        {
            pipeName=name;
            receiver=new Thread(Listen) {IsBackground=true,Name="VoiceDock input adapter"};
            receiver.Start();
        }
        static PipeSecurity Access()
        {
            var acl=new PipeSecurity();
            using (var identity=WindowsIdentity.GetCurrent())
            {
                acl.SetOwner(identity.User);
                acl.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid,null),
                    PipeAccessRights.FullControl,AccessControlType.Deny));
                acl.AddAccessRule(new PipeAccessRule(identity.User,PipeAccessRights.FullControl,AccessControlType.Allow));
            }
            return acl;
        }
        static string Text(BinaryReader reader,int max)
        {
            int length=reader.ReadUInt16();
            if(length>max) throw new InvalidDataException();
            byte[] data=reader.ReadBytes(length);
            if(data.Length!=length) throw new EndOfStreamException();
            return new UTF8Encoding(false,true).GetString(data);
        }
        static IList<PcmFrame> Packet(BinaryReader reader,out bool metadataOnly)
        {
            int magic=reader.ReadInt32();
            metadataOnly=magic==MetadataMagic;
            if(!metadataOnly && magic!=Magic) throw new InvalidDataException();
            int count=reader.ReadUInt16();
            if(count>64) throw new InvalidDataException();
            var roster=new List<PcmFrame>(count);
            var ids=new HashSet<string>();
            for(int n=0;n<count;n++)
            {
                string id=Text(reader,24);
                ulong numeric;
                if(!UInt64.TryParse(id,System.Globalization.NumberStyles.None,
                    System.Globalization.CultureInfo.InvariantCulture,out numeric) || numeric==0 || !ids.Add(id))
                    throw new InvalidDataException();
                string display=Text(reader,256), avatar=Text(reader,1024);
                byte speaking=reader.ReadByte();
                if(speaking>1) throw new InvalidDataException();
                if(metadataOnly)
                {
                    roster.Add(new PcmFrame {Id=id,Name=display,Avatar=avatar,Speaking=speaking==1});
                    continue;
                }
                byte[] bytes=reader.ReadBytes(4*PcmFrame.SamplesPerBlock);
                if(bytes.Length!=4*PcmFrame.SamplesPerBlock) throw new EndOfStreamException();
                var samples=new float[PcmFrame.SamplesPerBlock]; Buffer.BlockCopy(bytes,0,samples,0,bytes.Length);
                for(int i=0;i<samples.Length;i++)
                    if(Single.IsNaN(samples[i]) || Math.Abs(samples[i])>1) throw new InvalidDataException();
                roster.Add(new PcmFrame {Id=id,Name=display,Avatar=avatar,Speaking=speaking==1,Samples=samples});
            }
            return roster;
        }
        void Listen()
        {
            while(!stopping)
            {
                try
                {
                    using(var pipe=new NamedPipeServerStream(pipeName,PipeDirection.InOut,1,PipeTransmissionMode.Byte,
                        PipeOptions.Asynchronous,16384,0,Access()))
                    {
                        lock(sync){if(stopping)return; server=pipe;}
                        pipe.WaitForConnection();
                        using(var reader=new BinaryReader(pipe,Encoding.UTF8,true))
                        {
                            while(!stopping)
                            {
                                bool metadataOnly;
                                var packet=Packet(reader,out metadataOnly);
                                lock(sync)
                                {
                                    lastPacket=clock.ElapsedMilliseconds;
                                    if(metadataOnly)
                                    {
                                        queue.Clear(); silentRoster=packet;
                                        status="ローカルアダプターから参加者・発話状態を受信中（PCM未接続）";
                                    }
                                    else
                                    {
                                        if(silentRoster.Count>0 && silentRoster[0].Samples==null) silentRoster=none;
                                        if(queue.Count==3) queue.Dequeue();
                                        queue.Enqueue(packet);
                                        status="ローカルアダプターからPCM受信中（Discord接続は送信側で確認）";
                                    }
                                }
                            }
                        }
                    }
                }
                catch(Exception e)
                {
                    if(!stopping) status=e is InvalidDataException ? "PCM形式エラー • 入力を切断" : "ローカルPCMアダプター待機中";
                }
                finally { lock(sync){server=null;queue.Clear();silentRoster=none;} }
                if(!stopping)Thread.Sleep(100);
            }
        }
        public IList<PcmFrame> Read(long tick)
        {
            lock(sync)
            {
                if(clock.ElapsedMilliseconds-lastPacket>500)
                {
                    queue.Clear();silentRoster=none;
                    if(status.StartsWith("ローカルアダプターから",StringComparison.Ordinal))status="アダプター入力が途切れました";
                    return none;
                }
                if(queue.Count==0)return silentRoster;
                var packet=queue.Dequeue();
                // Rebuild only when metadata changes. Never replay the last non-silent frame.
                bool changed=packet.Count!=silentRoster.Count;
                for(int i=0;!changed && i<packet.Count;i++)
                    changed=packet[i].Id!=silentRoster[i].Id || packet[i].Name!=silentRoster[i].Name || packet[i].Avatar!=silentRoster[i].Avatar;
                if(changed)
                {
                    var next=new List<PcmFrame>(packet.Count);
                    foreach(var f in packet)next.Add(new PcmFrame{Id=f.Id,Name=f.Name,Avatar=f.Avatar,Samples=new float[PcmFrame.SamplesPerBlock]});
                    silentRoster=next;
                }
                return packet;
            }
        }
        public void Dispose()
        {
            stopping=true;
            lock(sync){if(server!=null)server.Dispose();}
            receiver.Join(1500);
        }
    }
}
