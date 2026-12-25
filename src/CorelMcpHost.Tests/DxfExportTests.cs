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
    [Collection("corel thread")]
    public sealed class DxfExportTests : IDisposable
    {
        private readonly FakeCorel _fake = new FakeCorel();
        private readonly string _path = Path.Combine(Path.GetTempPath(), "CorelMcpTests-" + Guid.NewGuid().ToString("N") + ".dxf");
        private readonly ToolDescriptor _tool;
        private readonly ToolDescriptor _any;

        public DxfExportTests(CorelThread thread)
        {
            thread.Use(_fake);
            HostContext.Settings = new HostSettings();
            var registry = ToolCatalog.Build();
            DxfExport.Follow(registry);
            Assert.True(registry.TryGet("export_dxf", out _tool) && registry.TryGet("export", out _any));
        }

        public void Dispose()
        {
            File.Delete(_path);
        }

        [Fact]
        public void It_is_written_in_millimetres_with_text_as_curves()
        {
            var filter = new DxfFilter(_path);
            Answer("ExportEx", _ => filter);
            var said = Export();
            Assert.Equal("Units 3, Version 1, TextAsCurves True, FillUnmapped False, Finish", string.Join(", ", filter.Told));
            Assert.Equal("mm", said["unit"].AsString());
            Assert.Equal("2000", said["version"].AsString());
            Assert.Null(said["note"]);
            Assert.Contains(_fake.Calls, call => call.StartsWith("written.ExportEx(" + _path + ", cdrDXF, cdrCurrentPage"));
        }

        [Fact]
        public void What_the_call_names_is_what_it_gets()
        {
            var filter = new DxfFilter(_path);
            Answer("ExportEx", _ => filter);
            Export(("unit", "in"), ("version", "2018"), ("textAsCurves", false), ("range", "all"));
            Assert.Equal("Units 0, Version 23, TextAsCurves False, FillUnmapped False, Finish", string.Join(", ", filter.Told));
            Assert.Contains(_fake.Calls, call => call.Contains("cdrDXF, cdrAllPages"));
        }

        [Fact]
        public void The_export_of_any_format_writes_a_dxf_the_same_way_and_the_others_its_own()
        {
            var filter = new DxfFilter(_path, content: Plate(120, 60, 4));
            Answer("ExportEx", _ => filter);
            var said = _any.Handler(new JsonObject { ["path"] = _path, ["format"] = " .DXF" });
            Assert.Contains("Units 3, Version 1, TextAsCurves True", string.Join(", ", filter.Told));
            Assert.True(said["check"]["clean"].Value<bool>());
            Assert.Contains("export_dxf", _any.Description);

            Answer("Export", _ => { File.WriteAllText(_path, "<svg></svg>"); return null; });
            Assert.Null(_any.Handler(new JsonObject { ["path"] = _path, ["format"] = "svg" })["check"]);
            Assert.Equal("<svg></svg>", File.ReadAllText(_path));
        }

        [Fact]
        public void A_filter_without_a_say_in_fills_writes_as_ever()
        {
            var filter = new DxfFilter(_path) { KnowsFills = false };
            Answer("ExportEx", _ => filter);
            Assert.Equal("mm", Export()["unit"].AsString());
        }

        // ------------------------------------------------------------ read back

        [Fact]
        public void The_file_is_read_back_and_measured_against_the_drawing()
        {
            Draw(20, 10, 120, 60);
            Answer("ExportEx", _ => new DxfFilter(_path, content: Plate(120, 60, 4)));

            var check = Export(("thickness", 3))["check"];
            Assert.True(check["clean"].Value<bool>(), check.ToString());
            Assert.Equal(120, check["widthMm"].Value<double>());
            Assert.Equal(1, check["holes"].Value<int>());

            Assert.Contains("1 hole narrower than the 6 mm plate", Export(("thickness", 6))["check"]["tooThin"][0].AsString());
        }

        [Fact]
        public void One_that_came_out_at_another_scale_is_told()
        {
            Draw(0, 0, 120, 60);
            Answer("ExportEx", _ => new DxfFilter(_path, content: Plate(4.724, 2.362, 0.1)));
            var check = Export()["check"];
            Assert.False(check["clean"].Value<bool>());
            Assert.Equal("not at true size: it measures 4.72 x 2.36 mm, what is drawn 120 x 60", check["problems"][0].AsString());
        }

        [Fact]
        public void Only_what_goes_out_is_measured()
        {
            Draw(0, 0, 120, 60);
            _fake.Shape(corel.cdrShapeType.cdrGuidelineShape, -500, 0, 1000, 1);
            var large = _fake.Rectangle(0, 0, 900, 900);
            _fake.Shapes.RemoveAt(2);
            var drawn = _fake.Layers[0];
            _fake.Layers = new[] { drawn, _fake.Layer("notes", true, false, large) };
            Answer("ExportEx", _ => new DxfFilter(_path, content: Plate(120, 60, 4)));
            Assert.True(Export()["check"]["clean"].Value<bool>());
            Assert.Null(Export()["check"]["notes"]);

            // What only the screen hides goes to the laser too.
            _fake.Layers = new[] { drawn, _fake.Layer("old", false, true, large) };
            Answer("ExportEx", _ => new DxfFilter(_path, content: Plate(900, 900, 4)));
            const string Hidden = "hidden on the screen, but it goes out: what is on layer old ('printable' false in set_layer keeps it in)";
            Assert.Equal(new[] { Hidden }, ((JsonArray)Export()["check"]["notes"]).Select(one => one.AsString()));
            Assert.Equal(new[] { Hidden }, ((JsonArray)Export(("range", "all"))["check"]["notes"]).Select(one => one.AsString()));
            _fake.Selected.Add(large);
            Assert.Null(Export(("range", "selection"))["check"]["notes"]); // what was chosen is what goes out
            _fake.Layers = new[] { drawn };
            Answer("ExportEx", _ => new DxfFilter(_path, content: Plate(120, 60, 4)));

            // Of every page, how large each came out can't be told apart.
            _fake.Shapes.Clear();
            Draw(0, 0, 999, 60);
            Assert.Null(Export(("range", "all"))["check"]["notes"]);
            Assert.Contains("look why", Export()["check"]["notes"][0].AsString());
        }

        [Fact]
        public void One_that_can_not_be_read_back_was_still_written()
        {
            Answer("ExportEx", _ => new DxfFilter(_path));
            var said = Export();
            Assert.True(said["exported"].Value<bool>());
            Assert.False(said["check"]["clean"].Value<bool>());
            Assert.Equal("it could not be read back: there is no DXF section in it", said["check"]["problems"][0].AsString());

            // Another program (one that looks for viruses, one that keeps copies elsewhere) has it by then.
            var filter = new DxfFilter(_path, content: Plate(120, 60, 4)) { IsKept = true };
            Answer("ExportEx", _ => filter);
            using (filter)
            {
                said = Export();
                Assert.True(said["exported"].Value<bool>());
                Assert.Equal("it could not be read back: another program holds it", said["check"]["problems"][0].AsString());
            }
        }

        private void Draw(double x, double y, double width, double height)
        {
            _fake.Rectangle(x, y, width, height);
        }

        /// <summary>A DXF in mm of a rectangle with a round hole in its middle.</summary>
        private static string Plate(double width, double height, double hole)
        {
            string Said(double number) => number.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var corners = new[] { (0.0, 0.0), (width, 0.0), (width, height), (0.0, height) };
            return "0\nSECTION\n2\nHEADER\n9\n$INSUNITS\n70\n4\n0\nENDSEC\n0\nSECTION\n2\nENTITIES\n0\nLWPOLYLINE\n8\n0\n90\n4\n" +
                   "70\n1\n" + string.Concat(corners.Select(at => "10\n" + Said(at.Item1) + "\n20\n" + Said(at.Item2) + "\n")) +
                   "0\nCIRCLE\n8\n0\n10\n" + Said(width / 2) + "\n20\n" + Said(height / 2) + "\n40\n" + Said(hole / 2) +
                   "\n0\nENDSEC\n0\nEOF\n";
        }

        [Theory]
        [InlineData("unit", "feet", "'unit' must be one of mm, cm, m, in.")]
        [InlineData("version", "1999", "'version' must be one of 14, 2000, 2004, 2007, 2010, 2013, 2018.")]
        public void A_name_it_does_not_know_is_refused_with_those_it_does(string argument, string value, string message)
        {
            var refused = Assert.Throws<ToolArgumentException>(() => Export((argument, value)));
            Assert.Equal(message, refused.Message);
        }

        [Fact]
        public void What_was_planned_is_looked_at_and_asked_wrongly_writes_nothing()
        {
            Answer("ExportEx", _ => new DxfFilter(_path, content: Plate(120, 60, 4)));
            var check = Export(("size", "60x120"), ("pieces", 1), ("holes", 4))["check"];
            Assert.Equal("1 hole, not 4", Assert.Single((JsonArray)check["problems"]).AsString());

            File.Delete(_path);
            Assert.Throws<ToolArgumentException>(() => Export(("size", "large")));
            Assert.False(File.Exists(_path));
        }

        [Fact]
        public void When_the_options_are_refused_the_file_is_written_all_the_same_and_the_answer_says_so()
        {
            Answer("ExportEx", _ => { throw new InvalidOperationException("no such filter"); });
            Answer("Export", _ => { File.WriteAllText(_path, "plain"); return null; });
            var said = Export();
            Assert.Equal("plain", File.ReadAllText(_path));
            Assert.Null(said["unit"]);
            Assert.Contains("no such filter", said["note"].AsString());
            Assert.Contains("measure the file", said["note"].AsString());

            // It may do as it is asked and write nothing all the same.
            Answer("ExportEx", _ => new DxfFilter(_path, content: null));
            said = Export();
            Assert.Equal("plain", File.ReadAllText(_path));
            Assert.EndsWith("did not take the unit, the version and the text asked for: measure the file before it is used.", said["note"].AsString());
        }

        [Fact]
        public void Half_a_file_never_passes_for_a_whole_one()
        {
            var filter = new DxfFilter(_path, "the disk is full");
            Answer("ExportEx", _ => filter);
            Assert.ThrowsAny<Exception>(() => Export());

            Answer("Export", _ => { File.WriteAllText(_path, "plain"); return null; });
            var said = Export();
            Assert.Equal("plain", File.ReadAllText(_path));
            Assert.Contains("the disk is full", said["note"].AsString());
        }

        [Fact]
        public void No_file_at_all_is_a_failure()
        {
            Assert.Throws<InvalidOperationException>(() => Export());
        }

        private JsonObject Export(params (string name, object value)[] given)
        {
            var args = new JsonObject { ["path"] = _path };
            File.Delete(_path); // two written within one tick of the clock can't be told apart by their time
            foreach (var one in given)
                args[one.name] = one.value is bool on ? (JsonValue)on : one.value is int number ? number : (string)one.value;
            return (JsonObject)_tool.Handler(args);
        }

        /// <summary>The open document answers this call so.</summary>
        private void Answer(string member, Func<object[], object> answer)
        {
            _answers = _answers.Concat(new[] { (member, answer) }).ToArray();
            _fake.Open.Clear();
            _fake.Open.Add(_fake.Document("written", "", "Untitled-1",
                _answers.Concat(new (string, Func<object[], object>)[] { ("get_ActivePage", _ => _fake.Doc.ActivePage), ("get_Pages", _ => _fake.Doc.Pages),
                    ("get_SelectionRange", _ => _fake.Range(_fake.Selected)) }).ToArray()));
        }

        private (string, Func<object[], object>)[] _answers = new (string, Func<object[], object>)[0];

        /// <summary>CorelDRAW's DXF filter, as far as it matters: options of its own, and a file once it is finished.</summary>
        public sealed class DxfFilter : corel.ExportFilter, IDisposable
        {
            public readonly System.Collections.Generic.List<string> Told = new System.Collections.Generic.List<string>();
            private readonly string _path;
            private readonly string _failure;
            private readonly string _content;
            private FileStream _kept;
            public bool KnowsFills = true, IsKept;

            public DxfFilter(string path, string failure = null, string content = "0\nEOF\n")
            {
                _path = path;
                _failure = failure;
                _content = content;
            }

            public int Units { set { Told.Add("Units " + value); } }
            public int Version { set { Told.Add("Version " + value); } }
            public bool TextAsCurves { set { Told.Add("TextAsCurves " + value); } }

            public bool FillUnmapped
            {
                set
                {
                    if (!KnowsFills) throw new MissingMethodException("no such option");
                    Told.Add("FillUnmapped " + value);
                }
            }

            public void Finish()
            {
                Told.Add("Finish");
                if (_content != null) File.WriteAllText(_path, _content);
                if (_failure != null) throw new IOException(_failure);
                if (IsKept) _kept = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.None);
            }

            public void Dispose()
            {
                _kept?.Dispose();
            }

            public void Reset() { }
            public bool HasDialog { get { return false; } }
            public bool ShowDialog(int hWnd) { return false; }
            public string ExternalSettings { get { return ""; } }
        }
    }
}
