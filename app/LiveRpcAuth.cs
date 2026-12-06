using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;

namespace VoiceDock
{
    internal sealed class RpcLoginRequired : Exception
    {
        internal RpcLoginRequired(string message) : base(message) {}
    }

    internal sealed class RpcLogin
    {
        internal string SelfId;
        internal DateTime Expires;
        internal string TokenSource;
    }

    internal sealed class LiveRpcAuth
    {
        internal const string ClientId="1579131076796883156";
        internal const string Redirect="http://127.0.0.1:43821/callback";
        internal static readonly string[] Scopes={"rpc","rpc.voice.read","rpc.voice.write"};
        readonly string path;
        internal sealed class Token
        {
            public string Access {get;set;}
            public string Refresh {get;set;}
            public long ExpiresTicks {get;set;}
        }
        internal LiveRpcAuth(string folder)
        {
            path=Path.Combine(folder,"discord-auth.dpapi");
        }
        internal Token Load()
        {
            if (!File.Exists(path)) return null;
            if (new FileInfo(path).Length>65536) throw new RpcLoginRequired("認証情報を再作成してください");
            try
            {
                var bytes=ProtectedData.Unprotect(File.ReadAllBytes(path),null,DataProtectionScope.CurrentUser);
                try { return RpcJson.Serializer().Deserialize<Token>(Encoding.UTF8.GetString(bytes)); }
                finally { Array.Clear(bytes,0,bytes.Length); }
            }
            catch(CryptographicException) { throw new RpcLoginRequired("認証情報を復号できません。再認証してください"); }
            catch(ArgumentException) { throw new RpcLoginRequired("認証情報を再作成してください"); }
            catch(InvalidOperationException) { throw new RpcLoginRequired("認証情報を再作成してください"); }
        }
        internal void Save(Token token)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var plain=Encoding.UTF8.GetBytes(RpcJson.Serializer().Serialize(token));
            string tmp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
            try
            {
                var encrypted=ProtectedData.Protect(plain,null,DataProtectionScope.CurrentUser);
                using (var f=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                { f.Write(encrypted,0,encrypted.Length); f.Flush(true); }
                if (File.Exists(path)) File.Replace(tmp,path,null); else File.Move(tmp,path);
            }
            finally { Array.Clear(plain,0,plain.Length); if (File.Exists(tmp)) File.Delete(tmp); }
        }

        static string Base64(byte[] value) { return Convert.ToBase64String(value).TrimEnd('=').Replace('+','-').Replace('/','_'); }

        static object Exchange(Dictionary<string,string> args)
        {
            // The authorization server accepts S256 without a distributed client secret.
            // Never forward the authorization code or refresh token across redirects.
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var http=(HttpWebRequest)WebRequest.Create("https://discord.com/api/oauth2/token");
            http.Method="POST"; http.AllowAutoRedirect=false; http.Timeout=11000; http.ReadWriteTimeout=11000;
            http.ContentType="application/x-www-form-urlencoded";
            args["client_id"]=ClientId;
            var pairs=new List<string>();
            foreach(var pair in args) pairs.Add(Uri.EscapeDataString(pair.Key)+"="+Uri.EscapeDataString(pair.Value));
            var bytes=Encoding.ASCII.GetBytes(String.Join("&",pairs.ToArray()));
            http.ContentLength=bytes.Length;
            try
            {
                using (var stream=http.GetRequestStream()) stream.Write(bytes,0,bytes.Length);
                using (var response=(HttpWebResponse)http.GetResponse())
                {
                    if (response.StatusCode!=HttpStatusCode.OK) throw new IOException("Discord コード交換失敗");
                    using(var reader=new StreamReader(response.GetResponseStream(),Encoding.UTF8))
                    {
                        var buffer=new char[32769];
                        int n=reader.ReadBlock(buffer,0,buffer.Length);
                        if (n>=buffer.Length) throw new InvalidDataException("認証応答が大きすぎます");
                        return RpcJson.Serializer().DeserializeObject(new string(buffer,0,n));
                    }
                }
            }
            catch(WebException e)
            {
                var response=e.Response as HttpWebResponse;
                if (response!=null) using(response)
                {
                    int code=(int)response.StatusCode;
                    if (code==400 || code==401 || code==403)
                        throw new RpcLoginRequired("Discord 認証をやり直してください (HTTP "+code+")");
                }
                throw new IOException("Discord 認証サーバーに接続できません");
            }
            finally { Array.Clear(bytes,0,bytes.Length); }
        }
        static Token Parse(object data,string previousRefresh)
        {
            var token=RpcJson.Str(data,"access_token");
            int ttl;
            if (String.IsNullOrEmpty(token) || !String.Equals(RpcJson.Str(data,"token_type"),"Bearer",StringComparison.OrdinalIgnoreCase)
                || !RpcJson.Integer(data,"expires_in",out ttl) || ttl<1 || ttl>365*86400)
                throw new InvalidDataException("認証応答の形式が不正です");
            return new Token { Access=token, Refresh=RpcJson.Str(data,"refresh_token") ?? previousRefresh,
                ExpiresTicks=DateTime.UtcNow.AddSeconds(ttl).Ticks };
        }
        static Token Interactive(LiveRpcWire wire, bool silent)
        {
            var nonce=new byte[48];
            using(var rng=RandomNumberGenerator.Create()) rng.GetBytes(nonce);
            var verifier=Base64(nonce);
            string challenge;
            using(var sha=SHA256.Create()) challenge=Base64(sha.ComputeHash(Encoding.ASCII.GetBytes(verifier)));
            var args=new Dictionary<string,object> {{"client_id",ClientId},{"scope",Scopes},{"response_type","code"},
                {"code_challenge",challenge},{"code_challenge_method","S256"}};
            if (silent) args.Add("prompt","none");
            var code=RpcJson.Str(wire.Request("AUTHORIZE",args,null,120000),"code");
            if (String.IsNullOrEmpty(code)) throw new RpcLoginRequired("Discord で認証を許可してください");
            return Parse(Exchange(new Dictionary<string,string> { {"grant_type","authorization_code"},
                {"code",code},{"code_verifier",verifier},{"redirect_uri",Redirect} }),null);
        }
        internal RpcLogin Authenticate(LiveRpcWire wire,bool interactive)
        {
            return Authenticate(wire,interactive,false);
        }
        internal RpcLogin Authenticate(LiveRpcWire wire,bool interactive,bool silent)
        {
            Token token=interactive?Interactive(wire,silent):Load();
            if (token==null || String.IsNullOrEmpty(token.Access))
                throw new RpcLoginRequired("認証するには「Discord と連携」を押してください");
            string tokenSource=interactive?"authorization-code":"cache";
            if (token.ExpiresTicks<=DateTime.UtcNow.AddMinutes(2).Ticks)
            {
                try
                {
                    if (String.IsNullOrEmpty(token.Refresh)) throw new RpcLoginRequired("Discord の再認証が必要です");
                    token=Parse(Exchange(new Dictionary<string,string> { {"grant_type","refresh_token"},{"refresh_token",token.Refresh} }),token.Refresh);
                    tokenSource="refresh_token";
                }
                catch(RpcLoginRequired)
                {
                    // Some applications may exchange PKCE codes without a secret but
                    // cannot refresh without one. Try the existing user grant exactly once.
                    try { token=Interactive(wire,true); }
                    catch(DiscordCommandError ex) { throw new RpcLoginRequired("Discord の再認証が必要です ("+ex.Code+")"); }
                    tokenSource="pkce-existing-grant";
                }
                // Persist rotated credentials before IPC operations that can fail on disconnect.
                Save(token);
            }
            else if (interactive) Save(token);
            object data;
            try { data=wire.Request("AUTHENTICATE",new { access_token=token.Access }); }
            catch(DiscordCommandError ex)
            {
                if (ex.Code==4004 || ex.Code==4006 || ex.Code==5000)
                    throw new RpcLoginRequired("保存された Discord の認証を更新してください ("+ex.Code+")");
                throw;
            }
            var scopes=RpcJson.Get(data,"scopes") as IEnumerable;
            var granted=new HashSet<string>();
            if (scopes!=null) foreach(var scope in scopes) if(scope is string) granted.Add((string)scope);
            foreach(var scope in Scopes) if (!granted.Contains(scope)) throw new RpcLoginRequired("Discord 音声の読み書き権限が必要です");
            var self=RpcJson.Str(RpcJson.Get(data,"user"),"id");
            DateTimeOffset expiration;
            if (RpcJson.Str(RpcJson.Get(data,"application"),"id")!=ClientId || !RpcJson.Id(self) ||
                !DateTimeOffset.TryParse(RpcJson.Str(data,"expires"),CultureInfo.InvariantCulture,DateTimeStyles.AssumeUniversal,out expiration)
                || expiration.UtcDateTime<=DateTime.UtcNow)
                throw new RpcLoginRequired("Discord の認証応答を確認できません");
            return new RpcLogin { SelfId=self, TokenSource=tokenSource, Expires=new DateTime(Math.Min(token.ExpiresTicks,expiration.UtcDateTime.Ticks),DateTimeKind.Utc) };
        }
    }
}
