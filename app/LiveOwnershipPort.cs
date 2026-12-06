namespace VoiceDock
{
    // Bound to one selected channel. LiveRpc verifies channel membership and checks
    // the expected values again immediately before SET_USER_VOICE_SETTINGS.
    internal sealed class LiveVolumePort : ILiveVoiceVolume
    {
        readonly LiveRpc rpc;
        readonly string channel;
        readonly long generation;
        public LiveVolumePort(LiveRpc rpc,string channelId) : this(rpc,channelId,rpc.Snapshot().Generation) {}
        public LiveVolumePort(LiveRpc rpc,string channelId,long generation) { this.rpc=rpc; channel=channelId; this.generation=generation; }
        public bool Read(string user, out LiveVoiceValue value)
        {
            int volume; bool mute;
            bool ok = rpc.TryReadSettings(channel,user,out volume,out mute,generation);
            value = new LiveVoiceValue(volume,mute); return ok;
        }
        public bool CompareSet(string user,int? volume,bool? mute,int? expectedVolume,bool? expectedMute,out LiveVoiceValue value)
        {
            int readVolume; bool readMute;
            bool ok = rpc.TrySetSettings(channel,user,volume,mute,expectedVolume,expectedMute,out readVolume,out readMute,generation);
            value = new LiveVoiceValue(readVolume,readMute); return ok;
        }
    }
}
