using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using CorelMcp;
using CorelMcp.Host;
using CorelMcp.Json;
using CorelMcp.Tools;
using Xunit;
using corel = Corel.Interop.VGCore;

namespace CorelMcpHost.Tests
{
    /// <summary>
    /// Every drawing tool, call by call: what it asks of CorelDRAW and what it answers, as <c>ToolCalls.txt</c> has it. The
    /// calls there were read one by one against Corel's own words on its object model.
    /// </summary>
    [Collection("corel thread")]
    public sealed class ToolCallsTests
    {
        private static readonly string Said =
            Path.Combine(Path.GetDirectoryName(new Uri(typeof(ToolCallsTests).Assembly.CodeBase).LocalPath), "ToolCalls.txt");

        /// <summary>Tools that work with files, or with the server itself: they have tests of their own.</summary>
        private static readonly string[] Elsewhere =
        {
            "batch", "close_document", "create_barcode", "create_document", "export", "export_dxf", "export_pdf",
            "export_png", "export_svg", "import_image", "import_svg", "list_fonts", "open_document", "preview", "run_code", "save_document",
            "save_document_as", "search_api", "server_log", "server_status", "undo"
        };

        private static readonly string[] Selector = { "index", "indices", "name", "type", "all", "layer", "group" };

        private readonly CorelThread _thread;
        private readonly ToolRegistry _registry = ToolCatalog.Build();

        public ToolCallsTests(CorelThread thread)
        {
            _thread = thread;
            HostContext.Settings = new HostSettings();
        }

        [Fact]
        public void Each_tool_asks_of_CorelDRAW_what_is_written_down()
        {
            var expected = File.ReadAllText(Said).Replace("\r\n", "\n");
            var said = new StringBuilder();
            foreach (var line in expected.Split('\n'))
                if (line.Length == 0 || line[0] == '#') said.Append(line + "\n");
                else if (line[0] != ' ') said.Append(line + "\n" + Run(line));
            var now = said.ToString().TrimEnd('\n') + "\n";
            if (now == expected) return;
            var beside = Path.ChangeExtension(Said, ".now.txt");
            File.WriteAllText(beside, now);
            var (old, made) = (expected.Split('\n'), now.Split('\n'));
            var at = Enumerable.Range(0, Math.Min(old.Length, made.Length)).First(i => old[i] != made[i]);
            Assert.Fail("line " + (at + 1) + "\nwritten down: " + old[at] + "\nnow:          " + made[at] + "\nall of it: " + beside);
        }

        /// <summary>
        /// What a call says is done or refused, never passed over: without any one of its arguments it does another thing. And
        /// the arguments it can't do without are the ones the tool says it needs.
        /// </summary>
        [Fact]
        public void Every_argument_has_a_say()
        {
            var heard = new HashSet<string>();
            var idle = new List<string>();
            var needed = new List<string>();
            foreach (var line in Calls())
            {
                var (tool, args) = Parsed(line);
                heard.Add(tool);
                var whole = Run(line);
                if (whole.Contains("  ! ")) continue;
                var required = ((JsonArray)Tool(tool).InputSchema["required"]).Select(one => one.AsString()).ToArray();
                foreach (var name in args.Keys.ToArray())
                {
                    var less = Without(args, name);
                    var said = Run(tool + " " + less);
                    if (said == whole) idle.Add(line + " without " + name);
                    heard.Add(tool + "." + name);
                    if (said.Contains("  ! Missing required argument '" + name + "'") != required.Contains(name)) needed.Add(tool + "." + name);
                }
            }
            Assert.Empty(idle);
            Assert.Empty(needed);
            Assert.All(Elsewhere, one => Tool(one));
            Assert.Empty(from tool in _registry.List()
                         where !Elsewhere.Contains(tool.Name)
                         from name in Own(tool).Select(one => tool.Name + "." + one).Concat(new[] { tool.Name })
                         where !heard.Contains(name)
                         select name);
        }

        /// <summary>A word a tool doesn't know is refused, or taken as it is: never for the one it takes when nothing is said.</summary>
        [Fact]
        public void No_word_is_taken_for_another()
        {
            var taken = new List<string>();
            foreach (var line in Calls())
            {
                var (tool, args) = Parsed(line);
                if (Run(line).Contains("  ! ")) continue;
                foreach (var name in args.Keys.Where(one => args[one].Type == JsonType.String).ToArray())
                {
                    var other = Without(args, name);
                    other[name] = "no such word";
                    var said = Run(tool + " " + other);
                    if (!said.Contains("  ! ") && said == Run(tool + " " + Without(args, name))) taken.Add(line + ": " + name);
                }
            }
            Assert.Empty(taken);
        }

        /// <summary>Which shapes a call is about is heard by every tool that takes a selector: what isn't there is refused.</summary>
        [Fact]
        public void Every_tool_looks_where_it_is_told()
        {
            var deaf = new List<string>();
            var seen = new HashSet<string>();
            foreach (var line in Calls())
            {
                var (name, args) = Parsed(line);
                if (Own(Tool(name)).Length == Known(Tool(name)).Length || Run(line).Contains("  ! ") || !seen.Add(name)) continue;
                var where = name == "move_shapes_to_layer" ? "from" : "layer";
                foreach (var one in new[]
                         {
                             "{\"index\": 99}", "{\"indices\": [1, 99]}", "{\"name\": \"no such\"}", "{\"type\": \"no such\"}",
                             "{\"" + where + "\": \"no such\", \"all\": true}", "{\"group\": \"no such\", \"all\": true}"
                         })
                {
                    var other = JsonObject.Parse(args.ToString());
                    foreach (var key in Selector.Except(new[] { "layer" }).Concat(new[] { "path", where })) other.Remove(key);
                    var asked = JsonObject.Parse(one);
                    foreach (var key in asked.Keys) other[key] = asked[key];
                    if (!Run(name + " " + other).Contains("  ! ")) deaf.Add(name + " " + other);
                }
            }
            Assert.Empty(deaf);
            Assert.True(seen.Count > 50, seen.Count + " tools with a selector");
        }

        // ------------------------------------------------------------ how a call is run

        private static IEnumerable<string> Calls()
        {
            return File.ReadAllLines(Said).Where(line => line.Length > 0 && line[0] != ' ' && line[0] != '#');
        }

        private ToolDescriptor Tool(string name)
        {
            Assert.True(_registry.TryGet(name, out var tool), name);
            return tool;
        }

        private static string[] Known(ToolDescriptor tool)
        {
            return ((JsonObject)tool.InputSchema["properties"]).Keys.ToArray();
        }

        /// <summary>A tool's arguments but for the selector, which all that take one share.</summary>
        private static string[] Own(ToolDescriptor tool)
        {
            var known = Known(tool);
            return Selector.All(known.Contains) ? known.Except(Selector).ToArray() : known;
        }

        private static JsonObject Without(JsonObject args, string name)
        {
            var less = JsonObject.Parse(args.ToString());
            less.Remove(name);
            return less;
        }

        private static (string tool, JsonObject args) Parsed(string line)
        {
            var at = line.IndexOf(' ');
            return at < 0 ? (line, new JsonObject()) : (line.Substring(0, at), JsonObject.Parse(line.Substring(at + 1)));
        }

        /// <summary>A call in a drawing of its own: every method called and property set, and the answer after "=", or the refusal after "!".</summary>
        private string Run(string line)
        {
            var (name, args) = Parsed(line);
            var fake = Drawing();
            _thread.Use(fake);
            string answer;
            try
            {
                var tool = Tool(name);
                tool.Check(args);
                answer = "= " + tool.Handler(args);
            }
            catch (Exception ex) when (ex is ToolArgumentException || ex is InvalidOperationException)
            {
                answer = "! " + ex.Message;
            }
            return string.Concat(fake.Calls.Concat(new[] { answer }).Select(one => "  " + one + "\n"));
        }

        // ------------------------------------------------------------ the drawing

        /// <summary>
        /// Two pages: on the first a plate, a hole, a title and a logo of two shapes on "Layer 1", a slot on "Cut", and two
        /// guides; on the second a note. The hole is selected.
        /// </summary>
        private static FakeCorel Drawing()
        {
            var fake = new FakeCorel { IsDeep = true };
            corel.Shape Made(string name, corel.cdrShapeType type, double x, double y, double width, double height, corel.Text text = null,
                params (string, Func<object[], object>)[] more)
            {
                return fake.Called(name.Length == 0 ? "bare" : name, type, x, y, width, height, text,
                    new (string, Func<object[], object>)[] { ("get_Name", _ => name), ("set_Name", given => name = (string)given[0]) }.Concat(more).ToArray());
            }

            corel.Text Text(string of, string words)
            {
                var story = fake.Make<corel.TextRange>(of + ".Text.Story", ("get_Text", _ => words), ("set_Text", given => words = (string)given[0]));
                return fake.Make<corel.Text>(of + ".Text", ("get_Story", _ => story), ("get_IsArtisticText", _ => of == "title"));
            }

            var plate = Made("plate", corel.cdrShapeType.cdrRectangleShape, 10, 20, 100, 50);
            var hole = Made("hole", corel.cdrShapeType.cdrEllipseShape, 30, 30, 10, 20);
            var title = Made("title", corel.cdrShapeType.cdrTextShape, 10, 80, 60, 10, Text("title", "Steel, steel"));
            var note = Made("note", corel.cdrShapeType.cdrTextShape, 5, 5, 80, 40, Text("note", "Cut from steel"));
            var inside = new[] { Made("mark", corel.cdrShapeType.cdrCurveShape, 120, 20, 30, 30), Made("", corel.cdrShapeType.cdrRectangleShape, 155, 20, 10, 10) };
            var logo = Made("logo", corel.cdrShapeType.cdrGroupShape, 120, 20, 45, 30, null, ("get_Shapes", _ => fake.Holding(inside)));
            corel.Layer cut = null;
            var slot = Made("slot", corel.cdrShapeType.cdrCurveShape, 0, 0, 5, 40, null, ("get_Layer", _ => cut));
            cut = fake.Make<corel.Layer>("cut", ("get_Name", _ => "Cut"), ("get_Visible", _ => true), ("get_Shapes", _ => fake.Holding(new[] { slot })));
            corel.Shape Guide(string called, corel.cdrGuideType type, double x1, double y1, double x2, double y2)
            {
                var guide = fake.Make<corel.Guide>(called + ".Guide", ("get_Type", _ => type), ("get_Point1X", _ => x1), ("get_Point1Y", _ => y1),
                    ("get_Point2X", _ => x2), ("get_Point2Y", _ => y2));
                return fake.Called(called, corel.cdrShapeType.cdrGuidelineShape, x1, y1, x2 - x1, y2 - y1, null, ("get_Name", _ => ""), ("get_Guide", _ => guide));
            }
            var guides = new[]
            {
                Guide("level", corel.cdrGuideType.cdrHorizontalGuide, 0, 50, 210, 50), Guide("upright", corel.cdrGuideType.cdrVerticalGuide, 40, 0, 40, 297)
            };
            fake.Shapes.Clear();
            fake.Shapes.AddRange(new[] { plate, hole, title, logo });
            fake.Layers = new[] { fake.Layers[0], cut };
            fake.Selected.Add(hole);

            var (front, answers) = (fake.Doc.ActivePage, fake.Answers);
            var back = fake.Make<corel.Page>("back", ("get_Name", _ => "Back"), ("get_Index", _ => 2), ("get_SizeWidth", _ => 90.0), ("get_SizeHeight", _ => 50.0),
                ("get_Shapes", _ => fake.Holding(new[] { note })));
            fake.Master = fake.Make<corel.Page>("master", ("get_Shapes", _ => fake.Holding(new corel.Shape[0])));
            answers["pages.get_Count"] = _ => 2;
            answers["pages.get_Item"] = given => (int)given[0] == 1 ? front : back;
            answers["page.get_Shapes"] = _ => fake.Holding(fake.Shapes.Concat(guides).ToList());
            answers["doc.get_Unit"] = _ => corel.cdrUnit.cdrMillimeter;

            // What comes of several shapes together.
            answers["range.Clone"] = answers["range.BreakApartEx"] = _ => fake.Range(new List<corel.Shape> { slot, plate });
            answers["range.Group"] = _ => logo;
            answers["range.Combine"] = _ => slot;
            answers["range.ConvertToSymbol"] = given => slot;
            answers["slot.Symbol.Definition.get_Name"] = _ => "bolt (2)";
            answers["plate.Weld"] = answers["plate.Intersect"] = _ => hole;
            answers["hole.Weld"] = answers["hole.Trim"] = answers["plate.Trim"] = _ => slot;

            // The arrowheads, the plate's outline with two of them, and shapes filled in every way.
            var heads = Enumerable.Range(1, 3).Select(i => fake.Make<corel.ArrowHead>("head" + i,
                ("get_Index", _ => i), ("get_Name", _ => "Arrowhead " + i), ("get_DisplayName", _ => new[] { "Open", "Filled", "Round" }[i - 1]))).ToArray();
            answers["app.get_ArrowHeads"] = _ => fake.Make<corel.ArrowHeads>("heads", ("get_Count", __ => 3), ("get_Item", given => heads[(int)given[0] - 1]));
            foreach (var one in new[] { "plate", "hole" }) answers[one + ".Outline.get_Type"] = _ => corel.cdrOutlineType.cdrOutline;
            answers["plate.Outline.get_Width"] = _ => 0.5;
            answers["plate.Outline.get_StartArrow"] = _ => heads[2];
            answers["plate.Outline.get_EndArrow"] = _ => heads[1];
            answers["plate.Outline.get_MiterLimit"] = _ => 45.0;
            answers["plate.Fill.get_Type"] = _ => corel.cdrFillType.cdrUniformFill;
            answers["hole.Fill.get_Type"] = _ => corel.cdrFillType.cdrFountainFill;
            answers["title.Fill.get_Type"] = _ => corel.cdrFillType.cdrPatternFill;
            answers["mark.Fill.get_Type"] = _ => corel.cdrFillType.cdrTextureFill;
            answers["bare.Fill.get_Type"] = _ => corel.cdrFillType.cdrPostscriptFill;
            answers["hole.Fill.Fountain.get_Angle"] = _ => 90.0;
            answers["hole.Fill.Fountain.get_MidPoint"] = _ => 50;
            answers["plate.CopyPropertiesFrom"] = _ => true;

            // What is drawn joins the others on "Layer 1".
            foreach (var (maker, type) in new[]
                     {
                         ("CreateRectangle", corel.cdrShapeType.cdrRectangleShape), ("CreateEllipse", corel.cdrShapeType.cdrEllipseShape),
                         ("CreateLineSegment", corel.cdrShapeType.cdrCurveShape), ("CreatePolygon2", corel.cdrShapeType.cdrPolygonShape),
                         ("CreateSpiral", corel.cdrShapeType.cdrCurveShape), ("CreateGridBoxes", corel.cdrShapeType.cdrGroupShape),
                         ("CreateParagraphText", corel.cdrShapeType.cdrTextShape), ("CreateConnectorEx", corel.cdrShapeType.cdrConnectorShape),
                         ("CreateRightAngleConnector", corel.cdrShapeType.cdrConnectorShape),
                         ("CreateLinearDimension", corel.cdrShapeType.cdrLinearDimensionShape),
                         ("CreateAngularDimension", corel.cdrShapeType.cdrLinearDimensionShape)
                     })
                answers["layer." + maker] = _ => Made("made", type, 1, 2, 3, 4);

            // Colours with names: one of the drawing's own, and a palette that is loaded.
            fake.Own = fake.Palette("Document palette", "Dieline");
            fake.Palettes.Add(fake.Palette("PANTONE Solid Coated", "PANTONE 286 C", "PANTONE Black C"));

            // The plate is a frame with the slot in it, the title an instance of a symbol.
            foreach (var one in new[] { "hole", "title", "logo", "mark", "bare", "slot", "note", "level", "upright" }) answers[one + ".get_PowerClip"] = _ => null;
            answers["plate.get_PowerClip"] = _ => fake.Make<corel.PowerClip>("plate.PowerClip", ("get_Shapes", __ => fake.Holding(new[] { slot })));
            foreach (var one in new[] { "plate", "hole", "logo" }) answers[one + ".get_Symbol"] = _ => null;
            return fake;
        }
    }
}
