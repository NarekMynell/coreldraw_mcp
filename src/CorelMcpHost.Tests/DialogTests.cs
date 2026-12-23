using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using CorelMcp.Host;
using CorelMcp.Json;
using CorelMcp.Mcp;
using CorelMcp.Tools;
using Xunit;

namespace CorelMcpHost.Tests
{
    /// <summary>Real message boxes, on a desktop no screen shows, so a test run never lays a window over anybody's work.</summary>
    [Collection("corel thread")] // the notes are one list for the whole process
    public sealed class DialogTests : IDisposable
    {
        private const uint Ok = 0;
        private const uint OkCancel = 1;
        private const uint YesNo = 4;

        private readonly UnseenDesktop _desktop = new UnseenDesktop();

        public void Dispose()
        {
            _desktop.Dispose();
        }

        /// <summary>Show a box and close it as the server would; what was seen, and the answer the box got.</summary>
        private (string text, int answer) Dismissed(uint kind)
        {
            var answer = 0;
            string text = null;
            var box = _desktop.On(() => answer = MessageBox(IntPtr.Zero, "Save changes to plate.cdr?", "CorelDRAW 2024", kind));
            _desktop.On(() =>
            {
                var watch = Stopwatch.StartNew();
                Dialog dialog;
                while ((dialog = NativeWindows.DialogOf(Process.GetCurrentProcess().Id)) == null &&
                       watch.Elapsed.TotalSeconds < 5) Thread.Sleep(20);
                if (dialog == null) return;
                text = dialog.Text;
                NativeWindows.Dismiss(dialog);
            }).Join(8000);
            Assert.True(box.Join(3000), "the box still stands");
            return (text, answer);
        }

        [Theory]
        [InlineData(Ok, 1)]
        [InlineData(OkCancel, 2)]
        [InlineData(YesNo, 7)] // it has no Cancel: No
        public void A_dialog_is_read_and_closed_with_its_most_careful_answer(uint kind, int answer)
        {
            var seen = Dismissed(kind);
            Assert.Contains("CorelDRAW 2024", seen.text);
            Assert.Contains("Save changes to plate.cdr?", seen.text);
            Assert.Equal(answer, seen.answer);
        }

        [Fact]
        public void No_dialog_is_none()
        {
            Dialog dialog = null;
            _desktop.On(() => dialog = NativeWindows.DialogOf(Process.GetCurrentProcess().Id)).Join(3000);
            Assert.Null(dialog);
        }

        [Fact]
        public void One_that_cannot_start_unseen_is_ended_and_its_dialog_told()
        {
            using (var program = new StandIn("MessageBox.Show(\"Sign in\", \"Corel\");")) // as one without a sign-in does
            {
                BackgroundDesk.Start(_desktop.Name, "\"" + program.File + "\"");
                var settings = new HostSettings { Background = true };
                var watch = new DialogWatch(new CorelConnection(settings), settings) { AtStart = TimeSpan.FromMilliseconds(300) };
                var told = _desktop.From(() =>
                {
                    var clock = Stopwatch.StartNew();
                    string said;
                    while ((said = watch.Look()) == null && clock.Elapsed.TotalSeconds < 10) Thread.Sleep(50);
                    Thread.Sleep(300);
                    return said;
                });
                Assert.Contains("Sign in", told);
                Assert.Contains("A person has to open CorelDRAW", told);
                Assert.False(program.Runs);
            }
        }

        [Fact]
        public void One_closed_where_nobody_sees_it_is_told_and_remembered()
        {
            Notes.Take();
            DialogWatch.Closed = null;
            using (var program = new StandIn(
                "var form = new Form(); form.Shown += (s, e) => MessageBox.Show(form, \"The disk is full\", \"Export\"); " +
                "Application.Run(form);"))
            {
                var settings = new HostSettings { Background = true };
                var connection = new CorelConnection(settings);
                connection.Hold(null, program.Start(_desktop), true);
                var watch = new DialogWatch(connection, settings) { Unseen = TimeSpan.FromMilliseconds(100) };
                _desktop.From(() =>
                {
                    var clock = Stopwatch.StartNew();
                    while (DialogWatch.Closed == null && clock.Elapsed.TotalSeconds < 10)
                    {
                        Assert.Null(watch.Look());
                        Thread.Sleep(50);
                    }
                    return true;
                });
                Assert.Contains("The disk is full", DialogWatch.Closed);
                Assert.Contains("closed as Cancel would", Assert.Single(Notes.Take()));
                Assert.True(program.Runs);
            }
        }

        [Fact]
        public void One_that_never_answers_a_call_is_ended_when_nobody_sees_it()
        {
            Notes.Take();
            using (var program = StandIn.Open())
            {
                program.Start(_desktop).Dispose();
                var registry = new ToolRegistry();
                registry.Define("hang", "Holds the call for as long as CorelDRAW is there.", null, args =>
                {
                    var clock = Stopwatch.StartNew();
                    while (program.Runs && clock.Elapsed.TotalSeconds < 10) Thread.Sleep(50);
                    throw new InvalidOperationException("ended after " + (clock.Elapsed.TotalSeconds < 8 ? "a while" : "ages"));
                });
                var settings = new HostSettings { Background = true, Timeout = TimeSpan.FromSeconds(2) };
                var watch = new DialogWatch(new CorelConnection(settings), settings);
                var answer = _desktop.From(() => watch.Answer(new McpProtocol(registry), new JsonRpcRequest
                {
                    JsonRpc = "2.0", Id = 1, Method = "tools/call", Params = new JsonObject { ["name"] = "hang" }
                }).ToJson());
                var content = (JsonArray)answer["result"]["content"];
                Assert.Contains("ended after a while", content[0]["text"].AsString());
                Assert.Contains("had not answered this call for 2 s", content[1]["text"].AsString());
            }
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int MessageBox(IntPtr owner, string text, string title, uint kind);
    }
}
