using System;

namespace VoiceDock
{
    public sealed class ChannelView
    {
        public string Id, Name, Avatar;
        public bool Speaking;
        public ChannelSettings Settings;
        public bool Local, DiscordMuted;
        public int AppliedVolume = -1;
        public double EstimatedDb = Double.NaN, Confidence, CorrectionPoints;
        public string Measurement, LastMeasurement;
        public ChannelView Copy()
        {
            var c = (ChannelView)MemberwiseClone(); c.Settings = Settings.Copy(); return c;
        }
    }
    internal sealed class PcmFrame
    {
        public string Id, Name, Avatar;
        public bool Speaking;
        public const int SamplesPerBlock=960;
        public float[] Samples;
    }
}
