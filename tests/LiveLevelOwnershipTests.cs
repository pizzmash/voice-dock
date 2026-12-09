using System;
using System.Collections.Generic;
using System.IO;

namespace VoiceDock
{
    internal static class LiveLevelOwnershipTests
    {
        static int checks;
        static void Check(bool test, string reason) { checks++; if (!test) throw new Exception(reason); }
        sealed class Sound
        {
            public readonly LiveLevelEngine Engine = new LiveLevelEngine();
            public readonly ChannelSettings Settings = new ChannelSettings();
            public int Volume = 100, Writes;
            public long Ms;
            public readonly List<int> Values = new List<int>();
            readonly float[] block = new float[960];
            public Func<int,double> Curve = v => 30*Math.Log10(Math.Max(1,v) / 100.0);
            public void Speakers(params string[] ids) { Engine.SetSpeakers(Ms,ids,false); }
            public void Run(int duration, double sourceDb, bool dynamicVoice = true)
            {
                long end=Ms+duration;
                while(Ms<end) {
                    double envelope = dynamicVoice ? 2.8*Math.Sin(Ms * (2*Math.PI/520)) : 0;
                    double rms = Math.Pow(10,(sourceDb+Curve(Volume)+envelope)/20);
                    for (int i=0;i<block.Length;i++) block[i]=(float)(rms*1.41421356*Math.Sin(i*Math.PI/120.0));
                    var d=Engine.Measure(Ms,block,id=>Settings,id=>Volume);
                    if (d!=null) { Volume=d.Volume; Values.Add(Volume); Writes++; }
                    Ms+=20;
                }
            }
        }
        static void Levels()
        {
            var t=new Sound(); t.Speakers("2"); t.Run(1600,-33); Check(t.Writes==0,"short utterance guard");
            t.Speakers("2","3"); t.Run(6000,-16); Check(t.Writes==0 && t.Engine.View("2").Status.Contains("同時"),"overlap freeze");
            t.Speakers("3"); t.Run(440,-22); t.Speakers("2"); t.Run(420,-22);
            Check(t.Engine.View("3").LastMeasuredMs<0,"short turn and tail discarded");
            t.Engine.Reset(); t.Speakers("2"); t.Run(12000,-34,false);
            Check(t.Writes==0 && t.Engine.View("2").LastMeasuredMs<0,"stationary tone excluded");
            t.Engine.SetSpeakers(t.Ms,new[]{"2"},true); t.Run(5000,-20);
            Check(t.Writes==0 && t.Engine.View("2").Status.Contains("混入"),"known stream contamination");
            t.Speakers(); t.Run(3000,-18); t.Speakers("2"); t.Run(1200,-22);
            Check(t.Writes==0 && t.Engine.View("2").LastMeasuredMs<0,"unsignalled audio quarantine");
            t.Settings.Auto=false; t.Run(10000,-29);
            var view=t.Engine.View("2");
            Check(t.Writes==0 && view.Confidence==1 && Math.Abs(view.EstimateDb+29)<1.2 && view.LastMeasuredMs>0,"manual-only monitoring");

            var turns=new Sound();
            for(int n=0;n<10;n++){
                turns.Speakers("2");turns.Run(1100,-29);
                turns.Speakers("3");turns.Run(1100,-35);
            }
            Check(turns.Engine.View("2").LastMeasuredMs>=0 && turns.Engine.View("3").LastMeasuredMs>=0,
                "short alternating turns should accumulate guarded evidence per speaker");
            Check(turns.Engine.View("2").EstimateDb>turns.Engine.View("3").EstimateDb,
                "short turns must retain speaker attribution");
            var unknown=new Sound{Volume=-1,Curve=v=>0};
            unknown.Speakers("2");unknown.Run(9000,-33);
            Check(unknown.Engine.View("2").LastMeasuredMs>=0 && unknown.Writes==0,
                "unknown Discord settings allow metering only");
            var switched = new Sound(); switched.Settings.Auto=false; switched.Speakers("2");
            switched.Run(6000,-29); switched.Run(200,-12); // other person audible just before RPC switches
            long edge=switched.Ms; switched.Speakers("3"); switched.Run(260,-12); switched.Run(8000,-36);
            Check(switched.Engine.View("2").LastMeasuredMs <= edge-320 &&
                Math.Abs(switched.Engine.View("2").EstimateDb+29)<1.2,"trailing guard excludes audio ahead of RPC");
            Check(Math.Abs(switched.Engine.View("3").EstimateDb+36)<1.2,"new speaker excludes previous tail");
            long old=switched.Engine.View("3").LastMeasuredMs;
            switched.Ms+=3000; switched.Run(180,-19);
            Check(switched.Engine.View("3").LastMeasuredMs==old,"capture gap starts new guard");
            foreach (double exponent in new[]{1.0,2.0,3.5}) {
                var f=new Sound { Curve = v=>20*exponent*Math.Log10(Math.Max(1,v)/100.0) };
                f.Speakers("2"); f.Run(180000,-25);
                double observed=-25+f.Curve(f.Volume);
                Check(Math.Abs(observed+22)<2.5,"nonlinear feedback convergence");
                int before=f.Writes, applied=f.Volume;
                f.Run(90000,-25); Check(f.Writes==before && f.Volume==applied,"steady state no repeated RPC writes");
                f.Speakers("2","3"); f.Run(6000,-18); Check(f.Volume==applied && f.Writes==before,"overlap retains applied gain");
                f.Speakers("2"); f.Settings.ManualDb=3; f.Run(120000,-25);
                Check(f.Volume>applied && Math.Abs(-25+f.Curve(f.Volume)+19)<3.2,"manual trim survives feedback");
                Check(f.Volume<=140 && f.Engine.View("2").CorrectionPoints==f.Volume-100,"bounded applied points");
                Console.WriteLine("curveExponent={0} applied={1} observedDb={2:F2} trimApplied={3} writes={4}",
                    exponent,applied,observed,f.Volume,f.Writes);
            }
            var loud=new Sound(); loud.Speakers("2"); loud.Run(100000,-16);
            Check(loud.Volume<100 && loud.Volume>=60,"negative feedback above target");
            loud.Engine.ResetUser("2"); Check(loud.Engine.View("2").Confidence==0,"old estimate removed");
            var sat=new Sound {Curve=v=>0}; sat.Speakers("2"); sat.Run(360000,-39);
            Check(sat.Volume==140 && sat.Writes<=10,"flat response cannot run away");
            var muted = new Sound { Volume=0 }; muted.Speakers("2"); muted.Run(12000,-20);
            Check(muted.Writes==0 && muted.Engine.View("2").LastMeasuredMs<0,"muted zero remains zero");
            var impulse = new Sound(); impulse.Speakers("2"); impulse.Run(5000,-2);
            Check(impulse.Writes==0 && impulse.Engine.View("2").LastMeasuredMs<0,"clipping excluded");
            var speech=new Sound(); speech.Settings.Auto=false; speech.Speakers("2");
            var hiss=new float[960];
            for(int i=0;i<hiss.Length;i++)hiss[i]=i%2==0?.05f:-.05f;
            for(int i=0;i<200;i++){
                speech.Engine.Measure(speech.Ms,hiss,id=>speech.Settings,id=>100);
                speech.Ms+=20;
            }
            Check(speech.Engine.View("2").LastMeasuredMs<0,"noise alone must not count");
            for(int i=0;i<20;i++){
                speech.Run(160,-29);
                speech.Engine.Measure(speech.Ms,hiss,id=>speech.Settings,id=>100);
                speech.Ms+=20;
            }
            Check(Math.Abs(speech.Engine.View("2").EstimateDb+29)<1.2,"brief noisy frames must not erase clean speech");
        }

        static void LongRun()
        {
            // Replay one simulated hour in 20 ms frames. Reuse a periodic synthetic source.
            var engine=new LiveLevelEngine();
            var cfg=new ChannelSettings();
            var blocks=new float[26][];
            for(int part=0;part<blocks.Length;part++) {
                var samples=blocks[part]=new float[960];
                double db=-22+2.8*Math.Sin(part*2*Math.PI/blocks.Length);
                for(int i=0;i<samples.Length;i++) samples[i]=(float)(Math.Pow(10,db/20)*1.4142*Math.Sin(i*Math.PI/120));
            }
            int requests=0;
            for(int tick=0;tick<180000;tick++) {
                if(tick%1500==0)engine.SetSpeakers(tick*20L,new[]{tick/1500%2==0?"2":"3"},false);
                if(engine.Measure(tick*20L,blocks[tick%26],id=>cfg,id=>100)!=null)requests++;
            }
            Check(requests==0 && engine.View("2").Confidence==1 && engine.View("3").Confidence==1,
                "one hour alternating speakers at target with zero unnecessary writes");
        }

        sealed class Remote : ILiveVoiceVolume
        {
            public int Volume=77, Writes;
            public bool Mute, Offline, LoseAck, FailBeforeSet, FailAfterSet, Race;
            public bool Read(string id,out LiveVoiceValue val) { val=new LiveVoiceValue(Volume,Mute);return !Offline; }
            public bool CompareSet(string id,int? v,bool? m,int? eV,bool? eM,out LiveVoiceValue result) {
                if (Race) { Volume=123; Race=false; }
                result=new LiveVoiceValue(Volume,Mute);
                if (FailBeforeSet) throw new InvalidOperationException();
                if (Offline || (eV.HasValue && eV.Value!=Volume) || (eM.HasValue && eM.Value!=Mute)) return false;
                if(v.HasValue)Volume=v.Value;if(m.HasValue)Mute=m.Value;Writes++;
                result=new LiveVoiceValue(Volume,Mute);
                if (FailAfterSet) throw new InvalidOperationException();
                if (LoseAck) { Offline=true; return false; }
                return true;
            }
        }
        static void Ownership(string dir)
        {
            const string id="42";var r=new Remote();
            using(var o=new LiveOwnership(dir,"1")) {
                Check(o.Apply(id,91,true,r)&&r.Volume==91&&r.Mute,"initial write");
                Check(o.Apply(id,91,true,r)&&r.Writes==1,"identical write suppressed");
                Check(o.Observe(id,new LiveVoiceValue(77,false),r)&&!o.IsExternal(id),"stale dispatch harmless");
                r.Volume=111;
                Check(o.Observe(id,new LiveVoiceValue(111,true),r)&&o.IsExternal(id,true,false)&&!o.IsExternal(id,false,true),"external change field isolation");
                Check(o.Restore(id,r,false,true)&&r.Volume==111&&!r.Mute,"only mute restored");
                Check(!o.Apply(id,90,true,r)&&r.Mute&&r.Volume==111,"independent mutable field while volume held");
                Check(o.ReleaseExternal(id,true,false)&&o.Apply(id,93,null,r),"explicitly resume");
                r.Offline=true; Check(!o.Restore(id,r)&&o.PendingIds.Length==1,"disconnect leaves recovery intent");
            }
            r.Offline=false;
            using(var o=new LiveOwnership(dir,"1")) {
                Check(o.Recover(new[]{"888"},r)&&r.Volume==93&&r.Mute,"unreachable user deferred");
                Check(o.Recover(new[]{id},r)&&r.Volume==111&&!r.Mute&&o.PendingIds.Length==0,"restart recovery");
                r.Race=true;
                Check(!o.Apply(id,95,null,r)&&r.Volume==123&&o.IsExternal(id,true,false),"last-moment comparative read");
            }
            using(var o=new LiveOwnership(dir,"1")) {
                Check(o.IsExternal(id,true,false)&&o.ReleaseExternal(id,true,false),"external hold persists through restart");
                r.FailBeforeSet=true;
                try{o.Apply(id,81,null,r);}catch(InvalidOperationException){}
            }
            r.FailBeforeSet=false;
            using(var o=new LiveOwnership(dir,"1")) {
                Check(o.MarkExternal("83",true,false) && o.IsExternal("83",true,false) && !o.IsExternal("83",false,true),"track manual edit ahead of first write");
                Check(o.ReleaseExternal("83",true,false),"release passive external hold");
                Check(o.Recover(new[]{id},r)&&r.Volume==123&&!o.Owns(id),"crash before first mutation");
                Check(o.Apply(id,100,null,r),"first acknowledged change");
                r.FailBeforeSet=true;
                try{o.Apply(id,96,null,r);}catch(InvalidOperationException){}
            }
            r.FailBeforeSet=false;
            using(var o=new LiveOwnership(dir,"1")) {
                Check(o.Recover(new[]{id},r)&&r.Volume==123,"crash before successive mutation");
                r.FailAfterSet=true;
                try{o.Apply(id,91,true,r);}catch(InvalidOperationException){}
            }
            r.FailAfterSet=false;
            using(var unrelated=new LiveOwnership(dir,"2")) Check(unrelated.PendingIds.Length==0,"account isolation");
            using(var o=new LiveOwnership(dir,"1")) {
                Check(o.Recover(new[]{id},r)&&r.Volume==123&&!r.Mute,"crash after remote mutation");
                Check(o.Apply(id,87,true,r),"acquire both");
                r.LoseAck=true;Check(!o.Restore(id,r,true,false)&&o.Owns(id),"rollback acknowledgement lost");
            }
            r.LoseAck=r.Offline=false;
            using(var o=new LiveOwnership(dir,"1")) {
                Check(o.Recover(new[]{id},r)&&r.Volume==123&&!r.Mute&&!o.Owns(id),"partial rollback recovery");
                using(var duplicate=new LiveOwnership(dir,"1")) Check(!duplicate.Apply(id,66,null,r),"duplicate writer excluded");
                Check(o.Apply(id,123,null,r),"unchanged manual preference");
                r.Volume=119;Check(!o.Apply(id,123,null,r)&&r.Volume==119,"do not fight equivalent initial setting");
            }
            File.WriteAllText(Path.Combine(dir,"discord-ownership-7.json"),"bad");
            using(var corrupt=new LiveOwnership(dir,"7")) Check(!corrupt.Apply(id,30,null,r)&&corrupt.Notice.Length>0,"corrupt journal fails closed");
        }
        public static int Main()
        {
            string dir=Path.Combine(Path.GetTempPath(),"VoiceDock-level-tests-"+Guid.NewGuid().ToString("N"));
            try { Levels(); LongRun(); Ownership(dir); Console.WriteLine("live-level-ownership checks={0} passed",checks); return 0; }
            catch (Exception e) { Console.Error.WriteLine(e); return 1; }
            finally { if (Directory.Exists(dir)) { foreach (var f in Directory.GetFiles(dir)) File.Delete(f); Directory.Delete(dir); } }
        }
    }
}
