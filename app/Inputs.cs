using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace VoiceDock
{
    // One coherent 20 ms tick; silent members remain on the roster with zero samples.
    // Streams must be mono 48 kHz, normalized finite PCM. IDs survive a reconnect.
    internal interface IVoiceInput : IDisposable
    {
        string Status { get; }
        IList<PcmFrame> Read(long tick);
    }
    internal sealed class DemoInput : IVoiceInput
    {
        static readonly string[] Names = {"Alpha","Bravo","Charlie"};
        static readonly double[] Pitch = {175,123,217}, Level = {0.045,0.36,0.13};
        readonly List<PcmFrame> roster = new List<PcmFrame>();
        public DemoInput()
        {
            for (int i=0;i<3;i++) roster.Add(new PcmFrame {Id="demo-"+(i+1),Name=Names[i],Avatar=DemoPortraits.Make(i),Samples=new float[PcmFrame.SamplesPerBlock]});
        }
        public string Status { get { return "デモモード"; } }
        public IList<PcmFrame> Read(long tick)
        {
            for (int j=0;j<roster.Count;j++)
            {
                var f=roster[j];
                double seconds=tick*0.02;
                var pos=(seconds + j*5.2) % 16;
                f.Speaking=pos < 5.6;
                for (int i=0;i<f.Samples.Length;i++)
                {
                    double t=seconds+i/48000.0, phase=2*Math.PI*Pitch[j]*t;
                    double envelope=f.Speaking ? Math.Min(1,Math.Min(pos,5.6-pos)*16) * (0.7+0.3*Math.Sin(t*19)) : 0;
                    f.Samples[i]=(float)(Level[j]*envelope*(Math.Sin(phase)+0.25*Math.Sin(2*phase)));
                }
            }
            return roster;
        }
        public void Dispose() {}
    }

}
