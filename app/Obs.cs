using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace VoiceDock
{
    // Loopback TCP avoids HTTP.sys URL registration and administrator permissions.
    public sealed class Obs : IDisposable
    {
        const int Port = 8765;
        const int MaxClients = 32;
        readonly string Host;
        readonly string Origin;
        readonly object sync = new object();
        readonly HashSet<TcpClient> clients = new HashSet<TcpClient>();
        readonly TcpListener listener;
        readonly string prefix;
        readonly Dictionary<string, byte[]> assets = new Dictionary<string, byte[]>();
        string people="[]", options="";
        long revision;
        volatile bool closed;
        internal string OverlayOptions
        {
            set { lock(sync) { if(options==value)return;options=value??"";revision++;Monitor.PulseAll(sync); } }
        }
        public string BaseUrl { get { return closed ? "" : Origin + prefix; } }
        public string Notice { get; private set; }

        public Obs() : this(Port, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VoiceDock")) { }

        internal Obs(int port, string keyDirectory)
        {
            Notice = "";
            try
            {
                bool rotated;
                prefix = "/" + GetKey(keyDirectory, out rotated);
                foreach (var asset in new[] {"source.html", "source.js"})
                {
                    using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("VoiceDock." + asset))
                    {
                        if (stream == null) throw new InvalidDataException("Missing embedded OBS source");
                        using (var reader = new StreamReader(stream, Encoding.UTF8))
                            assets.Add(asset, Encoding.UTF8.GetBytes(reader.ReadToEnd().Replace("__BASE__", prefix)));
                    }
                }
                listener = new TcpListener(IPAddress.Loopback, port);
                listener.Server.ExclusiveAddressUse = true;
                try { listener.Start(); }
                catch (SocketException ex)
                {
                    if (ex.SocketErrorCode != SocketError.AddressAlreadyInUse && ex.SocketErrorCode != SocketError.AccessDenied) throw;
                    listener.Stop();
                    listener = new TcpListener(IPAddress.Loopback, 0);
                    listener.Server.ExclusiveAddressUse = true;
                    listener.Start();
                    Notice = "OBS の既定ポートを使用できないため、「OBS オーバーレイ」で URL をコピーし直してください。";
                }
                Host = "127.0.0.1:" + ((IPEndPoint)listener.LocalEndpoint).Port.ToString(CultureInfo.InvariantCulture);
                Origin = "http://" + Host;
                if (rotated) Notice = "OBS の接続キーを再作成しました。「OBS オーバーレイ」で URL をコピーし直してください。";
                new Thread(Accept) { IsBackground = true, Name = "VoiceDock OBS" }.Start();
            }
            catch (Exception ex)
            {
                if (!(ex is IOException || ex is UnauthorizedAccessException || ex is System.Security.SecurityException ||
                    ex is SocketException || ex is CryptographicException || ex is InvalidDataException)) throw;
                if (listener != null) listener.Stop();
                closed = true;
                Notice = "OBS オーバーレイを開始できませんでした（" + ex.GetType().Name + "）。";
            }
        }

        static string ReadKey(string path)
        {
            try
            {
                using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
                {
                    if (file.Length > 256) return "";
                    using (var reader = new StreamReader(file, Encoding.UTF8))
                    {
                        string key = reader.ReadToEnd().Trim();
                        return key.Length == 64 && Array.TrueForAll(key.ToCharArray(), Uri.IsHexDigit) ? key : "";
                    }
                }
            }
            catch (FileNotFoundException) { return null; }
        }

        static string GetKey(string dir, out bool rotated)
        {
            rotated = false;
            Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, "obs-source.key");
            string key = ReadKey(path);
            if (!String.IsNullOrEmpty(key)) return key;
            // Serialize first-run creation and replacement across processes. The lock closes on process exit.
            var deadline = Stopwatch.StartNew();
            FileStream writerLock;
            while (true)
            {
                try
                {
                    writerLock = new FileStream(Path.Combine(dir, "obs-source.lock"), FileMode.OpenOrCreate,
                        FileAccess.ReadWrite, FileShare.None, 4096, FileOptions.DeleteOnClose);
                    break;
                }
                catch (IOException)
                {
                    if (deadline.ElapsedMilliseconds >= 1000) throw;
                    Thread.Sleep(25);
                }
            }
            using (writerLock)
            {
                key = ReadKey(path);
                if (!String.IsNullOrEmpty(key)) return key;
                rotated = key != null;
                var bytes = new byte[32];
                using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(bytes);
                key = BitConverter.ToString(bytes).Replace("-", "").ToLowerInvariant();
                string temp = Path.Combine(dir, Guid.NewGuid().ToString("N") + ".tmp");
                try
                {
                    File.WriteAllText(temp, key, new UTF8Encoding(false));
                    if (rotated) File.Replace(temp, path, null);
                    else File.Move(temp, path);
                    return key;
                }
                finally { if (File.Exists(temp)) File.Delete(temp); }
            }
        }

        public void Publish(string participantsJson)
        {
            lock(sync) {
                if(closed || people==participantsJson)return;
                people=participantsJson??"[]"; revision++;Monitor.PulseAll(sync);
            }
        }

        void Accept()
        {
            while (true)
            {
                TcpClient client;
                try { client = listener.AcceptTcpClient(); }
                catch (SocketException) { return; }
                catch (ObjectDisposedException) { return; }
                lock (sync)
                {
                    if (closed || clients.Count >= MaxClients) { client.Close(); if (closed) return; continue; }
                    clients.Add(client);
                }
                new Thread(delegate() { Serve(client); }) { IsBackground=true, Name="VoiceDock browser source" }.Start();
            }
        }

        static void WriteText(Stream stream, string text)
        {
            byte[] bytes = Encoding.ASCII.GetBytes(text);
            stream.Write(bytes, 0, bytes.Length);
        }

        void Respond(Stream stream, string status, string type, byte[] body)
        {
            WriteText(stream, "HTTP/1.1 "+status+"\r\nContent-Type: "+type+"\r\nContent-Length: "+body.Length+
                "\r\nCache-Control: no-store\r\nConnection: close\r\nReferrer-Policy: no-referrer\r\nX-Content-Type-Options: nosniff"+
                "\r\nCross-Origin-Resource-Policy: same-origin\r\nContent-Security-Policy: default-src 'none'; script-src 'self'; worker-src 'self'; style-src 'unsafe-inline'; img-src data: https://cdn.discordapp.com https://media.discordapp.net; connect-src 'self' ws://"+Host+"; frame-ancestors 'none'; base-uri 'none'\r\n\r\n");
            stream.Write(body,0,body.Length);
        }

        void Deny(Stream stream)
        {
            Respond(stream,"404 Not Found","text/plain",new byte[0]);
        }

        void Serve(TcpClient client)
        {
            try
            {
                client.NoDelay=true;
                client.ReceiveTimeout=2000;
                client.SendTimeout=1000;
                client.SendBufferSize=8192;
                using (var stream = client.GetStream())
                {
                    var text = new StringBuilder(1024);
                    var watch = Stopwatch.StartNew();
                    int tail = 0;
                    while (text.Length < 8192 && watch.ElapsedMilliseconds < 4000)
                    {
                        int b=stream.ReadByte(); if (b<0 || b>127) return;
                        text.Append((char)b);
                        tail=(tail<<8)|b;
                        if(tail==0x0d0a0d0a)break;
                    }
                    if(tail!=0x0d0a0d0a) return;
                    var lines=text.ToString().Split(new[]{"\r\n"},StringSplitOptions.None);
                    var first=lines[0].Split(' ');
                    if(first.Length!=3 || first[0]!="GET" || first[2]!="HTTP/1.1") {Deny(stream);return;}
                    var h=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
                    for(int i=1;i<lines.Length && lines[i].Length>0;i++)
                    {
                        int colon=lines[i].IndexOf(':'); if(colon<=0) {Deny(stream);return;}
                        string name=lines[i].Substring(0,colon);
                        if(h.ContainsKey(name)){Deny(stream);return;}
                        h.Add(name,lines[i].Substring(colon+1).Trim());
                    }
                    string value;
                    if(!h.TryGetValue("Host",out value) || value!=Host ||
                        (h.TryGetValue("Origin",out value) && value!=Origin) ||
                        (h.TryGetValue("Sec-Fetch-Site",out value) && (value=="cross-site" || value=="same-site")))
                    {Deny(stream);return;}
                    string path=first[1].Split('?')[0];
                    if(!path.StartsWith(prefix+"/",StringComparison.Ordinal)){Deny(stream);return;}
                    string route=path.Substring(prefix.Length+1);
                    if(route.StartsWith("ws/",StringComparison.Ordinal))
                    {
                        if(route!="ws/overlay"){Deny(stream);return;}
                        string key;
                        if(!h.TryGetValue("Origin",out value) || value!=Origin ||
                           !h.TryGetValue("Upgrade",out value) || !value.Equals("websocket",StringComparison.OrdinalIgnoreCase) ||
                           !h.TryGetValue("Connection",out value) || !Array.Exists(value.Split(','),v=>v.Trim().Equals("Upgrade",StringComparison.OrdinalIgnoreCase)) ||
                           !h.TryGetValue("Sec-WebSocket-Version",out value) || value!="13" ||
                           !h.TryGetValue("Sec-WebSocket-Key",out key) || Convert.FromBase64String(key).Length!=16)
                        {Deny(stream);return;}
                        string accept;
                        using(var sha=SHA1.Create())
                            accept=Convert.ToBase64String(sha.ComputeHash(Encoding.ASCII.GetBytes(key+"258EAFA5-E914-47DA-95CA-C5AB0DC85B11")));
                        WriteText(stream,"HTTP/1.1 101 Switching Protocols\r\nConnection: Upgrade\r\nUpgrade: websocket\r\nSec-WebSocket-Accept: "+accept+"\r\n\r\n");
                        Follow(client,stream);return;
                    }
                    if(route=="overlay")
                        Respond(stream,"200 OK","text/html; charset=utf-8",assets["source.html"]);
                    else if(route=="source.js")
                        Respond(stream,"200 OK","text/javascript; charset=utf-8",assets[route]);
                    else Deny(stream);
                }
            }
            catch (IOException) {}
            catch (SocketException) {}
            catch (ObjectDisposedException) {}
            catch (FormatException) {}
            finally { lock(sync) clients.Remove(client); client.Close(); }
        }

        static void Packet(Stream stream,int opcode,byte[] payload,int length)
        {
            byte[] header=new byte[10]; header[0]=(byte)(0x80|opcode);
            int n=2;
            if(length<126) header[1]=(byte)length;
            else if(length<=65535) {header[1]=126;header[2]=(byte)(length>>8);header[3]=(byte)length;n=4;}
            else {header[1]=127;for(int i=0;i<4;i++)header[9-i]=(byte)(length>>(8*i));n=10;}
            stream.Write(header,0,n);
            if(length>0)stream.Write(payload,0,length);
        }

        // The read-only protocol accepts only bounded RFC6455 control frames from the browser.
        static bool Control(Stream s)
        {
            int first=s.ReadByte(),second=s.ReadByte();
            if(first<0 || second<128 || (first&0xf0)!=0x80)return false;
            int opcode=first&15,len=second&127;
            if(len>125 || (opcode!=8 && opcode!=9 && opcode!=10))return false;
            var bytes=new byte[4+len];int i=0;
            while(i<bytes.Length){int n=s.Read(bytes,i,bytes.Length-i);if(n==0)return false;i+=n;}
            var payload=new byte[len]; for(i=0;i<len;i++)payload[i]=(byte)(bytes[4+i]^bytes[i&3]);
            if(opcode==8){Packet(s,8,new byte[0],0);return false;}
            if(opcode==9)Packet(s,10,payload,len);
            return true;
        }

        void Follow(TcpClient client,NetworkStream stream)
        {
            long sent=-1;
            while(true) {
                string message=null;
                lock(sync) {
                    if(!closed && sent==revision)Monitor.Wait(sync,1000);
                    if(closed)return;
                    if(sent!=revision){sent=revision;message=options+"\n"+people;}
                }
                Socket socket=client.Client;
                if(socket==null || (socket.Poll(0,SelectMode.SelectRead) && (socket.Available==0 || !Control(stream))))return;
                if(message!=null){var bytes=Encoding.UTF8.GetBytes(message);Packet(stream,1,bytes,bytes.Length);}
            }
        }

        public void Dispose()
        {
            TcpClient[] open;
            lock(sync)
            {
                if(closed)return;
                closed=true;open=new TcpClient[clients.Count];clients.CopyTo(open);Monitor.PulseAll(sync);
            }
            listener.Stop();
            foreach(var c in open)c.Close();
        }
    }
}
