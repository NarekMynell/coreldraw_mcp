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
using Xunit;
using corel = Corel.Interop.VGCore;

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
        public void Only_a_button_that_can_be_pressed_asks_and_is_pressed()
        {
            var answer = 0;
            var box = _desktop.On(() => answer = MessageBox(IntPtr.Zero, "Converting 3 of 40", "CorelDRAW 2024", YesNo));
            var pid = Process.GetCurrentProcess().Id;
            Assert.True(_desktop.From(() =>
            {
                var watch = Stopwatch.StartNew();
                Dialog dialog;
                while ((dialog = NativeWindows.DialogOf(pid)) == null && watch.Elapsed.TotalSeconds < 5) Thread.Sleep(20);
                Assert.True(dialog.Asks);
                IntPtr yes = GetDlgItem(dialog.Handle, 6), no = GetDlgItem(dialog.Handle, 7);
                ShowWindow(yes, 0);
                Assert.True(NativeWindows.DialogOf(pid).Asks);
                EnableWindow(no, false);
                Assert.False(NativeWindows.DialogOf(pid).Asks);
                NativeWindows.Dismiss(dialog);
                Thread.Sleep(200);
                Assert.NotNull(NativeWindows.DialogOf(pid)); // it stands: there was nothing to press
                EnableWindow(no, true);
                NativeWindows.Dismiss(dialog);
                return true;
            }));
            Assert.True(box.Join(3000), "the box still stands");
            Assert.Equal(7, answer);
        }

        [Theory]
        [InlineData(Ok, "The disk is nearly full", null, 0, "CorelDRAW 2024: The disk is nearly full")]
        [InlineData(OkCancel, "Go on without it?", null, 0, null)]
        [InlineData(YesNo, "Would you like to open it?", null, 0, null)]
        [InlineData(Ok, "", null, 0, null)] // whatever it says, it is drawn: Windows knows its title alone
        [InlineData(Ok, "Whose is it?", "Edit", 0, null)]
        [InlineData(Ok, "There are news", "Button", 3, null)] // a box to tick
        public void A_dialog_only_tells_something_when_it_leaves_nothing_to_choose(uint kind, string words, string besides,
            int style, string tells)
        {
            _desktop.On(() => MessageBox(IntPtr.Zero, words, "CorelDRAW 2024", kind));
            _desktop.From(() =>
            {
                var watch = Stopwatch.StartNew();
                Dialog dialog;
                while ((dialog = NativeWindows.DialogOf(Process.GetCurrentProcess().Id)) == null &&
                       watch.Elapsed.TotalSeconds < 5) Thread.Sleep(20);
                if (besides != null)
                {
                    Assert.NotNull(dialog.Tells);
                    Assert.NotEqual(IntPtr.Zero, CreateWindowEx(0, besides, "", 0x50000000 | style, 0, 0, 20, 20, dialog.Handle,
                        IntPtr.Zero, IntPtr.Zero, IntPtr.Zero));
                    dialog = NativeWindows.DialogOf(Process.GetCurrentProcess().Id);
                }
                NativeWindows.Dismiss(dialog);
                Assert.Equal(tells, dialog.Tells);
                return true;
            });
        }

        [Fact]
        public void One_whose_only_button_can_t_be_pressed_yet_tells_nothing()
        {
            _desktop.On(() => MessageBox(IntPtr.Zero, "It goes in 5 seconds", "CorelDRAW 2024", Ok));
            _desktop.From(() =>
            {
                var pid = Process.GetCurrentProcess().Id;
                var watch = Stopwatch.StartNew();
                Dialog dialog;
                while ((dialog = NativeWindows.DialogOf(pid)) == null && watch.Elapsed.TotalSeconds < 5) Thread.Sleep(20);
                var button = GetDlgItem(dialog.Handle, 2); // as Windows numbers the only one of a message
                EnableWindow(button, false);
                Assert.Null(NativeWindows.DialogOf(pid).Tells);
                EnableWindow(button, true);
                Assert.NotNull(NativeWindows.DialogOf(pid).Tells);
                NativeWindows.Dismiss(dialog);
                return true;
            });
        }

        [Fact]
        public void One_whose_program_answers_nothing_is_told_by_its_title()
        {
            using (var program = new StandIn(
                "var form = new Form { Text = \"Licence\", FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false }; " +
                "for (var n = 0; n < 40; n++) form.Controls.Add(new Label { Text = \"Line \" + n }); " +
                "form.Shown += (s, e) => { System.IO.File.WriteAllText(Application.ExecutablePath + \".busy\", \"\"); " +
                "System.Threading.Thread.Sleep(30000); }; Application.Run(form);"))
            using (var process = program.Start(_desktop))
            {
                var watch = Stopwatch.StartNew();
                while (!File.Exists(program.File + ".busy") && watch.Elapsed.TotalSeconds < 20) Thread.Sleep(20);
                watch.Restart();
                Assert.Equal("Licence", _desktop.From(() => NativeWindows.QuestionAtStart(process.Id)).Text);
                Assert.True(watch.Elapsed.TotalSeconds < 4, "each of its windows was waited for: " + watch.Elapsed);
            }
        }

        [Fact]
        public void A_message_whose_program_answers_nothing_tells_nothing()
        {
            // Its first tick may come before the message is shown.
            using (var program = new StandIn(
                "var ticks = 0; var timer = new System.Windows.Forms.Timer { Interval = 300 }; timer.Tick += (s, e) => { if (++ticks < 2) return; timer.Stop(); " +
                "System.IO.File.WriteAllText(Application.ExecutablePath + \".busy\", \"\"); System.Threading.Thread.Sleep(30000); }; " +
                "timer.Start(); MessageBox.Show(\"Your licence ends in 3 days.\", \"Licence\");"))
            using (var process = program.Start(_desktop))
            {
                var watch = Stopwatch.StartNew();
                while (!File.Exists(program.File + ".busy") && watch.Elapsed.TotalSeconds < 20) Thread.Sleep(20);
                var dialog = _desktop.From(() => NativeWindows.QuestionAtStart(process.Id));
                Assert.Equal("Licence", dialog.Text);
                Assert.Null(dialog.Tells);
            }
        }

        [Fact]
        public void No_dialog_is_none()
        {
            Dialog dialog = null;
            _desktop.On(() => dialog = NativeWindows.DialogOf(Process.GetCurrentProcess().Id)).Join(3000);
            Assert.Null(dialog);
        }

        /// <summary>
        /// What CorelDRAW 2024 asks after a crash, in the words of its own files: it never says which drawing it means, so
        /// one such question can't be told from another. A Cancel gives the drawing up.
        /// </summary>
        private const string Recovery = "MessageBox.Show(\"CorelDRAW has found an Auto-Backup file on the hard disk.\\nWould " +
            "you like to open it?\", \"File Recovery\", MessageBoxButtons.OKCancel);";

        [Theory]
        [InlineData("MessageBox.Show(\"Sign in or buy\", \"CorelDRAW Graphics Suite\");", "Sign in or buy", "sign_in", "sign in there")]
        [InlineData(Recovery, "found an Auto-Backup file", "question", "the answer is theirs")]
        [InlineData("Application.Run(new Form { Text = \"Licence\", FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false });",
            "Licence", "question", "the answer is theirs")]
        public void One_that_asks_as_it_starts_is_ended_unanswered_and_told_of(string does, string asks, string why, string told)
        {
            using (var program = new StandIn(does + " System.IO.File.WriteAllText(Application.ExecutablePath + \".answered\", \"\");"))
            {
                BackgroundDesk.Start(_desktop.Name, "\"" + program.File + "\"");
                var registry = new ToolRegistry();
                registry.Define("start", "As a call that starts CorelDRAW: held until COM gives up.", null, args =>
                {
                    Thread.Sleep(15000);
                    return JsonValue.Null;
                });
                var settings = new HostSettings { Background = true };
                var watch = new DialogWatch(new CorelConnection(settings), settings)
                    { AtStart = TimeSpan.FromMilliseconds(300), Unseen = TimeSpan.FromMilliseconds(100) };
                var answer = _desktop.From(() => watch.Answer(new McpProtocol(registry), Calls("start")).ToJson())["result"];
                Assert.Contains("A person has to open CorelDRAW", answer["content"][0]["text"].AsString());
                Assert.Contains(told, answer["content"][0]["text"].AsString());
                Assert.True(answer["isError"].Value<bool>());
                Assert.Equal("needs_person", answer["_meta"]["kind"].AsString());
                Assert.Equal(why, answer["_meta"]["why"].AsString());
                Assert.Contains(asks, answer["_meta"]["asks"].AsString());
                Thread.Sleep(200);
                Assert.False(program.Runs);
                Assert.False(File.Exists(program.File + ".answered"));
            }
        }

        [Fact]
        public void One_that_goes_by_itself_as_it_starts_is_no_question()
        {
            using (var program = new StandIn(
                "var going = new Timer { Interval = 3000, Enabled = true }; going.Tick += (s, e) => Application.OpenForms[0].Close(); " +
                "new Form { Text = \"Loading\", FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false }.ShowDialog(); " +
                "going.Stop(); System.IO.File.WriteAllText(Application.ExecutablePath + \".open\", \"\"); Application.Run(new Form());"))
            {
                Notes.Take();

                var answer = program.Started(_desktop, new HostSettings { Background = true }, out _, seconds: 25);

                Assert.Null(answer["_meta"]);
                Assert.Single((JsonArray)answer["content"]); // it wasn't closed: nothing is told
                Assert.True(program.Runs);
            }
        }

        private const string Opens = "System.IO.File.WriteAllText(Application.ExecutablePath + \".open\", \"\"); " +
                                     "Application.Run(new Form());";

        [Fact]
        public void What_only_tells_something_as_it_starts_is_let_go_on_and_told()
        {
            using (var program = new StandIn("MessageBox.Show(\"12 days left\", \"Trial\"); " +
                                             "MessageBox.Show(\"3 letters\", \"News\"); " + Opens))
            {
                Notes.Take();
                var answer = program.Started(_desktop, new HostSettings { Background = true }, out var connection);

                Assert.Null(answer["_meta"]);
                Assert.True(program.Runs);
                Assert.Equal(new[] { "Trial: 12 days left", "News: 3 letters" }, connection.Told);
                var told = ((JsonArray)answer["content"]).Skip(1).Select(part => part["text"].AsString()).ToArray();
                Assert.Equal(2, told.Length);
                Assert.Contains("\"Trial: 12 days left\"", told[0]);
                Assert.Contains("tell the person whose CorelDRAW it is", told[0]);
            }
        }

        [Fact]
        public void What_was_let_go_on_at_one_start_is_let_go_on_at_the_next()
        {
            using (var program = new StandIn("MessageBox.Show(\"12 days left\", \"Trial\"); " + Opens))
            {
                Notes.Take();
                var answer = program.Started(_desktop, new HostSettings { Background = true }, out var connection, starts: 2);
                Assert.Null(answer["_meta"]);
                Assert.Equal(2, connection.Told.Length);
                Assert.True(program.Runs);
            }
        }

        [Fact]
        public void One_that_comes_again_though_it_was_let_go_on_waits_for_a_person()
        {
            using (var program = new StandIn("for (var left = 12; ; left--) MessageBox.Show(left + \" days left\", \"Trial\");"))
            {
                Notes.Take();
                var answer = program.Started(_desktop, new HostSettings { Background = true }, out var connection);

                Assert.Equal("question", answer["_meta"]["why"].AsString());
                Assert.Contains("11 days left", answer["_meta"]["asks"].AsString());
                Assert.Equal(new[] { "Trial: 12 days left" }, connection.Told);
                Assert.False(program.Runs);
            }
        }

        [Fact]
        public void In_a_persons_own_a_message_is_theirs_to_read()
        {
            using (var program = new StandIn("MessageBox.Show(\"12 days left\", \"Trial\"); " + Opens))
            {
                Notes.Take();
                var answer = program.Started(_desktop, new HostSettings(), out var connection);
                Assert.Equal("dialog", answer["_meta"]["why"].AsString());
                Assert.Empty(connection.Told);
                Assert.True(program.Runs);
                Assert.False(File.Exists(program.File + ".open")); // it stands as it stood
            }
        }

        private static JsonRpcRequest Calls(string tool)
        {
            return new JsonRpcRequest
            {
                JsonRpc = "2.0", Id = 1, Method = "tools/call", Params = new JsonObject { ["name"] = tool }
            };
        }

        [Fact]
        public void Its_own_window_is_no_question_as_it_starts()
        {
            using (var program = StandIn.WithMain(""))
            using (program.Start(_desktop))
            {
                var settings = new HostSettings { Background = true };
                var watch = new DialogWatch(new CorelConnection(settings), settings)
                    { AtStart = TimeSpan.FromMilliseconds(100), Unseen = TimeSpan.FromMilliseconds(100) };
                Assert.Null(Look(watch, () => false, 1));
                Assert.True(program.Runs);
            }
        }

        /// <summary>Look as the watch of a call does, until a person is needed, this has come, or the time is over.</summary>
        private Held Look(DialogWatch watch, Func<bool> until, double seconds = 10)
        {
            return _desktop.From(() =>
            {
                var clock = Stopwatch.StartNew();
                while (clock.Elapsed.TotalSeconds < seconds)
                {
                    var held = watch.Look();
                    if (held != null || until()) return held;
                    Thread.Sleep(50);
                }
                return null;
            });
        }

        /// <summary>The watch over a program that was attached to while its main window was there, and this other one.</summary>
        private DialogWatch Over(Process process, bool background, string besides = null)
        {
            Notes.Take();
            DialogWatch.Closed = null;
            var fake = new FakeCorel(open: false);
            var main = StandIn.MainOn(_desktop, besides).ToInt32();
            var frame = fake.Make<corel.AppWindow>("frame", ("get_Handle", _ => main));
            var settings = new HostSettings { Background = background };
            var connection = new CorelConnection(settings);
            _desktop.From(() =>
            {
                connection.Hold(fake.Make<corel.Application>("app", ("get_AppWindow", _ => frame)), process, true);
                return true;
            });
            return new DialogWatch(connection, settings)
            {
                Unseen = TimeSpan.FromMilliseconds(300), Seen = TimeSpan.FromMilliseconds(300),
                Stubborn = TimeSpan.FromMilliseconds(1500)
            };
        }

        [Theory]
        [InlineData("new Form { Text = \"Font substitution\" }.Show();")] // it tells Windows nothing
        [InlineData("main.Hide(); main.Enabled = false; var asks = new Form { Owner = main }; asks.Controls.Add(new Label " +
                    "{ Text = \"Font substitution\" }); asks.FormClosed += (a, b) => main.Enabled = true; asks.Show();")]
                    // without a title, over a main window that isn't shown
        public void A_question_CorelDRAW_draws_itself_is_closed_where_nobody_sees_it(string asks)
        {
            using (var program = StandIn.WithMain(asks))
            {
                var watch = Over(program.Start(_desktop), true);
                program.Go();
                Assert.Null(Look(watch, () => DialogWatch.Closed != null));
                Assert.Contains("Font substitution", DialogWatch.Closed);
                Assert.Contains("closed as Cancel would", Assert.Single(Notes.Take()));
                Thread.Sleep(300);
                Assert.True(program.Runs); // its main window was not taken for one
            }
        }

        [Fact]
        public void One_that_was_there_before_is_a_question_only_while_the_main_window_takes_no_input()
        {
            using (var program = StandIn.WithMain("main.Enabled = false;", "new Form { Text = \"Objects\" }.Show();"))
            {
                var watch = Over(program.Start(_desktop), true, "Objects");
                Look(watch, () => DialogWatch.Closed != null, 1);
                Assert.Null(DialogWatch.Closed); // a docker that floats
                program.Go();
                Look(watch, () => DialogWatch.Closed != null);
                Assert.Contains("Objects", DialogWatch.Closed);
            }
        }

        [Theory]
        [InlineData("{ }")] // it computes
        [InlineData("{ System.IO.File.WriteAllBytes(Application.ExecutablePath + \".out\", new byte[500000]); System.Threading.Thread.Sleep(30); }")]
        public void A_window_that_shows_how_far_a_work_is_stands_until_the_work_is_done(string work)
        {
            using (var program = StandIn.WithMain(
                "main.Enabled = false; new Form { Text = \"Exporting\", Owner = main }.Show(); " +
                "new System.Threading.Thread(() => { var clock = System.Diagnostics.Stopwatch.StartNew(); " +
                "while (clock.ElapsedMilliseconds < 2500) " + work + " }) { IsBackground = true }.Start();"))
            {
                var watch = Over(program.Start(_desktop), true);
                program.Go();
                Look(watch, () => false, 1.8);
                Assert.Null(DialogWatch.Closed);
                Look(watch, () => DialogWatch.Closed != null);
                Assert.Contains("Exporting", DialogWatch.Closed);
            }
        }

        [Fact]
        public void One_that_pauses_and_goes_on_refuses_nothing()
        {
            using (var program = StandIn.WithMain(
                "main.Enabled = false; var shows = new Form { Text = \"Exporting\", Owner = main }; " +
                "shows.FormClosing += (a, b) => b.Cancel = true; shows.Show(); " +
                "new System.Threading.Thread(() => { for (var i = 0; i < 4; i++) { System.Threading.Thread.Sleep(900); " +
                "var clock = System.Diagnostics.Stopwatch.StartNew(); while (clock.ElapsedMilliseconds < 900) { } } " +
                "shows.Invoke((System.Action)(() => { main.Enabled = true; shows.Dispose(); })); }) " +
                "{ IsBackground = true }.Start();"))
            using (var process = program.Start(_desktop))
            {
                var watch = Over(process, true);
                program.Go();
                Look(watch, () => DialogWatch.Closed != null); // it was taken for a question as it paused
                Assert.Contains("Exporting", DialogWatch.Closed);
                Look(watch, () => !program.Runs || !NativeWindows.TitlesOf(process.Id).Contains("Exporting"), 15);
                Assert.True(program.Runs); // its work is done
            }
        }

        [Fact]
        public void One_without_a_button_gets_Escape()
        {
            using (var program = StandIn.WithMain(
                "var asks = new Form { Text = \"Which profile?\", KeyPreview = true }; asks.Controls.Add(new TextBox()); " +
                "var escaped = false; asks.FormClosing += (a, b) => b.Cancel = !escaped; " +
                "asks.KeyDown += (a, b) => { if (b.KeyCode == Keys.Escape) { escaped = true; asks.Close(); } }; asks.Show();"))
            using (var process = program.Start(_desktop))
            {
                var watch = Over(process, true);
                program.Go();
                Look(watch, () => DialogWatch.Closed != null);
                Thread.Sleep(500);
                Assert.DoesNotContain("Which profile?", _desktop.From(() => NativeWindows.TitlesOf(process.Id)));
                Assert.True(program.Runs);
            }
        }

        [Fact]
        public void One_that_will_not_close_ends_the_CorelDRAW_nobody_sees()
        {
            using (var program = StandIn.WithMain(
                "var asks = new Form { Text = \"Nothing helps\" }; asks.FormClosing += (a, b) => b.Cancel = true; asks.Show();"))
            {
                var watch = Over(program.Start(_desktop), true);
                program.Go();
                Look(watch, () => !program.Runs, 15);
                Assert.False(program.Runs);
                Assert.Contains(Notes.Take(), note => note.Contains("Nothing helps") && note.Contains("would not let it be closed"));
            }
        }

        [Fact]
        public void In_a_persons_own_a_dialog_is_told_and_left_and_any_other_window_is_theirs()
        {
            using (var program = StandIn.WithMain(
                "new Form { Text = \"Objects\" }.Show(); var ask = new Timer { Interval = 1500, Enabled = true }; ask.Tick += (a, b) => " +
                "{ ask.Stop(); MessageBox.Show(main, \"Save changes?\", \"CorelDRAW\", MessageBoxButtons.YesNo); };"))
            using (var process = program.Start(_desktop))
            {
                var watch = Over(process, false);
                program.Go();
                Assert.Null(Look(watch, () => false, 1));
                var held = Look(watch, () => false);
                Assert.Equal("dialog", held.Why);
                Assert.Contains("Save changes?", held.Asks);
                Assert.Contains("a person must answer", held.Told);
                Assert.Equal(3, _desktop.From(() => NativeWindows.TitlesOf(process.Id)).Length);
                Assert.Null(DialogWatch.Closed);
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

        [Theory]
        [InlineData(true)]
        [InlineData(false)] // the call does something else: that CorelDRAW has done nothing
        public void One_that_never_answers_a_call_is_ended_when_nobody_sees_it(bool inIt)
        {
            Notes.Take();
            using (var program = StandIn.Open())
            {
                var settings = new HostSettings { Background = true, Timeout = TimeSpan.FromSeconds(2) };
                var connection = new CorelConnection(settings);
                connection.Hold(new FakeCorel(open: false).App, program.Start(_desktop), true);
                object Hang()
                {
                    var clock = Stopwatch.StartNew();
                    while (program.Runs && clock.Elapsed.TotalSeconds < (inIt ? 10 : 4)) Thread.Sleep(50);
                    throw new InvalidOperationException(program.Runs ? "it stands" : "it ended");
                }
                var registry = new ToolRegistry();
                registry.Define("hang", "Holds the call for as long as CorelDRAW is there.", null,
                    args => (JsonValue)(inIt ? connection.Call(Hang) : Hang()));
                var watch = new DialogWatch(connection, settings);
                var answer = _desktop.From(() => watch.Answer(new McpProtocol(registry), Calls("hang")).ToJson());
                var content = (JsonArray)answer["result"]["content"];
                Assert.Contains(inIt ? "it ended" : "it stands", content[0]["text"].AsString());
                Assert.Equal(inIt ? 2 : 1, content.Count);
                if (inIt) Assert.Contains("had not answered this call for 2 s", content[1]["text"].AsString());
                Assert.False(connection.Called);
            }
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int MessageBox(IntPtr owner, string text, string title, uint kind);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr CreateWindowEx(int more, string kind, string title, int style, int x, int y, int width,
            int height, IntPtr parent, IntPtr id, IntPtr program, IntPtr with);

        [DllImport("user32.dll")]
        private static extern IntPtr GetDlgItem(IntPtr dialog, int id);

        [DllImport("user32.dll")]
        private static extern bool EnableWindow(IntPtr window, bool enable);

        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr window, int how);
    }
}
