using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace VoiceDock
{
    internal sealed class ObsMicControl : IDisposable
    {
        readonly CancellationTokenSource stopping = new CancellationTokenSource();
        readonly Func<bool> speaking;
        readonly Func<double> target;
        readonly Task worker;
        internal volatile string Status = "OBS に接続中";

        internal ObsMicControl(ObsMicSettings config, Func<bool> speaking, Func<double> target)
        {
            this.speaking = speaking;
            this.target = target;
            worker = Task.Run(() => Run(config, stopping.Token));
        }

        async Task Run(ObsMicSettings config, CancellationToken stop)
        {
            while (!stop.IsCancellationRequested)
            {
                try
                {
                    using (var obs = new ObsMicConnection(stop))
                    {
                        await obs.Open(config);
                        await Level(obs, config, stop);
                    }
                }
                catch (Exception ex)
                {
                    if (stop.IsCancellationRequested) return;
                    Status = ex is InvalidDataException ? "OBS 入力名を確認してください" : "OBS のポートとパスワードを確認してください。再接続中";
                }
                await Task.Delay(3000, stop);
            }
        }

        async Task Level(ObsMicConnection obs, ObsMicSettings config, CancellationToken stop)
        {
            var mic = new { inputName = config.Microphone };
            var discord = new { inputName = config.Discord };
            var window = new ObsMicLevel();
            var clock = Stopwatch.StartNew();
            long lastSpeech = -3000;
            while (!stop.IsCancellationRequested)
            {
                var rms = await obs.Meter(config);
                if (clock.ElapsedMilliseconds - lastSpeech > 2000) window.Reset();
                if (!rms.HasValue || !speaking())
                {
                    Status = rms.HasValue ? "通話での自分の発話を待機中" : "OBS でマイクと通話音声の入力を確認してください";
                    if (!rms.HasValue) window.Reset();
                    continue;
                }
                if (rms.Value <= 0.001) continue;
                lastSpeech = clock.ElapsedMilliseconds;
                Status = "配信マイクを測定中";
                var measured = window.Observe(rms.Value);
                if (!measured.HasValue) continue;

                if (RpcJson.IsTrue(await obs.Request("GetInputMute", mic), "inputMuted") ||
                    RpcJson.IsTrue(await obs.Request("GetInputMute", discord), "inputMuted")) continue;
                double current = await Fader(obs, config.Microphone);
                double reference = await Fader(obs, config.Discord);
                double next = ObsMicLevel.Next(current, measured.Value, target(), reference);
                if (next != current && speaking() && !stop.IsCancellationRequested)
                    await obs.Request("SetInputVolume", new { inputName = config.Microphone, inputVolumeDb = next });
            }
        }

        static async Task<double> Fader(ObsMicConnection obs, string name)
        {
            var result = await obs.Request("GetInputVolume", new { inputName = name });
            object db = RpcJson.Get(result, "inputVolumeDb");
            if (db == null) throw new InvalidDataException("OBS volume missing");
            return Convert.ToDouble(db);
        }

        public void Dispose()
        {
            stopping.Cancel();
            try { worker.GetAwaiter().GetResult(); }
            catch (OperationCanceledException) { }
            stopping.Dispose();
        }
    }
}
