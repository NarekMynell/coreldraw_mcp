using System;
using System.Collections.Generic;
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
    /// <summary>A colour is asked for by the name a press or a cutter knows it by, and goes out under that name.</summary>
    [Collection("corel thread")]
    public sealed class SpotColorTests : IDisposable
    {
        private const string Magenta = "<color cs=\"CMYK\" tints=\"0,1,0,0\"/>";

        private readonly FakeCorel _fake = new FakeCorel();
        private readonly string _folder = Path.Combine(Path.GetTempPath(), "CorelMcpTests-" + Guid.NewGuid().ToString("N"));
        private readonly string _usual = SpotColors.Folder;
        private readonly ToolRegistry _registry = ToolCatalog.Build();

        public SpotColorTests(CorelThread thread)
        {
            thread.Use(_fake);
            HostContext.Settings = new HostSettings();
            _fake.Setup = _folder;
            SpotColors.Folder = Path.Combine(_folder, "made");
            var fill = _fake.Make<corel.Fill>("fill1");
            var outline = _fake.Make<corel.Outline>("outline1");
            _fake.Rectangle(0, 0, 10, 10, ("get_Fill", _ => fill), ("get_Outline", _ => outline));
        }

        public void Dispose()
        {
            SpotColors.Folder = _usual;
            if (Directory.Exists(_folder)) Directory.Delete(_folder, true);
        }

        /// <summary>A palette's file among CorelDRAW's own; a colour of another palette is marked "name*".</summary>
        private string File(string path, string palette, params string[] names)
        {
            path = Path.Combine(_folder, path);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string Name(string one) => System.Net.WebUtility.HtmlEncode(one.TrimEnd('*'));
            System.IO.File.WriteAllText(path, "<?xml version=\"1.0\"?>\n<palette name=\"" + palette + "\" guid=\"" + Guid.NewGuid() + "\">\n<colorspaces>\n" +
                string.Concat(names.Select((one, i) => "<cs name=\"" + Name(one) + "\" fixedID=\"" + i + "\" version=\"1500\">" + Magenta + "</cs>\n")) +
                "</colorspaces>\n<colors><page>\n" + string.Concat(names.Select(one => "<color cs=\"" + Name(one) + "\" name=\"" + Name(one) + "\" tints=\"1\"" +
                    (one.EndsWith("*") ? " originalPaletteGuid=\"13ed2790-c966-11de-8a39-0800200c9a66\"" : "") + "/>\n")) + "</page></colors></palette>");
            return path;
        }

        private JsonObject Call(string name, params (string name, JsonValue value)[] given)
        {
            Assert.True(_registry.TryGet(name, out var tool), name);
            var args = new JsonObject();
            foreach (var one in given) args[one.name] = one.value;
            tool.Check(args);
            return (JsonObject)tool.Handler(args);
        }

        /// <summary>The name a shape's fill was given, and the palette it is from.</summary>
        private string Filled(params (string name, JsonValue value)[] given)
        {
            var said = Call("set_fill_color", given.Concat(new (string, JsonValue)[] { ("index", 1) }).ToArray());
            Assert.Equal("fill1.ApplyUniformFill(" + said["spot"].AsString() + ")", _fake.Calls.Last(call => call.StartsWith("fill1.")));
            return said["spot"].AsString() + " of " + said["palette"].AsString();
        }

        private string Refused(params (string name, JsonValue value)[] given)
        {
            var before = _fake.Calls.Count(call => call.StartsWith("fill1."));
            var said = Assert.Throws<ToolArgumentException>(() => Filled(given)).Message;
            Assert.Equal(before, _fake.Calls.Count(call => call.StartsWith("fill1.")));
            return said;
        }

        private string[] FilesLoaded => _fake.Calls.Where(call => call.StartsWith("palettes.LoadPalette("))
            .Select(call => Path.GetFileName(call.TrimEnd(')'))).ToArray();

        [Fact]
        public void The_drawings_own_ink_comes_first_then_a_palettes_that_is_loaded()
        {
            _fake.Palettes.Add(_fake.Palette("Default", "=White", "=CutContour"));
            _fake.Palettes.Add(_fake.Make<corel.Palette>("broken", ("FindColor", _ => throw new InvalidOperationException("no answer"))));
            // One finds something else, or a mixture that is called so.
            corel.Palette Answering(string name, bool isSpot) => _fake.Make<corel.Palette>("odd", ("FindColor", _ => 1), ("get_Color", _ =>
                _fake.Make<corel.Color>(name, ("get_IsSpot", __ => isSpot), ("get_SpotColorName", __ => name), ("get_Palette", __ => null))));
            _fake.Palettes.Add(Answering("CutContour 2", true));
            _fake.Palettes.Add(Answering("CutContour", false));
            _fake.Palettes.Add(_fake.Palette("Shop", "Varnish", "CutContour"));
            Assert.Equal("CutContour of Shop", Filled(("spot", "CutContour")));
            _fake.Own = _fake.Palette("Document", "=Red", "CutContour");
            Assert.Equal("CutContour of Document", Filled(("spot", " CutContour ")));
            Assert.Empty(FilesLoaded);
        }

        [Fact]
        public void One_that_is_not_loaded_is_looked_for_in_the_palettes_files()
        {
            File(@"Color\Palettes\Spot\Onyx\Cutting.xml", "Onyx", "Kiss", "CutContour*");
            File(@"Color\Palettes\Spot\Roland\Roland.xml", "Roland", "RDG_WHITE", "CutContour");
            File(@"Color\Palettes\Spot\PANTONE\Next Version\solid.xml", "Pantone new", "PANTONE 286 C");
            File(@"Color\Palettes\Spot\PANTONE\Previous Version\coated.xml", "Pantone old", "PANTONE 286 C", "PANTONE 1 & 2");
            File(@"Color\Palettes\Process\euro.xml", "Process", "PANTONE 286 CP");

            Assert.Equal("CutContour of Roland", Filled(("spot", "cutcontour"))); // Onyx has it from another
            Assert.Equal("PANTONE 286 C of Pantone new", Filled(("spot", "Pantone 286c")));
            Assert.Equal("PANTONE 1 & 2 of Pantone old", Filled(("spot", "PANTONE 1 & 2")));
            Assert.Equal(new[] { "Roland.xml", "solid.xml", "coated.xml" }, FilesLoaded);
            Assert.Equal("Kiss of Onyx", Filled(("spot", "Kiss"), ("cmyk", "0,0,100,0"))); // the palette's look is its own
            Assert.StartsWith("No palette here has a spot colour named 'PANTONE 286 CP'", Refused(("spot", "PANTONE 286 CP"))); // no ink, a mixture

            File(@"mine\Palettes\ours.xml", "Ours", "RDG_WHITE");
            _fake.Palettes.Clear();
            Assert.Equal("RDG_WHITE of Ours", Filled(("spot", "RDG_WHITE")));
        }

        [Fact]
        public void A_name_no_palette_has_is_refused_with_the_nearest_and_made_when_its_look_is_said()
        {
            File(@"Color\Palettes\Spot\solid.xml", "Pantone", "PANTONE 2860 C", "PANTONE 286 C", "PANTONE 286 U", "PANTONE 287 C", "Cut", "Dark Red");
            Assert.Equal("No palette here has a spot colour named 'PANTONE 286'; nearest: PANTONE 286 C, PANTONE 286 U, PANTONE 2860 C, " +
                         "PANTONE 287 C. To make it, say how it looks as well, by 'cmyk' or 'color'.", Refused(("spot", "PANTONE 286")));
            Assert.Equal("No palette here has a spot colour named 'Dieline'. To make it, say how it looks as well, by 'cmyk' or 'color'.",
                Refused(("spot", "Dieline")));
            Assert.Equal("How a spot colour looks is said by 'cmyk' or 'color', not 'gray'.", Refused(("spot", "Dieline"), ("gray", 50)));
            Assert.StartsWith("'spot' is empty", Refused(("spot", " ")));
            Assert.Equal("A spot colour needs a name of plain letters.", Refused(("spot", "Die\nline")));
            Assert.False(Directory.Exists(SpotColors.Folder));

            Assert.Equal("Կտրել \"A&B\" of Կտրել \"A&B\"", Filled(("spot", "Կտրել \"A&B\""), ("cmyk", "0, 100%, 0, 12.5")));
            var made = Directory.GetFiles(SpotColors.Folder).Single();
            var palette = System.Xml.Linq.XElement.Load(made);
            Assert.Equal(Path.GetFileNameWithoutExtension(made), (string)palette.Attribute("guid"));
            Assert.Equal(("Կտրել \"A&B\"", "1", "CMYK", "0,1,0,0.13"), ((string)palette.Element("colorspaces").Element("cs").Attribute("name"),
                (string)palette.Element("colorspaces").Element("cs").Attribute("fixedID"),
                (string)palette.Element("colorspaces").Element("cs").Element("color").Attribute("cs"),
                (string)palette.Element("colorspaces").Element("cs").Element("color").Attribute("tints")));

            // The same again, in another drawing, is the same palette; another look or name is another.
            _fake.Palettes.Clear();
            var when = System.IO.File.GetLastWriteTimeUtc(made);
            Filled(("spot", "Կտրել \"A&B\""), ("cmyk", "0,100,0,13"));
            Assert.Equal((when, 1), (System.IO.File.GetLastWriteTimeUtc(made), Directory.GetFiles(SpotColors.Folder).Length));
            _fake.Palettes.Clear();
            Filled(("spot", "Կտրել \"A&B\""), ("color", "#FF0033"));
            Assert.Contains(Directory.GetFiles(SpotColors.Folder), file => System.IO.File.ReadAllText(file).Contains("<color cs=\"RGB\" tints=\"1,0,0.2\"/>"));
            Assert.Equal(2, Directory.GetFiles(SpotColors.Folder).Length);
        }

        [Fact]
        public void An_outline_takes_one_as_a_fill_does_and_other_colours_are_told_as_before()
        {
            _fake.Palettes.Add(_fake.Palette("Shop", "CutContour"));
            var said = Call("set_outline_color", ("index", 1), ("spot", "CutContour"));
            Assert.Equal(new[] { "outline1.set_Type(cdrOutline)", "outline1.set_Color(CutContour)" }, _fake.Calls.Where(call => call.StartsWith("outline1.")));
            Assert.Equal("{\"shapesChanged\":1,\"spot\":\"CutContour\",\"palette\":\"Shop\"}", said.ToString());
            Assert.Equal("{\"shapesChanged\":1}", Call("set_outline_color", ("index", 1), ("cmyk", "0,0,0,100")).ToString());
        }

        [Fact]
        public void Code_takes_one_by_its_name_as_well()
        {
            _fake.Palettes.Add(_fake.Palette("Shop", "CutContour"));
            var said = ScriptRunner.Run("var c = Spot(\"CutContour\"); return c.SpotColorName + \", \" + Spot(\"Die\", \"0,50,0,0\").SpotColorName + \", \" + " +
                                        "Spot(\"White\", \"#fff\").SpotColorName;", TimeSpan.FromSeconds(20));
            Assert.Equal("CutContour, Die, White", said["result"].AsString());
            foreach (var none in new[] { "\"\"", "\" \"", "\"Die\\nline\"", "null" })
                Assert.Contains("A spot colour needs a name", Assert.Throws<ToolArgumentException>(
                    () => ScriptRunner.Run("return Spot(" + none + ", \"0,100,0,0\");", TimeSpan.FromSeconds(20))).Message);
            var made = Directory.GetFiles(SpotColors.Folder).Select(System.IO.File.ReadAllText).ToList();
            Assert.Contains(made, one => one.Contains("name=\"Die\"") && one.Contains("tints=\"0,0.5,0,0\""));
            Assert.Contains(made, one => one.Contains("name=\"White\"") && one.Contains("cs=\"RGB\" tints=\"1,1,1\""));
        }
    }
}
