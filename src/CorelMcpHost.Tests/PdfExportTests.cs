using System;
using System.IO;
using System.Linq;
using CorelMcp;
using CorelMcp.Host;
using CorelMcp.Json;
using CorelMcp.Tools;
using Xunit;
using corel = Corel.Interop.VGCore;

namespace CorelMcpHost.Tests
{
    /// <summary>A PDF that goes out is read back and held to the drawing and to what the call asked for.</summary>
    [Collection("corel thread")]
    public sealed class PdfExportTests : IDisposable
    {
        private readonly FakeCorel _fake = new FakeCorel(false);
        private readonly string _path = Path.Combine(Path.GetTempPath(), "CorelMcpTests-" + Guid.NewGuid().ToString("N") + ".pdf");
        private readonly ToolRegistry _registry = ToolCatalog.Build();
        private corel.cdrUnit _unit = corel.cdrUnit.cdrMillimeter;
        private corel.Page[] _pages;

        public PdfExportTests(CorelThread thread)
        {
            thread.Use(_fake);
            HostContext.Settings = new HostSettings();
            PdfExport.Follow(_registry);
            _pages = new[] { _fake.Page("Page 1", 90, 50) };
            var pages = _fake.Make<corel.Pages>("pages", ("get_Count", _ => _pages.Length),
                ("get_Item", given => _pages[Convert.ToInt32(given[0]) - 1]));
            object Write(object[] given)
            {
                File.WriteAllBytes((string)given[0], _fake.Writes((string)given[0]));
                return null;
            }
            var settings = _fake.Make<corel.PDFVBASettings>("pdf");
            _fake.Open.Add(_fake.Document("doc", Path.GetTempPath(), "card.cdr", ("get_ActivePage", _ => _pages[0]), ("get_Palette", _ => _fake.Own),
                ("get_Pages", _ => pages), ("get_Unit", _ => _unit), ("get_PDFSettings", _ => settings),
                ("get_SelectionRange", _ => _fake.Range(_fake.Selected)), ("PublishToPDF", Write), ("Export", Write)));
            _fake.Writes = _ => Card();
        }

        public void Dispose()
        {
            File.Delete(_path);
        }

        /// <summary>Pages of 90 x 50 mm with 3 mm of blue bleed.</summary>
        private static byte[] Card(int pages = 1, string ink = "1 0.6 0 0 k", string resources = "")
        {
            var made = new PdfMade();
            made.Add("<< /Pages 2 0 R >>");
            made.Add("<< /Kids [" + string.Join(" ", Enumerable.Range(0, pages).Select(i => 4 + i + " 0 R")) + "] /MediaBox [0 0 272.126 158.74] >>");
            made.Stream("", ink + " 0 0 273 159 re f");
            for (var i = 0; i < pages; i++)
                made.Add("<< /Parent 2 0 R /Contents 3 0 R /TrimBox [8.504 8.504 263.622 150.236] /BleedBox [0 0 272.126 158.74] /Resources << " + resources + " >> >>");
            return made.Bytes();
        }

        private JsonValue Call(string name, string args)
        {
            if (name != "check_pdf") File.Delete(_path); // two writes in one tick of the clock look like none
            Assert.True(_registry.TryGet(name, out var tool), name);
            var given = JsonObject.Parse(args.Replace('\'', '"'));
            given["path"] = _path;
            tool.Check(given);
            return tool.Handler(given);
        }

        private string Told(string name, string args)
        {
            var check = Call(name, args)["check"];
            Assert.Equal(check["problems"] == null, check["clean"].Value<bool>());
            return check["problems"] == null ? "" : string.Join(" | ", ((JsonArray)check["problems"]).Select(one => one.AsString()));
        }

        [Theory]
        [InlineData("{'bleed':3,'colors':'cmyk','textAsCurves':true}", "")]
        [InlineData("{}", "")]
        [InlineData("{'colors':'native'}", "")]
        [InlineData("{'bleed':5}", "its bleed is 3 mm, not 5")]
        [InlineData("{'colors':'RGB'}", "not everything is rgb: cmyk shape of 96 x 56 mm at 45,25")]
        [InlineData("{'standard':'x4'}", "it isn't PDF/X-4: it says nothing of a standard")]
        public void What_was_asked_for_is_looked_for(string args, string problem)
        {
            Assert.Equal(problem, Told("export_pdf", args));
        }

        [Fact]
        public void Its_pages_are_held_to_the_drawings()
        {
            _pages[0] = _fake.Page("Page 1", 85, 55);
            Assert.Equal("it measures 90 x 50 mm, not 85 x 55", Told("export_pdf", "{}"));
            _pages = new[] { _fake.Page("Page 1", 90, 50), _fake.Page("Page 2", 90, 50) };
            Assert.Equal("1 page, not 2", Told("export_pdf", "{'range':'all'}"));
            _fake.Writes = _ => Card(2);
            Assert.Equal("", Told("export_pdf", "{'range':'all'}"));
            Assert.Equal("2 pages, not 1", Told("export_pdf", "{}"));

            // What a selection's page measures is CorelDRAW's to say.
            _fake.Selected.Add(_fake.Rectangle(0, 0, 10, 10));
            Assert.Equal("", Told("export_pdf", "{'range':'selection'}"));
            Assert.Contains("only some of the page's shapes went out, so what it measures was held to nothing",
                Call("export_pdf", "{'range':'selection'}")["check"]["notes"].ToString());
        }

        [Fact]
        public void A_page_that_lost_what_the_drawing_has_on_it_is_told()
        {
            corel.Page Page(params corel.Shape[] shapes) => _fake.Page("Page", 90, 50, new[] { _fake.Layer("Print", true, true, shapes) });
            var made = new PdfMade();
            made.Add("<< /Pages 2 0 R >>");
            made.Add("<< /Kids [4 0 R 5 0 R] /MediaBox [0 0 255.118 141.732] >>");
            made.Stream("", "0 g 30 30 30 30 re f");
            made.Add("<< /Parent 2 0 R /Contents 3 0 R >>");
            made.Add("<< /Parent 2 0 R >>");
            _fake.Writes = _ => made.Bytes();
            _pages = new[] { Page(_fake.Rectangle(10, 10, 10, 10)), Page() };
            Assert.Equal("", Told("export_pdf", "{'range':'all'}"));
            _pages[1] = Page(_fake.Rectangle(100, 10, 10, 10)); // beside the page
            Assert.Equal("", Told("export_pdf", "{'range':'all'}"));
            _pages[1] = Page(_fake.Rectangle(10, 10, 10, 10));
            Assert.Equal("nothing is drawn on page 2, and in the drawing there is something", Told("export_pdf", "{'range':'all'}"));
        }

        [Fact]
        public void A_spot_colour_something_is_drawn_with_is_in_the_file_by_its_name()
        {
            const string Lost = "spot colours the drawing has and the file hasn't, so a press or a cutter that goes by their names finds nothing: ";
            corel.Shape Cut(double x, params string[] colors) => _fake.Rectangle(x, 10, 20, 20, ("GetColors", given =>
            {
                Assert.Equal(0, given[0]); // the dots of a picture are nobody's spot colours
                return colors.Select(one => _fake.Color(one)).ToArray();
            }));
            void Draw(bool printed, params corel.Shape[] shapes) => _pages[0] = _fake.Page("Page 1", 90, 50, new[] { _fake.Layer("Cuts", !printed, printed, shapes) });

            _fake.Own = _fake.Palette("Document", "=Red", "CutContour", "PANTONE 286 C", "Varnish");
            Draw(true, Cut(10, "=Red"));
            Assert.Equal("", Told("export_pdf", "{}")); // a drawing keeps the names of the inks it had
            Draw(true, Cut(10, "=Red"), Cut(40, "=Red", "CutContour"), Cut(60, "Varnish", "CutContour"));
            Assert.Equal(Lost + "CutContour, Varnish", Told("export_pdf", "{}"));
            Assert.Equal(Lost + "CutContour, Varnish", Told("export_pdf", "{'range':'all','colors':'cmyk'}"));
            Draw(false, Cut(40, "CutContour"));
            Assert.Equal("", Told("export_pdf", "{}"));
            Draw(true, Cut(-20, "CutContour"), Cut(90, "CutContour")); // beside the page
            Assert.Equal("", Told("export_pdf", "{}"));
            Draw(true, _fake.Rectangle(10, 10, 20, 20, ("GetColors", _ => throw new InvalidOperationException("no answer"))));
            Assert.Equal("", Told("export_pdf", "{}"));

            _fake.Selected.Add(Cut(200, "CutContour")); // wherever it lies: its page is made of it
            Assert.Equal(Lost + "CutContour", Told("export_pdf", "{'range':'selection'}"));

            Draw(true, Cut(40, "CutContour"), Cut(60, "PANTONE 286 C"));
            _fake.Writes = _ => Card(1, "/Cut cs 1 scn 0 0 273 159 re f /Blue cs 1 scn", "/ColorSpace << /Cut [/Separation /CutContour /DeviceCMYK 5 0 R] " +
                "/Blue [/Separation /PANTONE#20286C /DeviceCMYK 5 0 R] >>");
            Assert.Equal("", Told("export_pdf", "{}"));
            Assert.Equal("spot colours are still inks of their own in it: CutContour, PANTONE 286C", Told("export_pdf", "{'spotColors':false}"));
            _fake.Writes = _ => Card();
            Assert.Equal("", Told("export_pdf", "{'spotColors':false}"));
        }

        [Fact]
        public void What_the_screen_hides_and_the_file_has_is_told()
        {
            corel.Layer Layer(string name, bool visible, bool printable, double x) => _fake.Layer(name, visible, printable, _fake.Rectangle(x, 10, 20, 20));
            corel.Page Page(params corel.Layer[] layers) => _fake.Page("Page 1", 90, 50, layers);
            string Hidden(string args) => ((JsonArray)Call("export_pdf", args)["check"]["notes"])?.Select(one => one.AsString())
                .SingleOrDefault(one => one.StartsWith("hidden on the screen"));

            _pages[0] = Page(Layer("Print", true, true, 10), Layer("Kept in", false, false, 10), Layer("Beside", false, true, 90), _fake.Layer("Empty", false, true));
            Assert.Null(Hidden("{}"));
            _pages = new[] { Page(Layer("Old", false, true, 10)), Page(Layer("Notes", false, true, 80), Layer("Old", false, true, 10)) };
            _fake.Writes = _ => Card(2);
            Assert.Equal("hidden on the screen, but it goes out: what is on layer Old ('printable' false in set_layer keeps it in)", Hidden("{}"));
            Assert.Equal("hidden on the screen, but it goes out: what is on layers Old, Notes ('printable' false in set_layer keeps it in)", Hidden("{'range':'all'}"));
            _fake.Selected.Add(_fake.Rectangle(0, 0, 10, 10));
            Assert.Null(Hidden("{'range':'selection'}")); // CorelDRAW selects nothing that is hidden

            var broken = _fake.Make<corel.Layer>("broken", ("get_Printable", _ => throw new InvalidOperationException("no answer")));
            _pages = new[] { Page(broken) };
            _fake.Writes = _ => Card();
            Assert.Equal("", Told("export_pdf", "{}")); // what can't be told stops nothing
        }

        [Fact]
        public void Lengths_are_in_the_documents_unit()
        {
            _unit = corel.cdrUnit.cdrInch;
            _pages[0] = _fake.Page("Page 1", 90 / 25.4, 50 / 25.4);
            string Inches(double mm) => (mm / 25.4).ToString(System.Globalization.CultureInfo.InvariantCulture);
            Assert.Equal("", Told("export_pdf", "{'bleed':" + Inches(3) + "}"));
            Assert.Equal("its bleed is 3 mm, not 5", Told("export_pdf", "{'bleed':" + Inches(5) + "}"));
        }

        [Fact]
        public void The_export_of_any_format_checks_a_pdf_and_no_other()
        {
            Assert.Equal("not everything is rgb: cmyk shape of 96 x 56 mm at 45,25", Told("export", "{'format':' .PDF','colors':'rgb'}"));
            _fake.Writes = _ => new byte[] { 1 };
            Assert.Null(Call("export", "{'format':'svg'}")["check"]);
            Assert.True(_registry.TryGet("export_svg", out var svg));
            Assert.DoesNotContain("print shop", svg.Description);
        }

        [Fact]
        public void One_that_can_not_be_read_back_was_still_written()
        {
            _fake.Writes = _ => PdfMade.Latin("%PDF-1.4 and no more");
            var said = Call("export_pdf", "{}");
            Assert.True(said["exported"].Value<bool>());
            Assert.False(said["check"]["clean"].Value<bool>());
            Assert.Equal("it could not be read back: no pages can be found in it", said["check"]["problems"][0].AsString());
        }

        [Theory]
        [InlineData("{'size':'90x50','bleed':3,'colors':'CMYK','textAsCurves':true,'dpi':300}", null)]
        [InlineData("{'size':'50 x 90 mm'}", null)]
        [InlineData("{'size':'100x50'}", "it measures 90 x 50 mm, not 100 x 50")]
        [InlineData("{'bleed':5}", "its bleed is 3 mm, not 5")]
        [InlineData("{'bleed':0}", null)] // more of it does no harm
        public void Any_pdf_can_be_looked_at(string args, string problem)
        {
            File.WriteAllBytes(_path, Card());
            _fake.Open.Clear(); // no drawing is needed for it
            var said = Call("check_pdf", args);
            Assert.Equal((problem == null, problem), (said["clean"].Value<bool>(), said["problems"]?[0].AsString()));
        }

        [Fact]
        public void What_is_no_pdf_or_asks_for_what_there_is_not_is_refused()
        {
            Assert.Equal("There is no file at '" + _path + "'.", Refused("{}"));
            File.WriteAllText(_path, "a letter");
            Assert.StartsWith("'" + _path + "' can't be read as a PDF: it ", Refused("{}"));
            Assert.Equal("'colors' must be one of cmyk, rgb, gray.", Refused("{'colors':'pantone'}"));
            Assert.Equal("'size' must be two lengths in mm, such as 600x200.", Refused("{'size':'A4'}"));
            Assert.StartsWith("'export' has no argument 'bleed'; it takes path, format, ",
                Assert.Throws<ToolArgumentException>(() => Call("export", "{'format':'pdf','bleed':3}")).Message);
        }

        private string Refused(string args)
        {
            return Assert.Throws<ToolArgumentException>(() => Call("check_pdf", args)).Message;
        }
    }
}
