using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using CorelMcp.Host;
using CorelMcp.Json;
using CorelMcp.Mcp;
using CorelMcp.Tools;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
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

        private readonly string _name = "CorelMcpTests-" + Guid.NewGuid().ToString("N");
        private readonly IntPtr _desktop;

        public DialogTests()
        {
            _desktop = CreateDesktop(_name, null, IntPtr.Zero, 0, 0x10000000, IntPtr.Zero);
        }

        public void Dispose()
        {
            CloseDesktop(_desktop);
        }

        private Thread On(Action work)
        {
            var thread = new Thread(() =>
            {
                if (!SetThreadDesktop(_desktop)) throw new InvalidOperationException("no desktop");
                work();
            }) { IsBackground = true };
            thread.Start();
            return thread;
        }

        /// <summary>Show a box and close it as the server would; what was seen, and the answer the box got.</summary>
        private (string text, int answer) Dismissed(uint kind)
        {
            var answer = 0;
            string text = null;
            var box = On(() => answer = MessageBox(IntPtr.Zero, "Save changes to plate.cdr?", "CorelDRAW 2024", kind));
            On(() =>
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
            On(() => dialog = NativeWindows.DialogOf(Process.GetCurrentProcess().Id)).Join(3000);
            Assert.Null(dialog);
        }

        /// <summary>A program by CorelDRAW's name that does only this.</summary>
        private static string StandIn(string does)
        {
            var folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "CorelMcpTests-" + Guid.NewGuid().ToString("N")));
            var file = Path.Combine(folder.FullName, CorelConnection.Program + ".exe");
            var made = CSharpCompilation.Create("StandIn",
                new[] { CSharpSyntaxTree.ParseText(
                    "using System.Windows.Forms; class P { static void Main() { " + does + " } }") },
                new[] { typeof(object), typeof(System.Windows.Forms.Form), typeof(System.ComponentModel.Component) }
                    .Select(type => MetadataReference.CreateFromFile(type.Assembly.Location)),
                new CSharpCompilationOptions(OutputKind.WindowsApplication)).Emit(file);
            Assert.True(made.Success, string.Join("\n", made.Diagnostics));
            return file;
        }

        [Fact]
        public void One_that_cannot_start_unseen_is_ended_and_its_dialog_told()
        {
            var file = StandIn("MessageBox.Show(\"Sign in\", \"Corel\");"); // as one without a sign-in does
            BackgroundDesk.Start(_name, "\"" + file + "\"");
            var settings = new HostSettings { Background = true };
            var watch = new DialogWatch(new CorelConnection(settings), settings) { AtStart = TimeSpan.FromMilliseconds(300) };
            string told = null;
            var left = 1;
            On(() =>
            {
                var clock = Stopwatch.StartNew();
                while ((told = watch.Look()) == null && clock.Elapsed.TotalSeconds < 10) Thread.Sleep(50);
                Thread.Sleep(300);
                left = NativeWindows.ProgramsHere(CorelConnection.Program).Length;
            }).Join(12000);
            Assert.Contains("Sign in", told);
            Assert.Contains("A person has to open CorelDRAW", told);
            Assert.Equal(0, left);
            Directory.Delete(Path.GetDirectoryName(file), true);
        }

        [Fact]
        public void One_that_never_answers_a_call_is_ended_when_nobody_sees_it()
        {
            Notes.Take();
            var file = StandIn("Application.Run(new Form());");
            BackgroundDesk.Start(_name, "\"" + file + "\"");
            var registry = new ToolRegistry();
            registry.Define("hang", "Holds the call for as long as CorelDRAW is there.", null, args =>
            {
                var clock = Stopwatch.StartNew();
                while (Process.GetProcessesByName(CorelConnection.Program).Any(IsStandIn) &&
                       clock.Elapsed.TotalSeconds < 10) Thread.Sleep(50);
                throw new InvalidOperationException("ended after " + (clock.Elapsed.TotalSeconds < 8 ? "a while" : "ages"));

                bool IsStandIn(Process process)
                {
                    try { return process.MainModule.FileName == file; }
                    catch (Exception) { return false; } // it is ending, or another person's
                }
            });
            var settings = new HostSettings { Background = true, Timeout = TimeSpan.FromSeconds(2) };
            var watch = new DialogWatch(new CorelConnection(settings), settings);
            JsonObject answer = null;
            On(() => answer = watch.Answer(new McpProtocol(registry), new JsonRpcRequest
            {
                JsonRpc = "2.0", Id = 1, Method = "tools/call", Params = new JsonObject { ["name"] = "hang" }
            }).ToJson()).Join(15000);
            var content = (JsonArray)answer["result"]["content"];
            Assert.Contains("ended after a while", content[0]["text"].AsString());
            Assert.Contains("had not answered this call for 2 s", content[1]["text"].AsString());
            Directory.Delete(Path.GetDirectoryName(file), true);
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr CreateDesktop(string name, string device, IntPtr mode, int flags, uint access,
            IntPtr security);

        [DllImport("user32.dll")]
        private static extern bool CloseDesktop(IntPtr desktop);

        [DllImport("user32.dll")]
        private static extern bool SetThreadDesktop(IntPtr desktop);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int MessageBox(IntPtr owner, string text, string title, uint kind);
    }
}
