using System;
using System.Collections.Generic;
using System.Linq;

namespace VoiceDock
{
    // The demo feeds the same estimator as a call. Its synthetic mix never leaves this method.
    internal sealed class DemoMeasurement
    {
        readonly LiveLevelEngine levels=new LiveLevelEngine();
        readonly Dictionary<string,int> volumes=new Dictionary<string,int>();
        string previous;
        long changed;
        public ChannelView[] Read(IList<PcmFrame> frames,Func<string,ChannelSettings> settings,bool paused)
        {
            if(!frames.Any(f=>f.Samples!=null))return frames.Select(f=>new ChannelView{
                Id=f.Id,Name=f.Name,Avatar=f.Avatar,Speaking=f.Speaking,Settings=settings(f.Id),
                AppliedVolume=-1,EstimatedDb=Double.NaN,Measurement="音声測定なし"}).ToArray();
            var speakers=frames.Where(f=>f.Speaking).Select(f=>f.Id).ToArray();
            string key=String.Join(",",speakers);long now=LiveSession.Now();
            if(key!=previous){changed=now;previous=key;}
            levels.SetSpeakers(changed,speakers,paused);
            var mix=new float[PcmFrame.SamplesPerBlock];
            foreach(var f in frames){
                var cfg=settings(f.Id);if(!volumes.ContainsKey(f.Id))volumes[f.Id]=100;
                if(!cfg.Auto)volumes[f.Id]=cfg.ManualVolume<0?100:cfg.ManualVolume;
                if((cfg.LiveMute??cfg.Mute) || f.Samples==null || f.Samples.Length!=mix.Length)continue;
                for(int i=0;i<mix.Length;i++)mix[i]+=f.Samples[i]*volumes[f.Id]/100f;
            }
            var next=levels.Measure(now,mix,settings,id=>(settings(id).LiveMute??settings(id).Mute)?-1:volumes[id]);
            if(next!=null)volumes[next.Id]=next.Volume;
            return frames.Select(f=>{
                var v=levels.View(f.Id);var cfg=settings(f.Id);
                return new ChannelView{Id=f.Id,Name=f.Name,Avatar=f.Avatar,Speaking=f.Speaking,Settings=cfg,
                    DiscordMuted=cfg.LiveMute??cfg.Mute,AppliedVolume=f.Samples==null?-1:volumes[f.Id],
                    EstimatedDb=v.EstimateDb,Confidence=v.Confidence,CorrectionPoints=v.CorrectionPoints,
                    Measurement=paused?"測定を一時停止":v.Status,
                    LastMeasurement=v.LastMeasuredMs<0?null:DateTime.Now.AddMilliseconds(v.LastMeasuredMs-now).ToString("HH:mm:ss")};
            }).ToArray();
        }
    }
}
