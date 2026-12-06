using System;
using System.Collections.Generic;
using System.Threading;
using System.IO;

namespace VoiceDock
{
    static class Fixture
    {
        static void Require(bool ok, string message) { if (!ok) throw new Exception(message); }
        static int TestStartup(string dir)
        {
            Directory.CreateDirectory(dir);
            string path=Path.Combine(dir,"obs-source.key");
            File.WriteAllText(path,"partial-key");
            string recovered;
            using(var a=new Obs(0,dir))
            {
                Require(a.BaseUrl.Length>0 && a.Notice.Length>0,"Corrupt key recovery");
                recovered=new Uri(a.BaseUrl).AbsolutePath;
                Require(recovered.Length==65 && File.ReadAllText(path)==recovered.Substring(1),"Persisted new key");
                int occupied=new Uri(a.BaseUrl).Port;
                using(var b=new Obs(occupied,dir))
                {
                    Require(b.BaseUrl.Length>0 && new Uri(b.BaseUrl).Port!=occupied,"Port conflict fallback");
                    Require(new Uri(b.BaseUrl).AbsolutePath==recovered && b.Notice.Length>0,"Retain key on fallback");
                }
            }
            using(var again=new Obs(0,dir))
                Require(new Uri(again.BaseUrl).AbsolutePath==recovered && again.Notice=="","Restart retains key");
            string badDir=Path.Combine(dir,"not-a-directory");File.WriteAllText(badDir,"");
            using(var localOnly=new Obs(0,badDir))
            {
                Require(localOnly.BaseUrl=="" && localOnly.Notice.Length>0,"OBS unavailable state");
                localOnly.Publish("[]");
            }
            Console.WriteLine("OK: key recovery, stable restart, occupied port fallback and failed OBS initialization");
            return 0;
        }
        static int Main(string[] args)
        {
            if (args.Length > 1 && args[1] == "--startup") return TestStartup(args[0]);
            using (var obs = new Obs(0, args[0]))
            {
                Console.WriteLine(obs.BaseUrl);
                const string people = "[{\"id\":\"a\",\"name\":\"Alice\",\"avatar\":\"data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+j0l8AAAAASUVORK5CYII=\",\"speaking\":true},{\"id\":\"b\",\"name\":\"Bob\",\"avatar\":\"https://invalid.example/test.png\",\"speaking\":false}]";
                obs.Publish(people);
                string line;
                while((line=Console.ReadLine())!=null && line!=""){
                    if(line.StartsWith("style "))obs.OverlayOptions=line.Substring(6);
                    if(line=="leave")obs.Publish("[]");
                    if(line=="join")obs.Publish(people);
                }
            }
            return 0;
        }
    }
}
