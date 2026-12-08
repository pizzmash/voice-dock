using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;

namespace VoiceDock
{
    public sealed class ObsMicSettings
    {
        public bool Enabled { get; set; }
        public int Port { get; set; }
        public string Microphone { get; set; }
        public string Discord { get; set; }
        public string ProtectedPassword { get; set; }
        public ObsMicSettings() { Port = 4455; }

        internal string Password()
        {
            if (String.IsNullOrEmpty(ProtectedPassword)) return "";
            return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(ProtectedPassword),
                null, DataProtectionScope.CurrentUser));
        }

        internal void SetPassword(string value)
        {
            ProtectedPassword = value.Length == 0 ? null : Convert.ToBase64String(
                ProtectedData.Protect(Encoding.UTF8.GetBytes(value), null, DataProtectionScope.CurrentUser));
        }

        internal bool Valid()
        {
            return Port > 0 && Port <= 65535 && !String.IsNullOrWhiteSpace(Microphone)
                && !String.IsNullOrWhiteSpace(Discord) && Microphone != Discord;
        }
    }

    internal sealed class ObsMicLevel
    {
        readonly List<double> speech = new List<double>();
        internal void Reset() { speech.Clear(); }

        // OBS reports post-fader RMS as the first value in each channel tuple.
        internal double? Observe(double rms)
        {
            if (!(rms > 0.001 && rms <= 4)) return null;
            speech.Add(20 * Math.Log10(rms));
            if (speech.Count < 24) return null;
            speech.Sort();
            double median = (speech[11] + speech[12]) / 2;
            Reset();
            return median;
        }

        internal static double Next(double current, double measured, double target, double discordFader)
        {
            double error = target + discordFader - measured;
            if (Math.Abs(error) <= 1.5 || current <= -96 || discordFader <= -96) return current;
            // Limit each adjustment to 1 dB. Never amplify past +6 dB.
            if (error > 0) return Math.Max(current, Math.Min(6, current + Math.Min(error, 1)));
            return Math.Max(-96, current + Math.Max(error, -1));
        }
    }
}
