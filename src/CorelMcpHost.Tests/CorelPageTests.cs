using System;
using System.IO;
using System.Linq;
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

        /// <summary>One that shows this page as it starts.</summary>
        private static StandIn Showing(string buttons, string shownWhen, string page = @"Workflow\container.htm", bool stays = false,
            string listed = "7")
        {
            var program = StandIn.AtPage(page, stays);
            var folder = Path.GetDirectoryName(program.File);
            var container = Path.Combine(folder, page);
            var pages = Path.GetDirectoryName(container);
            Directory.CreateDirectory(Path.Combine(pages, "7"));
            File.WriteAllText(container,
                "<!DOCTYPE html><html><head><meta http-equiv='X-UA-Compatible' content='IE=11'></head><body>" +
                "<iframe id='Content' src='" + Path.Combine(pages, @"7\body.htm") + "?lang=en&serial=1'></iframe>" +
                "<div id='ButtonBar'>" + buttons + "</div></body></html>");
            File.WriteAllText(Path.Combine(pages, @"7\body.htm"),
                "<!DOCTYPE html><html><body><h1>Your  licence</h1><div><p>It has 12 days.</p></div>" +
                "<p style='display:none'>PageDimension</p></body></html>");
            File.WriteAllText(Path.Combine(pages, "WorkflowMessages.xml"),
                "<w:workflowmessages xmlns:w='urn:w'><w:workflowmessage id='6' visibility='" + NoneLeft + "'/>" +
                "<w:workflowmessage id='" + listed + "' visibility='" + shownWhen + "'/></w:workflowmessages>");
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
        [InlineData("pcubtnskip", "pcucmd://Continue", "/systeminfo[@online=&quot;true&quot;]")] // a sign-in that may wait
        [InlineData("pcubtncont", "pcucmd://Continue", "")]
        public void Word_of_a_licence_that_CorelDRAW_goes_on_with_is_passed_and_told(string id, string leads, string shownWhen)
        {
            using (var program = Showing(Cancel + Button(id, leads), shownWhen))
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
        [InlineData("pcubtnskip", On, "", "style='display:none'")]
        [InlineData("pcubtnskip", On, "", "disabled")]
        public void Whatever_else_Corel_asks_there_is_a_persons_to_answer(string id, string leads, string shownWhen, string more)
        {
            using (var program = Showing(Cancel + Button(id, leads, more), shownWhen))
            {
                var answer = Started(program);

                Assert.Equal("sign_in", answer["_meta"]["why"].AsString());
                Assert.Equal("CorelDRAW Graphics Suite: Your licence It has 12 days.", answer["_meta"]["asks"].AsString());
                Assert.Contains("see to its licence", answer["content"][0]["text"].AsString());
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
