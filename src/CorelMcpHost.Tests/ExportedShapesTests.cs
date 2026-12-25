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
    /// <summary>An export is of what the call names, on the page it names, and leaves the drawing as it was.</summary>
    [Collection("corel thread")]
    public sealed class ExportedShapesTests : IDisposable
    {
        private readonly FakeCorel _fake = new FakeCorel();
        private readonly string _folder = Path.Combine(Path.GetTempPath(), "CorelMcpTests-" + Guid.NewGuid().ToString("N"));
        private readonly ToolRegistry _registry = ToolCatalog.Build();
        private readonly List<string> _written = new List<string>();
        private readonly List<corel.Shape> _locked = new List<corel.Shape>();
        private readonly corel.Page[] _pages;
        private Action _onExport = () => { };
        private bool _turns = true;
        private int _turned;
        private int _active;
        private int _files;

        /// <summary>Two pages: "Front" with a sign on two layers, "Back" with one shape.</summary>
        public ExportedShapesTests(CorelThread thread)
        {
            thread.Use(_fake);
            HostContext.Settings = new HostSettings();
            Notes.Take();
            Directory.CreateDirectory(_folder);
            OnPage.Follow(_registry);
            _pages = new[]
            {
                Page(0, "Front", Layer("Layer 1", "plate", "logo"), Layer("Cut", "hole", "slot")),
                Page(1, "Back", Layer("Layer 1", "address"))
            };
            var pages = _fake.Make<corel.Pages>("pages", ("get_Count", _ => _pages.Length),
                ("get_Item", given => _pages[Convert.ToInt32(given[0]) - 1]));
            _fake.Ranges = shapes => _fake.Range(shapes, ("CreateSelection", _ =>
            {
                _fake.Selected.Clear();
                _fake.Selected.AddRange(shapes.Where(one => !_locked.Contains(one)));
                return null;
            }));
            _fake.Open.Clear();
            _fake.Open.Add(_fake.Document("doc", _folder, "sign.cdr", ("get_ActivePage", _ => _pages[_active]),
                ("get_ActiveLayer", _ => _pages[_active].ActiveLayer), ("get_Pages", _ => pages),
                ("get_SelectionRange", _ => _fake.Range(_fake.Selected)),
                ("ClearSelection", _ => { _fake.Selected.Clear(); return null; }),
                ("get_PDFSettings", _ => _pdf ?? (_pdf = _fake.Make<corel.PDFVBASettings>("pdf"))),
                ("Export", given => Write((string)given[0], given[2])), ("PublishToPDF", given => Write((string)given[0], _pdf.PublishRange))));
        }

        private corel.PDFVBASettings _pdf;

        public void Dispose()
        {
            Directory.Delete(_folder, true);
        }

        private object Write(string path, object range)
        {
            _onExport();
            var said = range.ToString();
            _written.Add(_pages[_active].Name + ": " + (said.EndsWith("Selection") ? Selected() : said.Contains("Current") ? "page" : "every page"));
            File.WriteAllBytes(path, _fake.Writes(path));
            return null;
        }

        private string Selected()
        {
            return string.Join(" ", _fake.Selected.Select(one => one.Name));
        }

        private corel.Layer Layer(string name, params string[] shapes)
        {
            corel.Layer layer = null;
            var made = shapes.Select(shape => _fake.Rectangle(0, 0, 10, 10, ("get_Name", _ => shape), ("get_Visible", _ => true),
                ("get_StaticID", _ => shape.GetHashCode()), ("get_Layer", _ => layer))).ToList();
            foreach (var one in made)
            {
                var shape = one;
                _fake.Shapes.Remove(shape);
            }
            var all = _fake.Make<corel.Shapes>("shapes", ("get_Count", _ => made.Count),
                ("get_Item", given => made[Convert.ToInt32(given[0]) - 1]),
                ("GetEnumerator", _ => ((System.Collections.IEnumerable)made).GetEnumerator()));
            return layer = _fake.Make<corel.Layer>("layer", ("get_Name", _ => name), ("get_Shapes", _ => all),
                ("get_Visible", _ => true), ("get_Printable", _ => true), ("get_Editable", _ => true));
        }

        private corel.Page Page(int index, string name, params corel.Layer[] layers)
        {
            var all = _fake.Make<corel.Layers>("layers", ("get_Count", _ => layers.Length),
                ("get_Item", given => layers[Convert.ToInt32(given[0]) - 1]),
                ("Find", given => layers.FirstOrDefault(one => one.Name == (string)given[0])),
                ("GetEnumerator", _ => ((System.Collections.IEnumerable)layers).GetEnumerator()));
            return _fake.Make<corel.Page>("page", ("get_Name", _ => name), ("get_Index", _ => index + 1),
                ("get_Layers", _ => all), ("get_ActiveLayer", _ => layers[0]), ("get_SizeWidth", _ => 210.0),
                ("get_SizeHeight", _ => 297.0),
                ("Activate", _ =>
                {
                    if (!_turns) throw new InvalidOperationException("no");
                    _turned++;
                    _active = index;
                    _fake.Selected.Clear(); // what is on another page can't be selected
                    return null;
                }));
        }

        private corel.Shape Shape(string name)
        {
            return _pages.SelectMany(page => page.Layers.Cast<corel.Layer>()).SelectMany(layer => layer.Shapes.Cast<corel.Shape>())
                .First(one => one.Name == name);
        }

        private JsonValue Call(string name, string args = "{}")
        {
            Assert.True(_registry.TryGet(name, out var tool), name);
            var given = JsonObject.Parse(args);
            if (name.StartsWith("export")) given["path"] = Path.Combine(_folder, ++_files + (name == "export_pdf" ? ".pdf" : ".svg"));
            if (name == "export") given["format"] = "svg";
            tool.Check(given);
            return tool.Handler(given);
        }

        // ------------------------------------------------------------ which shapes

        [Theory]
        [InlineData("{}", "page")]
        [InlineData("{'range':'page'}", "page")]
        [InlineData("{'range':'all'}", "every page")]
        [InlineData("{'range':'selection'}", "logo")]
        [InlineData("{'range':'selection','name':'plate'}", "plate")]
        [InlineData("{'name':'plate'}", "plate")]
        [InlineData("{'index':2}", "logo")]
        [InlineData("{'indices':[2,1]}", "logo plate")]
        [InlineData("{'all':true}", "plate logo")]
        [InlineData("{'layer':'Cut'}", "hole slot")]
        [InlineData("{'layer':'Cut','all':false}", "hole slot")]
        [InlineData("{'layer':'Cut','index':2}", "slot")]
        [InlineData("{'all':false}", "page")]
        public void What_a_call_names_is_all_that_goes_out(string args, string what)
        {
            foreach (var tool in new[] { "export_svg", "export", "export_pdf" })
            {
                _fake.Selected.Clear();
                _fake.Selected.Add(Shape("logo"));
                Call(tool, args.Replace('\'', '"'));
                Assert.Equal("Front: " + what, _written.Last());
                Assert.Equal("logo", Selected()); // as it was
            }
        }

        [Theory]
        [InlineData("page")]
        [InlineData("all")]
        public void Two_things_at_once_are_neither(string range)
        {
            foreach (var named in new[] { "\"name\":\"plate\"", "\"layer\":\"Cut\"", "\"indices\":[1]", "\"all\":true" })
                Assert.Contains("'range' is '" + range + "', and the call names shapes or a layer too",
                    Assert.Throws<ToolArgumentException>(() => Call("export_svg", "{\"range\":\"" + range + "\"," + named + "}")).Message);
            Assert.Empty(_written);
            Assert.Equal("'range' must be 'page', 'all' or 'selection'.",
                Assert.Throws<ToolArgumentException>(() => Call("export_svg", "{\"range\":\"pages\"}")).Message);
        }

        [Fact]
        public void What_was_selected_is_so_again_after_a_failure_too()
        {
            _fake.Selected.Add(Shape("logo"));
            _onExport = () => throw new InvalidOperationException("the disk is full");
            Assert.ThrowsAny<Exception>(() => Call("export_svg", "{\"layer\":\"Cut\"}"));
            Assert.Equal("logo", Selected());

            _onExport = () => { };
            _fake.Selected.Clear();
            Call("export_svg", "{\"layer\":\"Cut\"}");
            Assert.Equal("", Selected());
        }

        [Fact]
        public void What_CorelDRAW_would_leave_out_is_told_and_nothing_is_written()
        {
            _fake.Selected.Add(Shape("logo"));
            _locked.Add(Shape("slot"));
            Shape("slot").Locked = true;
            var failed = Assert.Throws<InvalidOperationException>(() => Call("export_svg", "{\"layer\":\"Cut\"}")).Message;
            Assert.Contains("CorelDRAW selects 1 of the 2 shapes, and nothing else would go out: 1 of them is locked or hidden", failed);
            Assert.Empty(_written);
            Assert.Equal("logo", Selected());

            // An effect goes with its shape though it is no part of the selection; whether it is one, only the asker knows.
            Shape("slot").Locked = false;
            Assert.Equal("CorelDRAW takes 1 of the 2 shapes and leaves out 'slot'. An effect goes out with the shape it is on; " +
                         "anything else of them is missing.", Call("export_svg", "{\"layer\":\"Cut\"}")["leftOut"].AsString());
            Assert.Equal("Front: hole", _written.Single());
            Assert.Null(Call("export_svg", "{\"name\":\"logo\"}")["leftOut"]);

            // With none of them there is nothing to write at all.
            _locked.Add(Shape("hole"));
            Assert.Contains("CorelDRAW selects 0 of the 2 shapes, and nothing else would go out.",
                Assert.Throws<InvalidOperationException>(() => Call("export_svg", "{\"layer\":\"Cut\"}")).Message);
        }

        [Fact]
        public void No_tool_takes_an_empty_name_or_an_index_of_0_for_none()
        {
            var taken = new List<string>();
            var looked = 0;
            foreach (var tool in _registry.List())
                foreach (var key in ((JsonObject)tool.InputSchema["properties"]).Keys)
                {
                    var counted = key == "index" || key.EndsWith("Index");
                    if (!counted && !key.EndsWith("Name") &&
                        !new[] { "name", "type", "layer", "group", "page" }.Contains(key)) continue;
                    looked++;
                    // All it can't do without is given, so that nothing but the empty one is refused.
                    var given = new JsonObject();
                    foreach (var asked in (tool.InputSchema["required"] as JsonArray ?? new JsonArray()).Select(one => one.AsString()))
                    {
                        var kind = tool.InputSchema["properties"][asked]["type"]?.AsString();
                        given[asked] = kind == "string" ? "x" : kind == "boolean" ? true : kind == "array" ? new JsonArray() : (JsonValue)1;
                    }
                    given[key] = counted ? (JsonValue)0 : "";
                    try
                    {
                        tool.Check(given);
                        taken.Add(tool.Name + "." + key);
                    }
                    catch (ToolArgumentException) { }
                }
            Assert.True(looked > 250, looked + " looked at");
            // What these mean by it is no choice of a shape, a layer or a page.
            Assert.Equal(new[] { "add_guide.type", "create_connector.type", "create_dimension.type", "delete_guides.type",
                                 "list_guides.type", "set_object_name.name" }, taken);
        }

        [Theory]
        [InlineData("args")]
        [InlineData("parameters")]
        public void An_operation_of_a_batch_says_nothing_that_would_be_passed_over(string wrong)
        {
            var args = JsonObject.Parse("{\"operations\":[{\"tool\":\"set_fill_color\",\"" + wrong + "\":{\"name\":\"logo\"}," +
                                        "\"arguments\":{\"color\":\"#FF0000\"}}]}");
            Assert.True(_registry.TryGet("batch", out var batch));
            Assert.Equal("'batch' has no argument '" + wrong + "' in 'operations' 1; it takes tool, arguments, groupAs. Nothing was done.",
                Assert.Throws<ToolArgumentException>(() => batch.Check(args)).Message);
        }

        // ------------------------------------------------------------ which page

        [Theory]
        [InlineData("2", "Back: page")]
        [InlineData("\"2\"", "Back: page")]
        [InlineData("\" back \"", "Back: page")]
        [InlineData("2, \"name\":\"address\"", "Back: address")]
        [InlineData("2, \"layer\":\"Layer 1\"", "Back: address")]
        [InlineData("\"Front\"", "Front: page")]
        public void Another_page_goes_out_and_the_active_one_stays_it(string page, string what)
        {
            _fake.Selected.Add(Shape("logo"));
            foreach (var tool in new[] { "export_svg", "export", "export_pdf" })
            {
                _turned = 0;
                Call(tool, "{\"page\":" + page + "}");
                Assert.Equal(what, _written.Last());
                Assert.Equal((0, "logo"), (_active, Selected()));
                Assert.Equal(what.StartsWith("Back") ? 2 : 0, _turned); // there and back, or not at all
            }
        }

        [Fact]
        public void The_page_is_turned_back_after_a_failure_and_told_where_it_can_not_be()
        {
            _onExport = () => throw new InvalidOperationException("the disk is full");
            Assert.ThrowsAny<Exception>(() => Call("export_svg", "{\"page\":2}"));
            Assert.Equal(0, _active);
            Assert.Empty(Notes.Take());

            _onExport = () => _turns = false;
            Call("export_svg", "{\"page\":2}");
            Assert.Contains("set_active_page", Assert.Single(Notes.Take()));
        }

        [Fact]
        public void A_page_that_is_not_there_is_refused_with_those_that_are()
        {
            Assert.Equal("There is no page '3': the document has 1 'Front', 2 'Back'.",
                Assert.Throws<ToolArgumentException>(() => Call("export_svg", "{\"page\":3}")).Message);
            Assert.Contains("leave one out",
                Assert.Throws<ToolArgumentException>(() => Call("export_svg", "{\"page\":2,\"range\":\"all\"}")).Message);
            Assert.Empty(_written);
        }

        [Fact]
        public void What_is_on_another_page_or_layer_is_listed_without_going_there()
        {
            string Names(JsonValue said) => string.Join(" ", ((JsonArray)said["shapes"]).Select(one => one["name"].AsString()));
            Assert.Equal("plate logo", Names(Call("list_shapes")));
            Assert.Equal("hole slot", Names(Call("list_shapes", "{\"layer\":\"Cut\"}")));
            Assert.Equal("address", Names(Call("list_shapes", "{\"page\":\"Back\"}")));
            Assert.Equal(1, Call("list_layers", "{\"page\":2}")["layers"].Count);
            Assert.Equal(2, Call("list_layers")["layers"].Count);
            Assert.Equal(0, _active);
            Assert.False(_registry.TryGet("create_rectangle", out var drawing) && ((JsonObject)drawing.InputSchema["properties"]).ContainsKey("page"));
        }
    }
}
