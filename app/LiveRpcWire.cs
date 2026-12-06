using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace VoiceDock
{
    internal static class RpcJson
    {
        internal static JavaScriptSerializer Serializer() { return new JavaScriptSerializer { MaxJsonLength = 1024 * 1024, RecursionLimit = 48 }; }
        internal static IDictionary<string,object> Object(object value) { return value as IDictionary<string,object>; }
        internal static object Get(object value,string key)
        {
            var fields = Object(value);
            object result;
            return fields != null && fields.TryGetValue(key,out result) ? result : null;
        }
        internal static string Str(object value,string key) { return Get(value,key) as string; }
        internal static bool IsTrue(object value,string key) { return System.Object.Equals(Get(value,key),true); }
        internal static bool Id(string value)
        {
            ulong result;
            return !String.IsNullOrEmpty(value) && value[0]!='0' &&
                UInt64.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out result);
        }
        internal static bool Integer(object data, string key, out int value)
        {
            value=0;
            var number=Get(data,key);
            if (!(number is int || number is long || number is decimal || number is double)) return false;
            var d=Convert.ToDouble(number,CultureInfo.InvariantCulture);
            if (d < 0 || d > Int32.MaxValue || Math.Abs(d-Math.Round(d)) > 0.001) return false;
            value=(int)Math.Round(d);
            return true;
        }
    }

    internal sealed class DiscordCommandError : IOException
    {
        public readonly int Code;
        public DiscordCommandError(string cmd, int code) : base(cmd+" が拒否されました ("+code+")") { Code=code; }
    }

    // All command replies and dispatches are read by one thread in wire order.
    // A single in-flight command avoids reordering writes and bounds outstanding memory.
    internal sealed class LiveRpcWire : IDisposable
    {
        const int MaxBytes = 1024 * 1024;
        readonly Stream pipe;
        readonly object state = new object(), command = new object(), writer = new object();
        readonly UTF8Encoding utf8 = new UTF8Encoding(false,true);
        readonly Action<string,object> dispatch;
        readonly TaskCompletionSource<bool> ready = new TaskCompletionSource<bool>();
        TaskCompletionSource<object> reply;
        string nonce, pending;
        volatile bool closed;
        public bool Closed { get { return closed; } }

        internal LiveRpcWire(Stream stream,Action<string,object> onDispatch)
        {
            pipe=stream;
            dispatch=onDispatch;
            new Thread(ReadLoop) { IsBackground=true, Name="VoiceDock Discord IPC events" }.Start();
        }
        internal static LiveRpcWire Connect(Action<string,object> onDispatch, Func<bool> stopping)
        {
            for (int i=0;i<10 && !stopping();i++)
            {
                // Identification prevents a pipe server from impersonating this Windows caller.
                var socket=new NamedPipeClientStream(".", "discord-ipc-"+i, PipeDirection.InOut,
                    PipeOptions.Asynchronous, TokenImpersonationLevel.Identification);
                try { socket.Connect(100); }
                catch (TimeoutException) { socket.Dispose(); continue; }
                catch (IOException) { socket.Dispose(); continue; }
                catch { socket.Dispose(); throw; }
                try
                {
                    if (!LiveRpcPeer.IsDiscord(socket)) { socket.Dispose(); continue; }
                }
                catch { socket.Dispose(); continue; }
                return new LiveRpcWire(socket,onDispatch);
            }
            throw new IOException("Discord の起動を待っています");
        }
        static T Result<T>(Task<T> task,int timeoutMs)
        {
            try
            {
                if (!task.Wait(timeoutMs)) throw new TimeoutException("Discord 応答待ちがタイムアウトしました");
            }
            catch(AggregateException) { return task.GetAwaiter().GetResult(); }
            return task.Result;
        }
        internal void Handshake(string clientId)
        {
            Write(0,utf8.GetBytes(RpcJson.Serializer().Serialize(new { v=1,client_id=clientId })));
            Result(ready.Task,6500);
        }
        internal object Request(string cmd, object args, string evt=null, int timeoutMs=5500)
        {
            lock(command)
            {
                var source=new TaskCompletionSource<object>();
                var id=Guid.NewGuid().ToString("N");
                lock(state)
                {
                    if (closed) throw new IOException("Discord RPC 切断");
                    pending=cmd; nonce=id; reply=source;
                }
                try
                {
                    var envelope=new Dictionary<string,object> { {"cmd",cmd}, {"args",args ?? new object()}, {"nonce",id} };
                    if (evt!=null) envelope["evt"]=evt;
                    Write(1,utf8.GetBytes(RpcJson.Serializer().Serialize(envelope)));
                    return Result(source.Task,timeoutMs);
                }
                catch(DiscordCommandError) { throw; }
                catch { Dispose(); throw; }
                finally { lock(state) { reply=null; pending=null; nonce=null; } }
            }
        }
        void Write(int op,byte[] payload)
        {
            if (payload.Length>MaxBytes) throw new InvalidDataException();
            var packet=new byte[8+payload.Length];
            Buffer.BlockCopy(BitConverter.GetBytes(op),0,packet,0,4);
            Buffer.BlockCopy(BitConverter.GetBytes(payload.Length),0,packet,4,4);
            Buffer.BlockCopy(payload,0,packet,8,payload.Length);
            lock(writer) pipe.Write(packet,0,packet.Length);
        }
        void ReadExact(byte[] buffer)
        {
            for (int offset=0;offset<buffer.Length;)
            {
                int n=pipe.Read(buffer,offset,buffer.Length-offset);
                if (n==0) throw new EndOfStreamException();
                offset+=n;
            }
        }
        void ReadLoop()
        {
            var header=new byte[8];
            try
            {
                while (!closed)
                {
                    ReadExact(header);
                    int op=BitConverter.ToInt32(header,0), length=BitConverter.ToInt32(header,4);
                    if (op<1 || op>4 || length<0 || length>MaxBytes) throw new InvalidDataException();
                    var bytes=new byte[length]; ReadExact(bytes);
                    if (op==3) { Write(4,bytes); continue; }
                    if (op==4) continue;
                    if (op==2) break;
                    var frame=RpcJson.Serializer().DeserializeObject(utf8.GetString(bytes));
                    var cmd=RpcJson.Str(frame,"cmd"); var evt=RpcJson.Str(frame,"evt"); var data=RpcJson.Get(frame,"data");
                    if (!ready.Task.IsCompleted)
                    {
                        int version;
                        if (cmd!="DISPATCH" || evt!="READY" || !RpcJson.Integer(data,"v",out version) || version!=1)
                            throw new InvalidDataException();
                        ready.TrySetResult(true);
                    }
                    else if (cmd=="DISPATCH") dispatch(evt,data);
                    else lock(state)
                    {
                        if (reply==null || nonce!=RpcJson.Str(frame,"nonce")) continue;
                        if (pending!=cmd) throw new InvalidDataException();
                        int code;
                        if (evt=="ERROR") reply.TrySetException(new DiscordCommandError(cmd,RpcJson.Integer(data,"code",out code)?code:-1));
                        else reply.TrySetResult(data);
                    }
                }
            }
            catch(Exception) { /* A broken or malformed stream ends this session. */ }
            finally { Dispose(); }
        }
        public void Dispose()
        {
            lock(state)
            {
                if (closed) return;
                closed=true;
                var ex=new IOException("Discord RPC 切断");
                ready.TrySetException(ex);
                if (reply!=null) reply.TrySetException(ex);
            }
            pipe.Dispose();
        }
    }
}
