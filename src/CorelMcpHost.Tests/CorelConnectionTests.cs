using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using CorelMcp.Config;
using CorelMcp.Host;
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
        }

        public void Dispose()
        {
            CorelConnection.WindowPatience = TimeSpan.FromSeconds(5);
            _desktop.Dispose();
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
            using (var program = StandIn.Open())
            using (var process = program.Start(_desktop))
            {
                var window = _desktop.From(() => { process.Refresh(); return process.MainWindowHandle.ToInt32(); });
                Assert.NotEqual(0, window);
                var asked = 0;
                var frame = _fake.Make<corel.AppWindow>("frame", ("get_Handle", _ => ++asked < 3 ? 0 : window));
                var app = _fake.Make<corel.Application>("app", ("get_AppWindow", _ => frame));
                using (var found = CorelConnection.ProcessOf(app)) Assert.Equal(process.Id, found.Id);
                Assert.Equal(3, asked);
            }
            Assert.Null(CorelConnection.ProcessOf(_fake.Make<corel.Application>("app",
                ("get_AppWindow", _ => { throw new UnauthorizedAccessException("no"); }))));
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
