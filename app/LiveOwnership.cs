using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;

namespace VoiceDock
{
    internal struct LiveVoiceValue
    {
        public readonly int Volume;
        public readonly bool Mute;
        public LiveVoiceValue(int volume, bool mute) { Volume = volume; Mute = mute; }
    }
    internal interface ILiveVoiceVolume
    {
        bool Read(string user, out LiveVoiceValue value);
        bool CompareSet(string user, int? volume, bool? mute, int? expectedVolume, bool? expectedMute, out LiveVoiceValue verified);
    }

    // Per authenticated account. A durable intent precedes EACH remote write, including
    // rollback. Original, prior and requested values cover either outcome of a lost reply.
    internal sealed class LiveOwnership : IDisposable
    {
        public sealed class Field
        {
            public bool Owned { get; set; }
            public bool External { get; set; }
            public bool Pending { get; set; }
            public bool Restoring { get; set; }
            public int Original { get; set; }
            public int From { get; set; }
            public int To { get; set; }
        }
        public sealed class Entry
        {
            public Field Volume { get; set; }
            public Field Mute { get; set; }
            public Entry() { Volume = new Field(); Mute = new Field(); }
        }
        public sealed class Journal
        {
            public int Version { get; set; }
            public string Account { get; set; }
            public Dictionary<string, Entry> Users { get; set; }
        }

        readonly object gate = new object();
        readonly string path;
        readonly JavaScriptSerializer json = new JavaScriptSerializer();
        FileStream fileLock;
        Journal log;
        bool blocked;
        string notice = "";
        public string Notice { get { lock (gate) return notice; } }
        public string[] PendingIds { get { lock (gate) return log == null ? new string[0] :
            log.Users.Where(kv => kv.Value.Volume.Owned || kv.Value.Mute.Owned).Select(kv => kv.Key).ToArray(); } }
        static bool Snowflake(string id)
        {
            ulong number;
            return !String.IsNullOrEmpty(id) && id[0] != '0' && UInt64.TryParse(id, NumberStyles.None,
                CultureInfo.InvariantCulture, out number);
        }
        static bool ValidField(Field f, int max)
        {
            return f != null && !(f.External && f.Owned) && (!f.Pending || f.Owned) && (!f.Restoring || f.Pending)
                && Math.Min(f.Original, Math.Min(f.From, f.To)) >= 0 && Math.Max(f.Original, Math.Max(f.From, f.To)) <= max;
        }
        public LiveOwnership(string folder, string accountId)
        {
            if (!Snowflake(accountId)) throw new ArgumentException("Discord アカウントを識別できません");
            path = Path.Combine(folder, "discord-ownership-" + accountId + ".json");
            try {
                Directory.CreateDirectory(folder);
                fileLock = new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
                if (File.Exists(path)) {
                    log = json.Deserialize<Journal>(File.ReadAllText(path, Encoding.UTF8));
                    if (log == null || log.Version != 1 || log.Account != accountId || log.Users == null ||
                        log.Users.Any(kv => !Snowflake(kv.Key) || kv.Value == null ||
                            !ValidField(kv.Value.Volume,200) || !ValidField(kv.Value.Mute,1)))
                        throw new InvalidDataException();
                } else log = new Journal { Account = accountId, Version = 1, Users = new Dictionary<string,Entry>() };
            } catch {
                blocked = true; log = null;
                notice = "復元記録を開けません。別の起動中の VoiceDock、ファイルの状態と権限を確認してください。";
            }
        }

        bool Save()
        {
            if (blocked) return false;
            try {
                var bytes = new UTF8Encoding(false).GetBytes(json.Serialize(log));
                using (var f = new FileStream(path + ".tmp", FileMode.Create, FileAccess.Write, FileShare.None)) {
                    f.Write(bytes, 0, bytes.Length); f.Flush(true);
                }
                if (File.Exists(path)) File.Replace(path + ".tmp", path, null);
                else File.Move(path + ".tmp", path);
                return true;
            } catch {
                blocked = true; notice = "復元記録を書き込めません。Discordへの設定変更を停止しました。";
                return false;
            }
        }

        static bool Reconcile(Field f, int actual)
        {
            if (!f.Owned) return false;
            if (actual == f.To) {
                if (!f.Pending) return false;
                if (f.Restoring) f.Owned = false;
            } else if (f.Pending && actual == f.From) {
                // Intent reached disk, but the endpoint still has the pre-write value.
                if (actual == f.Original) f.Owned = false;
            } else {
                f.Owned = false; f.External = true;
            }
            f.Pending = f.Restoring = false; f.From = f.To = actual;
            return true;
        }
        static int? Stage(Field f, int actual, int? requested, bool restore)
        {
            if (!requested.HasValue || f.External || (restore && !f.Owned)) return null;
            int desired = restore ? f.Original : requested.Value;
            if (actual == desired) {
                if (restore) f.Owned = false;
                else if (!f.Owned) { f.Owned = true; f.Original = f.From = f.To = actual; }
                return null;
            }
            if (!f.Owned) f.Original = actual;
            f.Owned = f.Pending = true;
            f.Restoring = restore; f.From = actual; f.To = desired;
            return desired;
        }

        bool Persist(string id, Entry e)
        {
            if (!(e.Volume.Owned || e.Volume.External || e.Mute.Owned || e.Mute.External)) log.Users.Remove(id);
            return Save();
        }
        public bool IsExternal(string id, bool volume=true, bool mute=true)
        {
            lock(gate) { Entry e; return log != null && log.Users.TryGetValue(id,out e)
                && ((volume && e.Volume.External) || (mute && e.Mute.External)); }
        }
        public bool Owns(string id, bool volume=true, bool mute=true)
        {
            lock(gate) { Entry e; return log != null && log.Users.TryGetValue(id,out e)
                && ((volume && e.Volume.Owned) || (mute && e.Mute.Owned)); }
        }
        public bool MarkExternal(string id, bool volume, bool mute)
        {
            lock (gate) {
                if (blocked || !Snowflake(id)) return false;
                Entry e;
                if (!log.Users.TryGetValue(id,out e)) e = new Entry();
                bool holdVolume = volume && !e.Volume.Owned && !e.Volume.External;
                bool holdMute = mute && !e.Mute.Owned && !e.Mute.External;
                if (!holdVolume && !holdMute) return true;
                if (holdVolume) e.Volume.External = true;
                if (holdMute) e.Mute.External = true;
                log.Users[id] = e;
                notice = "Discord側の手動変更を保持しています。";
                return Persist(id,e);
            }
        }
        public bool ReleaseExternal(string id, bool volume=true, bool mute=true)
        {
            lock(gate) {
                if (blocked) return false;
                Entry e; if (!log.Users.TryGetValue(id,out e)) return true;
                if (!(volume && e.Volume.External) && !(mute && e.Mute.External)) return true;
                if (volume) e.Volume.External = false;
                if (mute) e.Mute.External = false;
                return Persist(id,e);
            }
        }
        public bool Observe(string id, LiveVoiceValue snapshot, ILiveVoiceVolume port)
        {
            lock(gate) {
                if (blocked) return false;
                Entry e;
                if (!log.Users.TryGetValue(id,out e)) return true;
                if ((!e.Volume.Owned || (!e.Volume.Pending && snapshot.Volume == e.Volume.To)) &&
                    (!e.Mute.Owned || (!e.Mute.Pending && (snapshot.Mute ? 1 : 0) == e.Mute.To))) return true;
                // A roster event may predate our RPC acknowledgement. Verify before yielding ownership.
                LiveVoiceValue live;
                if (!port.Read(id,out live)) { notice = "Discordの変更を確認できません。再接続を待っています。"; return false; }
                bool changed = Reconcile(e.Volume,live.Volume) | Reconcile(e.Mute,live.Mute ? 1 : 0);
                if (changed && !Persist(id,e)) return false;
                if (e.Volume.External || e.Mute.External) notice = "Discord側の手動変更を保持しています。";
                return true;
            }
        }
        public bool Apply(string id, int? volume, bool? mute, ILiveVoiceVolume port)
        {
            lock(gate) return Change(id,volume,mute,false,port);
        }
        public bool Restore(string id, ILiveVoiceVolume port, bool volume=true, bool mute=true)
        {
            lock(gate) return Change(id,volume ? (int?)0 : null,mute ? (bool?)false : null,true,port);
        }
        bool Change(string id, int? volume, bool? mute, bool restore, ILiveVoiceVolume port)
        {
            if (blocked) return false;
            if (!Snowflake(id) || volume < 0 || volume > 200) { notice = "無効なDiscord設定です。"; return false; }
            Entry e;
            if (!log.Users.TryGetValue(id,out e)) {
                if (restore || (!volume.HasValue && !mute.HasValue)) return true;
                e = new Entry();
            }
            if (restore && !(volume.HasValue && e.Volume.Owned) && !(mute.HasValue && e.Mute.Owned)) return true;
            LiveVoiceValue live;
            if (!port.Read(id,out live)) { notice = restore ? "元のDiscord設定の復元待ちです。" : "Discordの現在設定を読み取れません。"; return false; }
            bool wasOwnedVolume = e.Volume.Owned, wasOwnedMute = e.Mute.Owned;
            bool changed = Reconcile(e.Volume,live.Volume) | Reconcile(e.Mute,live.Mute ? 1 : 0);
            var v = Stage(e.Volume,live.Volume,volume,restore);
            var m = Stage(e.Mute,live.Mute ? 1 : 0,mute.HasValue ? (mute.Value ? (int?)1 : 0) : null,restore);
            bool external = !restore && ((volume.HasValue && e.Volume.External) || (mute.HasValue && e.Mute.External));
            if (changed || v.HasValue || m.HasValue || wasOwnedMute != e.Mute.Owned || wasOwnedVolume != e.Volume.Owned) {
                log.Users[id] = e;
                if (!Persist(id,e)) return false;
            }
            if (!v.HasValue && !m.HasValue) {
                if (external) notice = "Discord側の手動変更を保持しています。";
                return !external;
            }
            LiveVoiceValue result;
            bool sent = port.CompareSet(id, v, m.HasValue ? (bool?)(m.Value != 0) : null,
                v.HasValue ? (int?)live.Volume : null, m.HasValue ? (bool?)live.Mute : null, out result);
            if (!sent && !port.Read(id,out result)) { notice = "Discordの応答待ちです。復元記録を保持しています。"; return false; }
            bool reached = (!v.HasValue || result.Volume == v.Value) && (!m.HasValue || result.Mute == (m.Value != 0));
            Reconcile(e.Volume,result.Volume); Reconcile(e.Mute,result.Mute ? 1 : 0);
            if (!Persist(id,e)) return false;
            if (!reached || external) {
                notice = e.Volume.External || e.Mute.External ? "Discord側の手動変更を保持しています。" : "Discord設定の変更または復元を確認できません。";
                return false;
            }
            notice = ""; return true;
        }
        public bool Recover(IEnumerable<string> presentIds, ILiveVoiceVolume port)
        {
            lock(gate) {
                if (blocked) return false;
                bool ok = true;
                var present = new HashSet<string>(presentIds);
                foreach (var id in PendingIds) if (present.Contains(id)) ok = Restore(id,port) && ok;
                return ok;
            }
        }
        public void Dispose() { lock(gate) { blocked = true; if (fileLock != null) fileLock.Dispose(); fileLock = null; } }
    }
}
