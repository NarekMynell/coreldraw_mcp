using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Runtime;
using System.Text;
using System.Threading;
using CorelMcp.Json;
using CorelMcp.Mcp;

namespace CorelMcp.Host
{
    /// <summary>
    /// The protocol over standard input and output, a JSON message a line. Tools run one at a time, in the order they
    /// were called; everything else is answered at once, a ping during a long call too. A call the client takes back
    /// is dropped from the queue, or stopped if it is code or the look through a file; a call held up by a dialog only a
    /// person can answer is answered with what the dialog says.
    /// </summary>
    internal sealed class StdioServer
    {
        /// <summary>So much may be left over in memory after a call; more is cleared.</summary>
        private const long MostLeft = 128L << 20;

        private readonly McpProtocol _protocol;
        private readonly DialogWatch _dialogs;
        private readonly TextReader _input;
        private readonly TextWriter _output;
        private readonly BlockingCollection<JsonRpcRequest> _calls = new BlockingCollection<JsonRpcRequest>();
        private readonly HashSet<string> _takenBack = new HashSet<string>(StringComparer.Ordinal);
        private string _current;

        public StdioServer(McpProtocol protocol, DialogWatch dialogs, Stream input, Stream output)
        {
            _protocol = protocol;
            _dialogs = dialogs;
            var utf8 = new UTF8Encoding(false);
            _input = new StreamReader(input, utf8);
            _output = new StreamWriter(output, utf8) { AutoFlush = true, NewLine = "\n" };
        }

        /// <summary>Serve until the client closes the input; the calls under way have ended then, or been stopped.</summary>
        public void Run()
        {
            var worker = new Thread(Work) { IsBackground = true, Name = "CorelMcp.Calls" };
            worker.Start();
            string line;
            while ((line = _input.ReadLine()) != null)
            {
                if (line.Trim().Length == 0) continue;
                try { Receive(line); }
                catch (Exception ex) { Log.Error("Could not take a message", ex); }
            }
            _calls.CompleteAdding();
            ScriptRunner.Cancel(atTheEnd: true);
            Looking.TakeBack();
            worker.Join(TimeSpan.FromSeconds(2));
            Looking.Begin(); // whatever this process does after its server is a call of its own
        }

        private void Receive(string line)
        {
            JsonRpcRequest request;
            try
            {
                request = JsonRpcRequest.FromJson(JsonValue.Parse(line));
            }
            catch (JsonParseException ex)
            {
                Send(JsonRpcResponse.Fail(JsonValue.Null, new JsonRpcError(JsonRpcErrors.ParseError, ex.Message)));
                return;
            }
            if (request != null && request.Method == null) return; // an answer: this server asks nothing
            if (request != null && request.Method == "tools/call" && !request.IsNotification)
            {
                _calls.Add(request);
                return;
            }
            if (request != null && request.Method == "notifications/cancelled") TakeBack(request.Params);
            var response = _protocol.Handle(request);
            if (response != null) Send(response);
        }

        private void TakeBack(JsonValue parameters)
        {
            var id = parameters == null ? null : parameters["requestId"];
            if (id == null) return;
            var key = id.ToString();
            lock (_takenBack)
            {
                _takenBack.Add(key);
                if (key != _current) return;
                ScriptRunner.Cancel();
                Looking.TakeBack();
            }
        }

        private void Work()
        {
            foreach (var request in _calls.GetConsumingEnumerable())
            {
                var key = request.Id.ToString();
                lock (_takenBack)
                {
                    if (_takenBack.Remove(key)) continue;
                    _current = key;
                    Looking.Begin();
                }
                JsonRpcResponse response;
                try { response = _dialogs.Answer(_protocol, request); }
                catch (Exception ex)
                {
                    Log.Error("A call failed outside its tool", ex);
                    response = JsonRpcResponse.Fail(request.Id, new JsonRpcError(JsonRpcErrors.InternalError, ex.Message));
                }
                bool isWaitedFor;
                lock (_takenBack)
                {
                    _current = null;
                    isWaitedFor = !_takenBack.Remove(key);
                }
                if (isWaitedFor) Send(response);
                // What a look through a large file leaves over isn't held until the next call, which may come in an hour.
                if (GC.GetTotalMemory(false) <= MostLeft) continue;
                GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
                GC.Collect();
            }
        }

        private void Send(JsonRpcResponse response)
        {
            var line = response.ToJson().ToString(JsonFormatting.Compact);
            lock (_output)
            {
                try { _output.WriteLine(line); }
                catch (IOException) { Log.Warn("The client is gone: an answer was not sent."); }
            }
        }
    }
}
