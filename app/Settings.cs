using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace VoiceDock
{
    public sealed class ChannelSettings
    {
        public double ManualDb { get; set; }
        public double TargetDb { get; set; }
        public bool Auto { get; set; }
        public bool Mute { get; set; }
        public bool? LiveMute { get; set; }
        public int ManualVolume { get; set; }

        public ChannelSettings() { ManualVolume = -1; Auto = true; TargetDb = -22; }
        public ChannelSettings Copy() { return (ChannelSettings)MemberwiseClone(); }
        public ChannelSettings Normalized()
        {
            var value = Copy();
            value.ManualVolume = Math.Max(-1, Math.Min(200, ManualVolume));
            value.ManualDb = Clamp(ManualDb, -60, 24, 0);
            value.TargetDb = Clamp(TargetDb, -40, -8, -22);
            return value;
        }
        static double Clamp(double x, double lo, double hi, double fallback)
        {
            return Double.IsNaN(x) || Double.IsInfinity(x) ? fallback : Math.Max(lo, Math.Min(hi, x));
        }
    }

    public sealed class Preferences
    {
        public ChannelSettings Defaults { get; set; }
        public Dictionary<string, ChannelSettings> Users { get; set; }
        public ObsMicSettings ObsMic { get; set; }
        public Preferences() { Defaults = new ChannelSettings(); Users = new Dictionary<string, ChannelSettings>(); }
    }
    internal sealed class SettingsFile
    {
        readonly string path;
        public readonly Preferences Data;
        public string Notice { get; private set; }
        public SettingsFile(string folder)
        {
            Directory.CreateDirectory(folder);
            path = Path.Combine(folder, "settings.json");
            Data = Read(path) ?? Read(path + ".bak") ?? new Preferences();
            Data.Defaults = (Data.Defaults ?? new ChannelSettings()).Normalized();
            Data.Users = Data.Users ?? new Dictionary<string, ChannelSettings>();
            foreach (var key in new List<string>(Data.Users.Keys))
                Data.Users[key] = (Data.Users[key] ?? Data.Defaults).Normalized();
        }
        Preferences Read(string file)
        {
            if (!File.Exists(file)) return null;
            try { return new JavaScriptSerializer().Deserialize<Preferences>(File.ReadAllText(file)); }
            catch (Exception) { Notice = "設定ファイルを読み込めませんでした。"; return null; }
        }
        public void Save()
        {
            string temp = path + ".tmp";
            try
            {
                File.WriteAllText(temp, new JavaScriptSerializer().Serialize(Data), new UTF8Encoding(false));
                if (File.Exists(path)) File.Replace(temp, path, path + ".bak");
                else File.Move(temp, path);
                Notice = "";
            }
            catch (Exception) { Notice = "設定を保存できませんでした。保存先の空き容量と権限を確認してください。"; }
        }
    }
}
