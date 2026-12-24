using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Threading;
using CorelMcp.Corel;
using CorelMcp.Host;
using CorelMcp.Json;
using CorelMcp.Mcp;
using CorelMcp.Tools;
using Xunit;

namespace CorelMcpHost.Tests
{
    [Collection("corel thread")] // the notes are one list for the whole process
    public sealed class StdioServerTests : IDisposable
    {
        private readonly AnonymousPipeServerStream _toServer = new AnonymousPipeServerStream(PipeDirection.Out);
        private readonly AnonymousPipeServerStream _fromServer = new AnonymousPipeServerStream(PipeDirection.In);
        private readonly StreamWriter _ask;
        private readonly StreamReader _answers;
        private readonly Thread _server;
        private readonly ManualResetEventSlim _go = new ManualResetEventSlim(), _waits = new ManualResetEventSlim();
        private readonly List<string> _ran = new List<string>();

        public StdioServerTests(CorelThread thread)
        {
            thread.Use(new FakeCorel());
            Notes.Take();
            var registry = new ToolRegistry();
            registry.Define("wait", "Waits for the test.", null, args => { _waits.Set(); _go.Wait(10000); return Ran("wait"); });
            registry.Define("quick", "Answers at once.", Schema.Object(new JsonObject { ["say"] = Schema.Str("What.") }),
                args => Ran(ToolArgs.String(args, "say", "quick")));
            registry.Define("refuse", "Refuses.", null, args => { throw new ToolArgumentException("not \"so\""); });
            registry.Define("note", "Leaves a note.", null, args => { Notes.Add("something happened"); return Ran("note"); });
            registry.Define("measure", "Tells numbers as CorelDRAW gives them.", null, args => new JsonObject
            {
                ["x"] = 22.535590277777779, ["sum"] = 0.1 + 0.2, ["none"] = -1e-9, ["whole"] = 50.0, ["large"] = 12345678901.25,
                ["each"] = new JsonArray { 1.0000000001, 7 }
            });
            registry.Define("look", "Looks through a file without an end.", null, args =>
            {
                Ran("look");
                var since = System.Diagnostics.Stopwatch.StartNew();
                for (var looking = Looking.ForThisCall(); since.Elapsed.TotalSeconds < 10; ) looking.GoOn();
                return Ran("nobody took it back");
            });
            registry.Define("code", "Runs code.", Schema.Required(("code", Schema.Str("C#."))),
                args => ScriptRunner.Run(ToolArgs.String(args, "code"), TimeSpan.FromSeconds(30)));
            var protocol = new McpProtocol(registry) { CompactResults = true, Instructions = "How to." };
            var watch = new DialogWatch(new CorelConnection(new HostSettings()), new HostSettings());
            var server = new StdioServer(protocol, watch,
                new AnonymousPipeClientStream(PipeDirection.In, _toServer.ClientSafePipeHandle),
                new AnonymousPipeClientStream(PipeDirection.Out, _fromServer.ClientSafePipeHandle));
            _server = new Thread(server.Run) { IsBackground = true };
            _server.Start();
            _ask = new StreamWriter(_toServer, new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" };
            _answers = new StreamReader(_fromServer, new UTF8Encoding(false));
        }

        private JsonValue Ran(string what)
        {
            lock (_ran) _ran.Add(what);
            return new JsonObject { ["ran"] = what };
        }

        private void Ask(string line) { _ask.WriteLine(line); }

        private void Call(int id, string tool, string arguments = "{}")
        {
            Ask("{\"jsonrpc\":\"2.0\",\"id\":" + id + ",\"method\":\"tools/call\",\"params\":{\"name\":\"" + tool +
                "\",\"arguments\":" + arguments + "}}");
        }

        private JsonValue Next() { return JsonValue.Parse(_answers.ReadLine()); }

        [Fact]
        public void It_says_how_to_use_it_as_a_client_connects()
        {
            Ask("{\"jsonrpc\":\"2.0\",\"id\":\"a\",\"method\":\"initialize\",\"params\":{\"protocolVersion\":\"2025-06-18\"}}");
            var answer = Next();
            Assert.Equal("a", answer["id"].AsString());
            Assert.Equal("How to.", answer["result"]["instructions"].AsString());
        }

        [Fact]
        public void A_ping_is_answered_while_a_call_runs_and_calls_keep_their_order()
        {
            Call(1, "wait");
            Call(2, "quick", "{\"say\":\"Բարև\"}");
            Ask("{\"jsonrpc\":\"2.0\",\"id\":3,\"method\":\"ping\"}");
            Assert.Equal(3, Next()["id"].Value<int>());
            _go.Set();
            Assert.Equal(1, Next()["id"].Value<int>());
            var second = Next();
            Assert.Equal(2, second["id"].Value<int>());
            Assert.Equal("{\"ran\":\"Բարև\"}", second["result"]["content"][0]["text"].AsString());
        }

        [Fact]
        public void Numbers_come_as_short_as_they_are_exact_enough()
        {
            Call(1, "code", "{\"code\":\"new { x = 572.4039999999999, width = 50.0, none = -0.00000001 }\"}");
            Assert.Contains("{\"x\":572.404,\"width\":50,\"none\":0}", Next()["result"]["content"][0]["text"].AsString());
            Call(2, "measure");
            Assert.Equal("{\"x\":22.53559,\"sum\":0.3,\"none\":0,\"whole\":50,\"large\":12345678901.25,\"each\":[1,7]}",
                Next()["result"]["content"][0]["text"].AsString());
        }

        [Fact]
        public void A_call_taken_back_is_neither_run_nor_answered()
        {
            Call(1, "wait");
            Call(2, "quick");
            Call(3, "quick", "{\"say\":\"third\"}");
            Assert.True(_waits.Wait(10000));
            Ask("{\"jsonrpc\":\"2.0\",\"method\":\"notifications/cancelled\",\"params\":{\"requestId\":2}}");
            Ask("{\"jsonrpc\":\"2.0\",\"method\":\"notifications/cancelled\",\"params\":{\"requestId\":1}}");
            Ask("{\"jsonrpc\":\"2.0\",\"id\":4,\"method\":\"ping\"}");
            Assert.Equal(4, Next()["id"].Value<int>());
            _go.Set();
            Assert.Equal(3, Next()["id"].Value<int>());
            lock (_ran) Assert.Equal(new[] { "wait", "third" }, _ran);
        }

        [Fact]
        public void A_refusal_is_plain_words_and_a_note_goes_once()
        {
            Call(1, "refuse");
            var refused = Next()["result"];
            Assert.True(refused["isError"].Value<bool>());
            Assert.Equal("not \"so\"", refused["content"][0]["text"].AsString());
            Call(2, "note");
            Call(3, "quick");
            Assert.Equal("(something happened)", Next()["result"]["content"][1]["text"].AsString());
            Assert.Equal(1, Next()["result"]["content"].Count);
        }

        [Fact]
        public void What_is_no_message_is_answered_as_the_protocol_says()
        {
            Ask("not json");
            Assert.Equal(-32700, Next()["error"]["code"].Value<int>());
            Ask("");
            Ask("{\"jsonrpc\":\"2.0\",\"id\":5,\"result\":{}}"); // an answer to nothing we asked
            Ask("{\"jsonrpc\":\"2.0\",\"id\":6,\"method\":\"no/such\"}");
            var answer = Next();
            Assert.Equal(6, answer["id"].Value<int>());
            Assert.Equal(-32601, answer["error"]["code"].Value<int>());
        }

        [Fact]
        public void Code_that_runs_as_its_input_ends_is_stopped_in_time()
        {
            Call(1, "code", "{\"code\":\"1\"}"); // the compiler is warm
            Next();
            Call(2, "code", "{\"code\":\"app.Visible = true; System.Threading.Thread.Sleep(20000);\"}");
            Assert.True(SpinWait.SpinUntil(() => CorelBridge.Application.Visible, 10000)); // it has begun
            var watch = System.Diagnostics.Stopwatch.StartNew();
            _ask.Dispose();
            Assert.True(_server.Join(3000));
            Assert.InRange(watch.ElapsedMilliseconds, 0, 450); // Claude Code leaves it 500
        }

        [Fact]
        public void A_look_through_a_file_ends_as_its_call_is_taken_back_and_as_the_input_ends()
        {
            bool Looks(int times) => SpinWait.SpinUntil(() => { lock (_ran) return _ran.Count == times; }, 10000);
            Call(1, "look");
            Assert.True(Looks(1));
            Ask("{\"jsonrpc\":\"2.0\",\"method\":\"notifications/cancelled\",\"params\":{\"requestId\":7}}"); // another's
            Ask("{\"jsonrpc\":\"2.0\",\"method\":\"notifications/cancelled\",\"params\":{\"requestId\":1}}");
            Call(2, "quick");
            Assert.Equal(2, Next()["id"].Value<int>());
            Call(3, "look"); // it is another look, which nobody took back
            Assert.True(Looks(3));
            Thread.Sleep(100);
            Ask("{\"jsonrpc\":\"2.0\",\"id\":4,\"method\":\"ping\"}");
            Assert.Equal(4, Next()["id"].Value<int>());
            var watch = System.Diagnostics.Stopwatch.StartNew();
            _ask.Dispose();
            Assert.True(_server.Join(3000));
            Assert.InRange(watch.ElapsedMilliseconds, 0, 450);
            lock (_ran) Assert.Equal(new[] { "look", "quick", "look" }, _ran);
        }

        [Fact]
        public void It_ends_with_its_input()
        {
            Call(1, "quick");
            Next();
            _ask.Dispose();
            Assert.True(_server.Join(3000));
        }

        public void Dispose()
        {
            _go.Set();
            _toServer.Dispose();
            _server.Join(3000);
            _fromServer.Dispose();
        }
    }
}
