using System;
using System.Collections.Generic;

namespace VoiceDock
{
    internal sealed class LiveLevelDecision { public string Id; public int Volume; }
    internal sealed class LiveLevelView
    {
        public double EstimateDb = Double.NaN, Confidence;
        public long LastMeasuredMs = -1;
        public int CorrectionPoints;
        public string Status = "発話待ち";
        public LiveLevelView Copy() { return (LiveLevelView)MemberwiseClone(); }
    }

    // Call from a single worker. All timestamps are monotonic milliseconds on the same clock.
    // The samples are the post-Discord MIX. Only retain a scalar per delayed frame.
    internal sealed class LiveLevelEngine
    {
        const int StartGuard = 360, EndGuard = 320, WindowFrames = 40, SettleMs = 800;
        const int MaxMove = 40;
        sealed class Frame { public long Ms; public double Db; }
        sealed class State
        {
            public readonly LiveLevelView View = new LiveLevelView();
            public readonly List<double> Window = new List<double>(WindowFrames);
            public int Base = -1, Actual = -1, Windows, Proposed = -1, QuietBound = -1, LoudBound = 201;
            public long SettledAfter, LastProposal = -10000, LastSample = -1, BracketTime;
            public double LastTarget = Double.NaN, BracketDb = Double.NaN;
            public void NewEvidence() { Window.Clear(); Windows = 0; View.Confidence = 0; }
        }
        readonly Dictionary<string,State> users = new Dictionary<string,State>();
        readonly Queue<Frame> tail = new Queue<Frame>();
        string solo;
        bool overlap, dirty;
        long changed = -1, entered = -1, previous = -1, unsafeUntil = -1;
        public void Reset() { users.Clear(); tail.Clear(); solo = null; overlap = dirty = false; changed = entered = previous = unsafeUntil = -1; }
        public void ResetUser(string id)
        {
            if (id == null) return;
            users.Remove(id);
            if (solo == id) tail.Clear();
        }

        public void SetSpeakers(long eventMs, IEnumerable<string> ids, bool contaminated)
        {
            string one = null;
            bool several = false;
            if (ids != null)
                foreach (var id in ids) {
                    if (String.IsNullOrEmpty(id)) continue;
                    if (one != null && id != one) { several = true; break; }
                    one = id;
                }
            if (several) one = null;
            if (eventMs == changed && one == solo && several == overlap && contaminated == dirty) return;
            if (eventMs < changed) return; // an older RPC snapshot
            // Discard the tail without charging it to either speaker, including hidden
            // A -> B -> A transitions between two snapshots (the event timestamp changes).
            tail.Clear();
            // Frames already admitted beyond both speech guards belong to that user.
            // Keep them across short turns. Never carry the undecided tail across a switch.
            if (contaminated) foreach (var state in users.Values) state.Window.Clear();
            changed = eventMs; entered = Math.Max(previous,eventMs);
            solo = one; overlap = several; dirty = contaminated;
        }

        public LiveLevelView View(string id)
        {
            State state;
            var view = id != null && users.TryGetValue(id, out state) ? state.View.Copy() : new LiveLevelView();
            if (dirty || previous < unsafeUntil) view.Status = "共有・混入の可能性 / 保留";
            else if (overlap) view.Status = "同時発話 / 保留";
            else if (solo != id) view.Status = "発話待ち";
            return view;
        }

        public LiveLevelDecision Measure(long frameMs, float[] mono, Func<string,ChannelSettings> settings, Func<string,double> currentVolume)
        {
            if (frameMs <= previous || frameMs < 0) return null;
            bool discontinuity = previous >= 0 && frameMs - previous > 65;
            previous = frameMs;
            if (discontinuity) {
                tail.Clear();
                foreach (var state in users.Values) state.Window.Clear();
                unsafeUntil = Math.Max(unsafeUntil, frameMs + StartGuard);
            }
            // Expected format: 20 ms of mono 48 kHz. Invalid/broken capture cannot count as observations.
            if (mono == null || mono.Length != 960) { tail.Clear(); return null; }
            double energy = 0, peak = 0; int crossings = 0;
            for (int i=0; i<mono.Length; i++) {
                double x = mono[i];
                if (Double.IsNaN(x) || Double.IsInfinity(x)) { tail.Clear(); return null; }
                peak = Math.Max(peak, Math.Abs(x)); energy += x*x;
                if (i>0 && (mono[i-1]<0) != (x<0)) crossings++;
            }
            double rms = Math.Sqrt(energy / mono.Length), db = 20*Math.Log10(Math.Max(rms, 1e-9));
            if (dirty || (solo == null && !overlap && db > -47 && frameMs > entered + EndGuard))
                unsafeUntil = Math.Max(unsafeUntil, frameMs + 1300);
            if (solo == null || dirty) return null;
            State st;
            if (!users.TryGetValue(solo, out st)) users.Add(solo, st = new State());
            var v = st.View;
            var cfg = settings(solo);
            if (cfg == null) { tail.Clear(); return null; }
            double raw = currentVolume(solo);
            int actual = raw >= 0 && raw <= 200 ? (int)Math.Round(raw) : -1;
            if (st.Actual != actual) {
                if (st.Base < 0) st.Base = actual;
                st.Actual = actual; st.NewEvidence(); tail.Clear(); st.SettledAfter = frameMs + SettleMs;
                st.Proposed = -1;
                v.CorrectionPoints = actual >= 0 && st.Base >= 0 ? actual - st.Base : 0;
            }
            if (actual == 0) { v.Status = "ミュート・音量ゼロ / 保留"; tail.Clear(); return null; }
            if (frameMs < Math.Max(unsafeUntil, Math.Max(entered + StartGuard, st.SettledAfter))) {
                v.Status = "切替・安定待ち"; return null;
            }
            // Do not allow clipping, impulses, high-frequency broadband noise or silence
            // to steer the loop. A soundboard mixed with normal speech can still look like speech.
            if (db >= -3 || peak >= 0.985) {
                unsafeUntil = frameMs + 900; tail.Clear(); st.Window.Clear(); v.Status = "突発音・ノイズ / 保留"; return null;
            }
            // A consonant can exceed the crest or crossing limit for a single
            // frame. Keep its place in the end guard without counting its level.
            bool voiced = db >= -55 && crossings >= 2 && crossings <= 190 && peak/rms >= 1.18 && peak/rms <= 7;
            tail.Enqueue(new Frame { Ms = frameMs, Db = voiced ? db : Double.NaN });
            if (tail.Peek().Ms > frameMs - EndGuard) { v.Status = "終了端の確認中"; return null; }
            var candidate = tail.Dequeue();
            if (Double.IsNaN(candidate.Db)) { v.Status = "無音・ノイズ / 保留"; return null; }
            if (st.LastSample >= 0 && candidate.Ms - st.LastSample > 30000) st.NewEvidence();
            st.LastSample = candidate.Ms;
            st.Window.Add(candidate.Db);
            if (st.Window.Count < WindowFrames) { v.Status = "単独発話を測定中"; return null; }
            st.Window.Sort();
            double median = (st.Window[19] + st.Window[20])*0.5;
            double spread = st.Window[34] - st.Window[5];
            st.Window.Clear();
            if (spread < 0.5 || spread > 20) { v.Status = "定常音・変動過大 / 保留"; return null; }
            st.Windows++;
            if (st.Windows == 1 || Double.IsNaN(v.EstimateDb)) v.EstimateDb = median;
            else v.EstimateDb += 0.5 * Math.Max(-4, Math.Min(4, median - v.EstimateDb));
            v.Confidence = Math.Min(1, st.Windows / 3.0);
            v.LastMeasuredMs = candidate.Ms;
            v.Status = v.Confidence < 1 ? "単独発話 / サンプル収集中" : "単独発話 / 推定";
            if (actual < 0) { v.Status = "音量設定の取得待ち / 測定のみ"; return null; }
            if (!cfg.Auto || v.Confidence < 1 || frameMs - st.LastProposal < 2600) return null;
            double target = Math.Max(-52, Math.Min(-7, cfg.TargetDb + cfg.ManualDb));
            bool staleBracket = frameMs - st.BracketTime > 120000 && Math.Abs(v.EstimateDb - st.BracketDb) > 5;
            if (Double.IsNaN(st.LastTarget) || Math.Abs(target - st.LastTarget) > 0.01 || staleBracket) {
                st.QuietBound = -1; st.LoudBound = 201; st.LastTarget = target;
            }
            double error = target - v.EstimateDb;
            if (Math.Abs(error) < 1.8) return null;
            // Bounded feedback in slider points. No conversion from slider increments to dB.
            // Opposite-side observations bracket steep/quantized curves. Fresh evidence
            // after each acknowledged change prevents integrating the same error twice.
            int step = Math.Abs(error) > 5 ? 4 : 2;
            int desired;
            if (error > 0) {
                if (actual >= st.LoudBound) st.LoudBound = 201;
                st.QuietBound = actual;
                desired = Math.Min(actual + step, actual + (st.LoudBound - actual)/2);
            } else {
                if (actual <= st.QuietBound) st.QuietBound = -1;
                st.LoudBound = actual;
                desired = Math.Max(actual - step, actual - (actual - st.QuietBound)/2);
            }
            desired = Math.Max(Math.Max(1, st.Base-MaxMove), Math.Min(Math.Min(200, st.Base+MaxMove), desired));
            if (desired == actual || (desired == st.Proposed && frameMs - st.LastProposal < 10000)) return null;
            st.LastProposal = frameMs; st.Proposed = desired;
            st.BracketTime = frameMs; st.BracketDb = v.EstimateDb;
            return new LiveLevelDecision { Id = solo, Volume = desired };
        }
    }
}
