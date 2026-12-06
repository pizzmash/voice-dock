using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;

namespace VoiceDock
{
    static class RecordFixture
    {
        // Two synthetic speakers exercise the actual overlay.
        static int Main(string[] args)
        {
            using (var server = new Obs(0, args[0])) {
                if (String.IsNullOrEmpty(server.BaseUrl)) return 1;
                Console.WriteLine(server.BaseUrl);
                var done = new ManualResetEvent(false);
                new Thread(delegate() { Console.ReadLine(); done.Set(); }) { IsBackground=true }.Start();
                var clock=Stopwatch.StartNew(); long next=0;
                do {
                    bool single=(clock.ElapsedMilliseconds/1800)%2==0;
                    server.OverlayOptions=single?"layout=column&color=%23ee4422&size=60&animation=none":"layout=row&color=%2322dd66&size=60&animation=none";
                    server.Publish("[{\"id\":\"42\",\"name\":\"A\",\"speaking\":true},{\"id\":\"43\",\"name\":\"B\",\"speaking\":"+(!single?"true":"false")+"}]");
                    next+=1800;
                    if (next<clock.ElapsedMilliseconds) next=clock.ElapsedMilliseconds;
                } while(!done.WaitOne((int)Math.Max(0,next-clock.ElapsedMilliseconds)));
            }
            return 0;
        }
    }
}
