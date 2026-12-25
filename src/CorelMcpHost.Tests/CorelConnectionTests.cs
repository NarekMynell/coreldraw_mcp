using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using CorelMcp.Config;
using CorelMcp.Host;
using CorelMcp.Tools;
using Xunit;
using corel = Corel.Interop.VGCore;

namespace CorelMcpHost.Tests
{
    /// <summary>Which CorelDRAW the server works in, who starts one when, and how it ends.</summary>
    [Collection("corel thread")]
    public sealed class CorelConnectionTests : IDisposable
    {
        private readonly FakeCorel _fake = new FakeCorel(open: false);
        private readonly UnseenDesktop _desktop = new UnseenDesktop();

        public CorelConnectionTests(CorelThread thread)
        {
            thread.Use(_fake);
            CorelConnection.WindowPatience = TimeSpan.FromMilliseconds(300);
            CorelConnection.EndPatience = TimeSpan.FromMilliseconds(200);
            Notes.Take();
        }

        public void Dispose()
        {
            CorelConnection.WindowPatience = CorelConnection.EndPatience = TimeSpan.FromSeconds(5);
            _desktop.Dispose();
        }

        /// <summary>What a newer CorelDRAW leaves behind when it is removed: the program starts, and Windows can't carry a
        /// call to it.</summary>
        [Fact]
        public void One_that_Windows_can_not_carry_calls_to_is_a_persons_to_repair()
        {
            var failure = Assert.Throws<InvalidOperationException>(() => CorelConnection.Driven(new object()));

            Assert.Contains("the object model of " + CorelInstall.Name, failure.Message);
            Assert.Contains("Uninstall/Change, Repair", failure.Message);
            Assert.IsType<InvalidCastException>(failure.InnerException);
        }

        [Theory]
        [InlineData(24, "CorelDRAW 2022")]
        [InlineData(25, "CorelDRAW 2024")]
        [InlineData(27, "CorelDRAW 2026")]
        public void A_version_is_named_as_people_call_it(int major, string name)
        {
            Assert.Equal(name, CorelInstall.NameOf(major));
        }

        private static CorelConnection Connection(bool background)
        {
            return new CorelConnection(new HostSettings { Background = background });
        }

        [Theory]
        [InlineData(true, "somebody else works in it")]
        [InlineData(false, "in the background for somebody else")]
        public void One_of_another_desktop_is_let_go(bool background, string told)
        {
            using (var elsewhere = new UnseenDesktop())
            using (var program = StandIn.Open())
            using (var process = program.Start(elsewhere))
            {
                var refused = Assert.Throws<InvalidOperationException>(
                    () => _desktop.From(() => Connection(background).OnThisDesktop(_fake.App, process)));
                Assert.Contains(told, refused.Message);
                Assert.True(program.Runs); // it is another's: untouched
            }
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void One_that_does_not_say_which_it_is_must_be_on_this_desktop(bool background)
        {
            Assert.Throws<InvalidOperationException>(
                () => _desktop.From(() => Connection(background).OnThisDesktop(_fake.App, null)));

            using (var program = StandIn.Open())
            using (var process = program.Start(_desktop))
            using (var found = _desktop.From(() => Connection(background).OnThisDesktop(_fake.App, null)))
                Assert.Equal(process.Id, found.Id);
        }

        [Fact]
        public void Of_several_on_a_persons_screen_one_may_answer_without_saying_which()
        {
            using (var one = StandIn.Open())
            using (var other = StandIn.Open())
            using (one.Start(_desktop))
            using (other.Start(_desktop))
            {
                Assert.Null(_desktop.From(() => Connection(false).OnThisDesktop(_fake.App, null)));
                Assert.Throws<InvalidOperationException>(
                    () => _desktop.From(() => Connection(true).OnThisDesktop(_fake.App, null)));
            }
        }

        [Fact]
        public void Its_process_is_told_by_its_window_once_it_has_one()
        {
            using (var program = StandIn.WithMain(""))
            using (var process = program.Start(_desktop))
            {
                var window = StandIn.MainOn(_desktop).ToInt32();
                var asked = 0;
                var frame = _fake.Make<corel.AppWindow>("frame", ("get_Handle", _ => ++asked < 3 ? 0 : window));
                var app = _fake.Make<corel.Application>("app", ("get_AppWindow", _ => frame));
                using (var found = CorelConnection.ProcessOf(app)) Assert.Equal(process.Id, found.Id);
                Assert.Equal(3, asked);
            }
            Assert.Null(CorelConnection.ProcessOf(_fake.Make<corel.Application>("app",
                ("get_AppWindow", _ => { throw new UnauthorizedAccessException("no"); }))));
        }

        private static readonly int Disconnected = unchecked((int)0x80010108);

        /// <summary>An application none of whose calls gets through once it is told to, as after its link broke.</summary>
        private corel.Application Failing(int code, Func<bool> now, int window = 0)
        {
            var frame = _fake.Make<corel.AppWindow>("frame", ("get_Handle", _ => window));
            return _fake.Make<corel.Application>("broken", ("get_AppWindow", _ => frame),
                ("get_ActiveDocument", _ => now() ? throw new COMException("no", code) : (object)null));
        }

        private CorelConnection Linked(bool background, StandIn program, Func<bool> broken)
        {
            return Linked(new HostSettings { Background = background }, program, broken);
        }

        /// <summary>A connection to this program, which the server started, whose link breaks when it is told to.</summary>
        private CorelConnection Linked(HostSettings settings, StandIn program, Func<bool> broken, bool saysItsWindow = true)
        {
            var process = program.Start(_desktop);
            var window = StandIn.MainOn(_desktop).ToInt32();
            var connection = new CorelConnection(settings);
            _desktop.From(() =>
            {
                connection.Hold(Failing(Disconnected, broken, saysItsWindow ? window : 0), process, true);
                return true;
            });
            var pid = connection.Pid;
            connection.Attach = () => connection.Hold(_fake.App, Process.GetProcessById(pid), false);
            return connection;
        }

        [Fact]
        public void What_it_told_as_it_started_is_known_for_as_long_as_it_is_there()
        {
            using (var program = StandIn.WithMain(""))
            {
                var broken = false;
                var (before, connection) = (HostContext.Connection, Linked(true, program, () => broken));
                HostContext.Connection = connection;
                try
                {
                    Assert.Null(ServerTools.Status(new ToolRegistry())["notices"]);
                    connection.Told = new[] { "Trial: 11 days left" };
                    Assert.Equal("Trial: 11 days left", ServerTools.Status(new ToolRegistry())["notices"][0].AsString());

                    broken = true;
                    Call(connection); // over a new link
                    Assert.Single(connection.Told);

                    program.End();
                    connection.Attach = () => connection.Hold(_fake.App, null, true); // the next one
                    Call(connection);
                    Assert.Empty(connection.Told);
                }
                finally { HostContext.Connection = before; }
            }
        }

        private object Call(CorelConnection connection, Func<object> work = null)
        {
            return _desktop.From(() => connection.Call(work ?? (() => 5)));
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void One_whose_link_broke_is_attached_to_anew(bool background)
        {
            using (var program = StandIn.WithMain(""))
            {
                var connection = Linked(background, program, () => true);
                Assert.Equal(5, Call(connection));
                Assert.Contains("had broken and was made anew", Assert.Single(Notes.Take()));
                Assert.True(program.Runs); // with all that is open in it
                Assert.True(connection.Started); // and still the server's own
                Assert.Equal(5, Call(connection));
                Assert.Empty(Notes.Take());
            }
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void A_link_that_breaks_during_a_call_is_no_end_of_CorelDRAW(bool background)
        {
            using (var program = StandIn.WithMain(""))
            {
                var broken = false;
                var connection = Linked(background, program, () => broken);
                var told = Assert.Throws<InvalidOperationException>(() => Call(connection, () =>
                {
                    broken = true;
                    throw new COMException("The object invoked has disconnected", Disconnected);
                })).Message;
                Assert.Contains("CorelDRAW itself stands", told);
                Assert.DoesNotContain("lost", told);

                Assert.Equal(5, Call(connection));
                Assert.Contains("had broken and was made anew", Assert.Single(Notes.Take()));
                Assert.True(program.Runs);
            }
        }

        [Theory]
        [InlineData(true, "what was not saved is lost")]
        [InlineData(false, "can't be reached from here any more")]
        public void One_that_hangs_is_ended_where_nobody_sees_it_and_left_to_its_person(bool background, string told)
        {
            using (var program = StandIn.WithMain("System.Threading.Thread.Sleep(60000);"))
            {
                var connection = Linked(background, program, () => true);
                program.Go();
                Thread.Sleep(300);
                connection.Attach = () => connection.Hold(_fake.App, null, true);
                Assert.Equal(5, Call(connection));
                Assert.Contains(told, Assert.Single(Notes.Take()));
                Assert.Equal(!background, program.Runs);
            }
        }

        [Fact]
        public void One_that_lets_nobody_in_any_more_is_ended_where_nobody_sees_it()
        {
            using (var program = StandIn.WithMain(""))
            {
                var connection = Linked(true, program, () => true);
                var asked = 0;
                connection.Attach = () =>
                {
                    if (++asked == 1) throw new InvalidOperationException("CorelDRAW did not start");
                    connection.Hold(_fake.App, null, true);
                };
                Assert.Equal(5, Call(connection));
                Assert.Contains("let nobody in any more", Assert.Single(Notes.Take()));
                Assert.Equal(2, asked);
                Assert.False(program.Runs);
            }
        }

        [Fact]
        public void A_persons_own_that_lets_nobody_in_stays_and_is_asked_again()
        {
            using (var program = StandIn.WithMain(""))
            {
                var connection = Linked(false, program, () => true);
                var anew = connection.Attach;
                connection.Attach = () => throw new InvalidOperationException("CorelDRAW does not answer");
                Assert.Contains("does not answer",
                    Assert.Throws<InvalidOperationException>(() => Call(connection)).Message);
                Assert.True(program.Runs);
                connection.Attach = anew;
                Assert.Equal(5, Call(connection));
                Assert.Contains("made anew", Assert.Single(Notes.Take()));
            }
        }

        /// <summary>A call during which the link breaks, while the program stands.</summary>
        private void Break(CorelConnection connection, Action breaks)
        {
            Assert.Throws<InvalidOperationException>(() => Call(connection, () =>
            {
                breaks();
                throw new COMException("The object invoked has disconnected", Disconnected);
            }));
        }

        [Theory]
        [InlineData(true)] // in a call
        [InlineData(false)] // since the last one
        public void One_whose_link_broke_ends_with_its_server_and_what_is_not_saved_is_kept(bool known)
        {
            var folder = Path.Combine(Path.GetTempPath(), "CorelMcpTests-" + Guid.NewGuid().ToString("N"));
            _fake.Open.Add(_fake.Changed("draft", "", "Untitled-1"));
            using (var program = StandIn.WithMain(""))
            {
                var broken = false;
                var connection = Linked(new HostSettings { Background = true, Unsaved = folder }, program, () => broken);
                if (known) Break(connection, () => broken = true);
                broken = true;

                _desktop.From(() => { connection.Leave(); return true; });

                Assert.Equal("Untitled-1.cdr", Path.GetFileName(Assert.Single(Directory.GetFiles(folder))));
                Assert.False(program.Runs);
                Assert.Equal(0, connection.Pid);
            }
            Directory.Delete(folder, true);
        }

        [Fact]
        public void One_that_lets_nobody_in_ends_with_its_server_all_the_same()
        {
            using (var program = StandIn.WithMain(""))
            {
                var broken = false;
                var connection = Linked(true, program, () => broken);
                Break(connection, () => broken = true);
                connection.Attach = () => throw new InvalidOperationException("CorelDRAW does not answer");
                _desktop.From(() => { connection.Leave(); return true; });
                Assert.False(program.Runs);
                Assert.Equal(0, connection.Pid);
            }
        }

        [Fact]
        public void One_that_ended_after_its_link_broke_is_gone_before_the_next_one_starts()
        {
            using (var program = StandIn.WithMain(""))
            {
                var broken = false;
                var connection = Linked(true, program, () => broken);
                Break(connection, () => broken = true);
                Assert.NotEqual(0, connection.Pid);
                program.End();
                var pid = -1;
                connection.Attach = () => { pid = connection.Pid; connection.Hold(_fake.App, null, true); };

                Assert.Equal(5, Call(connection));

                Assert.Equal(0, pid); // what the next one asks as it starts is asked at a start
                Assert.Contains("was closed or ended since the last call", Assert.Single(Notes.Take()));
            }
        }

        [Fact]
        public void One_that_does_not_say_which_window_is_its_own_is_not_taken_for_one_that_hangs()
        {
            using (var program = StandIn.WithMain(""))
            {
                var connection = Linked(new HostSettings { Background = true }, program, () => true, saysItsWindow: false);
                Assert.Equal(5, Call(connection));
                Assert.Contains("had broken and was made anew", Assert.Single(Notes.Take()));
                Assert.True(program.Runs);
            }
        }

        [Fact]
        public void One_that_is_busy_before_a_call_is_told_as_busy()
        {
            var connection = Connection(true);
            connection.Hold(Failing(unchecked((int)0x8001010A), () => true), null, true);
            Assert.Contains("is busy and refused the call", Assert.Throws<InvalidOperationException>(
                () => _desktop.From(() => connection.Call(() => 5))).Message);
        }

        [Fact]
        public void A_document_that_was_closed_is_not_the_end_of_CorelDRAW()
        {
            var connection = Connection(true);
            connection.Hold(_fake.App, null, true);
            connection.Attach = () => throw new InvalidOperationException("attached anew");
            Func<object> stale = () => throw new COMException("The object invoked has disconnected", Disconnected);

            Assert.Contains("no longer there (a document that was closed", Assert.Throws<InvalidOperationException>(
                () => connection.Call(stale)).Message);

            Assert.Equal(5, connection.Call(() => 5));
        }

        [Fact]
        public void One_that_is_gone_is_told_and_let_go()
        {
            var connection = Connection(true);
            var there = true;
            connection.Hold(_fake.Make<corel.Application>("app",
                ("get_ActiveDocument", _ => there ? (object)null : throw new COMException("gone", Disconnected))), null, true);
            var attached = 0;
            connection.Attach = () => { attached++; connection.Hold(_fake.App, null, true); };

            Assert.Contains("CorelDRAW ended during this call", Assert.Throws<InvalidOperationException>(
                () => connection.Call(() => { there = false; throw new COMException("gone", Disconnected); })).Message);

            Assert.Equal(5, connection.Call(() => 5));
            Assert.Equal(1, attached);
        }

        [Fact]
        public void One_left_in_the_midst_of_code_is_set_right()
        {
            const int pid = -1; // no program's
            CorelConnection.Mend(_fake.App, pid);
            Assert.Empty(_fake.Calls); // nothing is wrong with it

            _fake.Open.Add(_fake.Document("doc", "", "Untitled-1",
                ("EndCommandGroup", _ => throw new COMException("none is open", unchecked((int)0x80004005)))));
            _fake.App.Optimization = true;
            _fake.Calls.Clear();
            using (AtWork.In(pid)) CorelConnection.Mend(_fake.App, pid);
            Assert.Empty(_fake.Calls); // another session's code runs, which means it so
            CorelConnection.Mend(_fake.App, pid);
            Assert.Equal(new[] { "doc.EndCommandGroup()", "app.set_Optimization(False)", "app.Refresh()" }, _fake.Calls);
        }

        [Fact]
        public void They_start_in_turn()
        {
            var started = new List<string>();
            var first = new ManualResetEventSlim();
            var go = new ManualResetEventSlim();
            corel.Application Start(string name, Action meanwhile)
            {
                lock (started) started.Add(name + " starts");
                meanwhile();
                lock (started) started.Add(name + " is there");
                return _fake.App;
            }
            var patience = TimeSpan.FromSeconds(20);
            var one = Another(() => CorelConnection.InTurn(
                () => Start("one", () => { first.Set(); go.Wait(10000); }), patience));
            Assert.True(first.Wait(10000));
            var two = Another(() => CorelConnection.InTurn(() => Start("two", () => { }), patience));
            Assert.False(two.Join(300));
            go.Set();
            Assert.True(one.Join(10000) && two.Join(10000));
            Assert.Equal(new[] { "one starts", "one is there", "two starts", "two is there" }, started);
        }

        [Fact]
        public void One_that_ends_or_takes_too_long_in_its_turn_holds_up_nobody()
        {
            // It ended as it started one: the turn is the next one's.
            Another(() => new Mutex(false, CorelConnection.Turn).WaitOne()).Join();
            Assert.Same(_fake.App, CorelConnection.InTurn(() => _fake.App, TimeSpan.FromSeconds(10)));

            // It has started one for longer than any takes: nobody waits for ever.
            var here = new ManualResetEventSlim();
            var go = new ManualResetEventSlim();
            var slow = Another(() => CorelConnection.InTurn(
                () => { here.Set(); go.Wait(10000); return _fake.App; }, TimeSpan.FromSeconds(10)));
            Assert.True(here.Wait(10000));
            Assert.Same(_fake.App, CorelConnection.InTurn(() => _fake.App, TimeSpan.FromMilliseconds(100)));
            go.Set();
            Assert.True(slow.Join(10000));
        }

        /// <summary>Another server, as far as a turn goes.</summary>
        private static Thread Another(Action does)
        {
            var thread = new Thread(() => does()) { IsBackground = true };
            thread.Start();
            return thread;
        }

        [Fact]
        public void It_ends_with_its_documents_closed_and_says_what_was_lost()
        {
            _fake.Open.Add(_fake.Document("kept", @"C:\work", "kept.cdr"));
            _fake.Open.Add(_fake.Changed("sign", @"C:\work", "sign.cdr"));
            _fake.Open.Add(_fake.Changed("stuck", "", "stuck",
                ("Close", _ => { throw new UnauthorizedAccessException("no"); })));
            _fake.Open.Add(_fake.Changed("draft", "", "Untitled-1"));
            using (var program = StandIn.Open())
            {
                var connection = Connection(true);
                connection.Hold(_fake.App, program.Start(_desktop), true);

                var lost = connection.End();

                Assert.Equal(new[] { "Untitled-1", "stuck", @"C:\work\sign.cdr" }, lost);
                Assert.Single(_fake.Open); // only the one that would not close
                Assert.False(program.Runs);
                Assert.Equal(0, connection.Pid);
                Assert.Empty(connection.End()); // there is none any more
            }
        }

        [Fact]
        public void One_whose_process_nobody_knows_is_asked_to_quit()
        {
            var connection = Connection(true);
            connection.Hold(_fake.App, null, true);
            connection.End();
            Assert.Contains("app.Quit()", _fake.Calls);
        }

        [Fact]
        public void One_that_is_gone_already_ends_without_a_failure()
        {
            using (var program = StandIn.Open())
            {
                var process = program.Start(_desktop);
                process.Kill();
                process.WaitForExit(5000);
                var app = _fake.Make<corel.Application>("app",
                    ("get_Documents", _ => { throw new System.Runtime.InteropServices.COMException("gone", unchecked((int)0x800706BA)); }));
                var connection = Connection(true);
                connection.Hold(app, process, true);
                Assert.Empty(connection.End());
                Assert.Equal(0, connection.Pid);
            }
        }

        [Fact]
        public void As_the_server_ends_what_is_not_saved_goes_into_the_folder_and_the_rest_ends_all_the_same()
        {
            var folder = Path.Combine(Path.GetTempPath(), "CorelMcpTests-" + Guid.NewGuid().ToString("N"));
            _fake.Open.Add(_fake.Changed("draft", "", "Untitled-1"));
            _fake.Open.Add(_fake.Changed("sign", @"C:\work", "sign.cdr"));
            _fake.Open.Add(_fake.Changed("odd", "", "odd", ("SaveAs", _ => { throw new ArgumentException("no"); })));
            using (var program = StandIn.Open())
            {
                var connection = new CorelConnection(new HostSettings { Background = true, Unsaved = folder });
                connection.Hold(_fake.App, program.Start(_desktop), true);

                connection.Leave();

                Assert.True(File.Exists(Path.Combine(folder, "Untitled-1.cdr")));
                Assert.True(File.Exists(Path.Combine(folder, "sign.cdr")));
                Assert.DoesNotContain("sign.Save()", _fake.Calls); // the file it came from stays as it was
                Assert.Empty(_fake.Open);
                Assert.False(program.Runs);
            }
            Directory.Delete(folder, true);
        }
    }
}
