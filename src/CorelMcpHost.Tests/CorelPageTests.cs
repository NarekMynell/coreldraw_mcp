using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using CorelMcp.Host;
using CorelMcp.Json;
using Xunit;

namespace CorelMcpHost.Tests
{
    /// <summary>
    /// Corel's own window as CorelDRAW starts, on a desktop no screen shows: the pages in it are made as Corel's are (a frame
    /// with the text, a bar of buttons under it, a list that says when each page is shown).
    /// </summary>
    [Collection("corel thread")] // the notes are one list for the whole process
    public sealed class CorelPageTests : IDisposable
    {
        private const string On = "pcucmd://continue";
        private const string SignIn = "subscription_welcome_page";
        private const string DaysLeft = "number(@trialdaysleft) &gt;= 1 and number(@trialdaysleft) &lt;= 15";
        private const string NoneLeft = "number(@trialdaysleft) &gt;= -9999 and number(@trialdaysleft) &lt;= 0";

        private readonly UnseenDesktop _desktop = new UnseenDesktop();
        private readonly TimeSpan _patience = CorelPage.Patience;

        public CorelPageTests()
        {
            CorelPage.Patience = TimeSpan.FromSeconds(20); // for a PC with other work in hand
        }

        public void Dispose()
        {
            CorelPage.Patience = _patience;
            _desktop.Dispose();
        }

        /// <summary>One that shows this page as it starts, which Corel's list has under this number and name.</summary>
        private static StandIn Showing(string buttons, string shownWhen, string page = @"Workflow\container.htm", bool stays = false,
            string listed = "7", string name = "trial_page", string more = "")
        {
            var program = StandIn.AtPage(page, stays);
            var folder = Path.GetDirectoryName(program.File);
            var container = Path.Combine(folder, page);
            var pages = Path.GetDirectoryName(container);
            Directory.CreateDirectory(Path.Combine(pages, "7"));
            File.WriteAllText(container,
                "<!DOCTYPE html><html><head><meta http-equiv='X-UA-Compatible' content='IE=11'></head><body>" +
                "<iframe id='Content' src='" + Path.Combine(pages, @"7\body.htm") + "?lang=en&serial=1'></iframe>" +
                "<div id='ButtonBar'>" + buttons + "</div>" + more + "</body></html>");
            File.WriteAllText(Path.Combine(pages, @"7\body.htm"),
                "<!DOCTYPE html><html><body><h1>Your  licence</h1><div><p>It has 12 days.</p></div>" +
                "<p style='display:none'>PageDimension</p></body></html>");
            File.WriteAllText(Path.Combine(pages, "WorkflowMessages.xml"),
                "<w:workflowmessages xmlns:w='urn:w'><w:workflowmessage id='6' visibility='" + NoneLeft + "'/>" +
                "<w:workflowmessage w:name='" + name + "' id='" + listed + "' visibility='" + shownWhen + "'/></w:workflowmessages>");
            return program;
        }

        private static string Button(string id, string leads, string more = "")
        {
            return "<button id='" + id + "' type='button' " + more + " onclick=\"document.location='" + leads + "'\">B</button>";
        }

        private const string Cancel = "<button id='pcubtncancel' onclick=\"location='pcucmd://cancel?confirm=yes'\">Cancel</button>";

        private JsonValue Started(StandIn program, bool background = true)
        {
            Notes.Take();
            return program.Started(_desktop, new HostSettings { Background = background }, out _);
        }

        [Theory]
        [InlineData("pcubtnclose", On, DaysLeft)] // a subscription that ends soon
        [InlineData("pcubtnactivatelater", "pcucmd://Continue", "number(@trialdaysleft)&lt;=30 and number(@trialdaysleft)&gt;0")]
        [InlineData("pcubtnskip", "pcucmd://Continue", "/systeminfo[@online=&quot;true&quot;]", SignIn)] // it may wait
        [InlineData("pcubtncont", "pcucmd://Continue", "", SignIn)]
        public void Word_of_a_licence_that_CorelDRAW_goes_on_with_is_passed_and_told(string id, string leads, string shownWhen,
            string name = "trial_page")
        {
            using (var program = Showing(Cancel + Button(id, leads), shownWhen, name: name))
            {
                var answer = Started(program);

                Assert.Null(answer["_meta"]);
                Assert.Equal("continue", program.Led);
                Assert.True(program.Runs);
                var told = Assert.Single(((JsonArray)answer["content"]).Skip(1));
                Assert.Contains("\"CorelDRAW Graphics Suite: Your licence It has 12 days.\"", told["text"].AsString());
            }
        }

        [Theory]
        [InlineData("pcubtnclose", On, NoneLeft, "")] // it would open, and save nothing
        [InlineData("pcubtnclose", On, "number(@trialdaysleft) &gt; -1", "")]
        [InlineData("pcubtnclose", On, "number(@trialdaysleft) &gt;= 0", "")]
        [InlineData("pcubtnclose", On, "string-length(@activationcode) &gt; 0", "")] // a code to be written down
        [InlineData("pcubtnclose", "pcucmd://Cancel?confirm=no", DaysLeft, "")]
        [InlineData("pcubtnaccept", On, DaysLeft, "")] // a yes to its terms
        [InlineData("pcubtnskip", On, "", "style='display:none'", SignIn)]
        [InlineData("pcubtnskip", On, "", "disabled", SignIn)]
        [InlineData("pcubtncont", On, "", "", "terms_page")] // it may be a yes to something
        [InlineData("pcubtnskip", On, DaysLeft, "", "terms_page")]
        public void Whatever_else_Corel_asks_there_is_a_persons_to_answer(string id, string leads, string shownWhen, string more,
            string name = "trial_page")
        {
            using (var program = Showing(Cancel + Button(id, leads, more), shownWhen, name: name))
            {
                var answer = Started(program);

                Assert.Equal("sign_in", answer["_meta"]["why"].AsString());
                Assert.Equal("CorelDRAW Graphics Suite: Your licence It has 12 days.", answer["_meta"]["asks"].AsString());
                Assert.Contains("see to its licence", answer["content"][0]["text"].AsString());
                Assert.Single((JsonArray)answer["content"]);
                Assert.Empty(Notes.Take()); // not told as something that was passed
                Assert.Equal("", program.Led);
                Assert.False(program.Runs);
            }
        }

        [Fact]
        public void No_button_counts_on_a_page_that_is_not_known()
        {
            using (var terms = Showing(Button("pcubtnclose", On), DaysLeft, @"ui\eula_container.htm"))
            {
                Assert.Equal("sign_in", Started(terms)["_meta"]["why"].AsString());
                Assert.Equal("", terms.Led);
            }
            using (var unlisted = Showing(Button("pcubtnclose", On), DaysLeft, listed: "8"))
            {
                Assert.Equal("sign_in", Started(unlisted)["_meta"]["why"].AsString());
                Assert.Equal("", unlisted.Led);
            }
            using (var alone = Showing(Button("pcubtnclose", On), DaysLeft))
            {
                File.WriteAllText(Path.Combine(Path.GetDirectoryName(alone.File), @"Workflow\WorkflowMessages.xml"), "<cut");
                var asked = Started(alone)["_meta"];
                Assert.Equal("sign_in", asked["why"].AsString());
                Assert.Contains("It has 12 days.", asked["asks"].AsString());
                Assert.Equal("", alone.Led);
            }
        }

        /// <summary>The window of one that shows this as it starts, once its page can be read, and the page.</summary>
        private (IntPtr window, CorelPage page) Read(StandIn program)
        {
            BackgroundDesk.Start(_desktop.Name, "\"" + program.File + "\"");
            return _desktop.From(() =>
            {
                for (var watch = Stopwatch.StartNew(); watch.Elapsed.TotalSeconds < 15; Thread.Sleep(20))
                {
                    var dialog = NativeWindows.ProgramsHere(CorelConnection.Program).Select(NativeWindows.QuestionAtStart)
                        .FirstOrDefault(one => one != null);
                    var page = dialog == null ? null : CorelPage.In(dialog.Handle);
                    if (page != null && page.WayOn != null) return (dialog.Handle, page);
                }
                throw new InvalidOperationException("no page");
            });
        }

        [Theory]
        [InlineData("var bar = document.getElementById('ButtonBar'); bar.innerHTML = bar.innerHTML.replace('continue', 'purchase')")]
        [InlineData("document.getElementById('Content').contentDocument.body.innerHTML = '<p>Our terms have changed.</p>'")]
        public void A_page_that_has_changed_since_it_was_read_is_left_alone(string changes)
        {
            using (var program = Showing(Button("pcubtnclose", On), DaysLeft, stays: true, more:
                       "<div id='changes' onclick=\"" + changes + "\">.</div>"))
            {
                var (window, page) = Read(program);
                _desktop.From(() => { CorelPage.Ask(window, shown => CorelPage.Press(shown, "changes")); return true; });

                _desktop.From(() => { page.GoOn(window); return true; });

                Thread.Sleep(300);
                Assert.Equal("", program.Led);
            }
        }

        [Fact]
        public void One_that_answers_when_nobody_waits_any_more_is_not_pressed()
        {
            using (var program = Showing(Button("pcubtnclose", On), DaysLeft, stays: true, more:
                       "<div id='busy' onclick=\"for (var until = Date.now() + 3000; Date.now() < until;) { }\">.</div>"))
            {
                var (window, page) = Read(program);
                CorelPage.Patience = TimeSpan.FromSeconds(1);
                var busy = _desktop.On(() => CorelPage.Ask(window, shown => CorelPage.Press(shown, "busy")));
                Thread.Sleep(300);
                _desktop.From(() => { page.GoOn(window); return true; });
                Assert.True(busy.Join(10000));
                Thread.Sleep(4000); // it has come to itself since
                Assert.Equal("", program.Led);

                CorelPage.Patience = TimeSpan.FromSeconds(20);
                _desktop.From(() => { page.GoOn(window); return true; });
                Thread.Sleep(300);
                Assert.Equal("continue", program.Led);
            }
        }

        [Fact]
        public void One_that_tells_of_itself_only_when_nobody_waits_any_more_is_not_pressed()
        {
            using (var program = Showing(Button("pcubtnclose", On), DaysLeft, stays: true))
            using (var gate = new ManualResetEventSlim())
            using (var before = new CountdownEvent(300))
            {
                var (window, page) = Read(program);
                // Its turn to be asked comes after all these, which end only when nobody waits for it any more. They stand in the
                // one line for all threads, whichever this test runs on.
                for (var i = 0; i < before.InitialCount; i++) ThreadPool.QueueUserWorkItem(_ => { gate.Wait(20000); before.Signal(); });
                CorelPage.Patience = TimeSpan.FromMilliseconds(500);
                _desktop.From(() => { page.GoOn(window); return true; });
                gate.Set();
                Assert.True(before.Wait(20000));
                Thread.Sleep(1000); // it has been asked since
                Assert.Equal("", program.Led);
            }
        }

        [Fact]
        public void One_that_stays_though_it_was_let_go_on_is_a_question()
        {
            using (var program = Showing(Button("pcubtnclose", On), DaysLeft, stays: true))
            {
                var answer = Started(program);
                Assert.Equal("question", answer["_meta"]["why"].AsString());
                Assert.Contains("It has 12 days.", answer["_meta"]["asks"].AsString());
                Assert.Equal("continue", program.Led); // once
                Assert.False(program.Runs);
            }
        }

        [Fact]
        public void In_a_persons_own_CorelDRAW_it_is_theirs()
        {
            using (var program = Showing(Button("pcubtnclose", On), DaysLeft))
            {
                var answer = Started(program, background: false);
                Assert.Equal("dialog", answer["_meta"]["why"].AsString());
                Assert.Contains("It has 12 days.", answer["_meta"]["asks"].AsString());
                Assert.Equal("", program.Led);
                Assert.True(program.Runs);
            }
        }
    }
}
