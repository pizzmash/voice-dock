using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace VoiceDock
{
    // One reader and one outstanding request per connection. Meter events that arrive
    // during a request are discarded so a new window starts with fresh observations.
    internal sealed class ObsMicConnection : IDisposable
    {
        readonly ClientWebSocket socket = new ClientWebSocket();
        readonly System.Web.Script.Serialization.JavaScriptSerializer json = RpcJson.Serializer();
        readonly byte[] buffer = new byte[8192];
        readonly CancellationToken stop;

        internal ObsMicConnection(CancellationToken stop) { this.stop = stop; }

        static string Hash(string value)
        {
            using (var sha = SHA256.Create())
                return Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(value)));
        }

        internal async Task Open(ObsMicSettings config)
        {
            using (var timeout = Deadline())
            {
                await socket.ConnectAsync(new Uri("ws://127.0.0.1:" + config.Port), timeout.Token);
                var hello = await Receive(timeout.Token);
                var data = Data(hello, 0);
                var identify = new Dictionary<string,object> { {"rpcVersion", 1}, {"eventSubscriptions", 1 << 16} };
                var auth = RpcJson.Get(data, "authentication");
                if (auth != null)
                    identify["authentication"] = Hash(Hash(config.Password() + RpcJson.Str(auth, "salt")) + RpcJson.Str(auth, "challenge"));
                await Send(1, identify, timeout.Token);
                Data(await Receive(timeout.Token), 2);
            }
        }

        CancellationTokenSource Deadline()
        {
            var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop);
            timeout.CancelAfter(5000);
            return timeout;
        }

        static object Data(object envelope, int expected)
        {
            if (!Object.Equals(RpcJson.Get(envelope, "op"), expected)) throw new IOException("OBS opcode");
            return RpcJson.Get(envelope, "d");
        }

        Task Send(int op, object data, CancellationToken token)
        {
            var bytes = Encoding.UTF8.GetBytes(json.Serialize(new { op = op, d = data }));
            return socket.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, token);
        }

        async Task<object> Receive(CancellationToken token)
        {
            using (var message = new MemoryStream())
            {
                WebSocketReceiveResult result;
                do
                {
                    result = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), token);
                    if (result.MessageType != WebSocketMessageType.Text || message.Length + result.Count > 1048576)
                        throw new IOException("OBS connection closed or invalid message");
                    message.Write(buffer, 0, result.Count);
                } while (!result.EndOfMessage);
                return json.DeserializeObject(Encoding.UTF8.GetString(message.GetBuffer(), 0, (int)message.Length));
            }
        }

        internal async Task<object> Request(string type, object args)
        {
            string id = Guid.NewGuid().ToString("N");
            using (var timeout = Deadline())
            {
                await Send(6, new { requestType = type, requestId = id, requestData = args }, timeout.Token);
                while (true)
                {
                    var reply = await Receive(timeout.Token);
                    if (Object.Equals(RpcJson.Get(reply, "op"), 5)) continue;
                    var data = Data(reply, 7);
                    if (RpcJson.Str(data, "requestId") != id || !RpcJson.IsTrue(RpcJson.Get(data, "requestStatus"), "result"))
                        throw new InvalidDataException("OBS input request failed");
                    return RpcJson.Get(data, "responseData");
                }
            }
        }

        async Task<IList> MeterInputs(CancellationToken token)
        {
            var data = Data(await Receive(token), 5);
            if (RpcJson.Str(data, "eventType") != "InputVolumeMeters") return null;
            return RpcJson.Get(RpcJson.Get(data, "eventData"), "inputs") as IList;
        }

        internal static async Task<List<string>> ListMixerInputs(ObsMicSettings config)
        {
            using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5)))
            using (var obs = new ObsMicConnection(timeout.Token))
            {
                await obs.Open(config);
                IList inputs;
                do { inputs = await obs.MeterInputs(timeout.Token); } while (inputs == null);
                var names = new List<string>();
                foreach (object input in inputs)
                {
                    string name = RpcJson.Str(input, "inputName");
                    if (!String.IsNullOrWhiteSpace(name) && !names.Contains(name)) names.Add(name);
                }
                return names;
            }
        }

        internal async Task<double?> Meter(ObsMicSettings config)
        {
            IList inputs;
            using (var timeout = Deadline()) inputs = await MeterInputs(timeout.Token);
            double? mic = null;
            if (inputs != null) foreach (object input in inputs)
            {
                string name = RpcJson.Str(input, "inputName");
                if (name != config.Microphone) continue;
                mic = 0;
                var channels = RpcJson.Get(input, "inputLevelsMul") as IList;
                if (channels != null) foreach (IList channel in channels)
                    if (channel.Count > 0) mic = Math.Max(mic.Value, Convert.ToDouble(channel[0]));
            }
            return mic;
        }

        public void Dispose() { socket.Dispose(); }
    }
}
