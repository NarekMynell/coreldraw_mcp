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
    /// <summary>What the drawing tools ask of CorelDRAW, and what they say came of it.</summary>
    [Collection("corel thread")]
    public sealed class DrawingToolsTests
    {
        private readonly FakeCorel _fake = new FakeCorel();
        private readonly ToolRegistry _registry;

        public DrawingToolsTests(CorelThread thread)
        {
            thread.Use(_fake);
            HostContext.Settings = new HostSettings();
            _registry = ToolCatalog.Build();
        }

        // ------------------------------------------------------------ cutting and joining

        [Fact]
        public void The_first_shape_cuts_every_other_and_then_goes()
        {
            var plates = new List<corel.Shape>();
            _fake.Rectangle(0, 0, 10, 10, ("Trim", given => given[0]));
            plates.Add(_fake.Rectangle(5, 0, 30, 20));
            plates.Add(_fake.Rectangle(5, 40, 50, 20));

            var said = Call("trim_shapes", ("indices", new JsonArray(1, 2, 3)));

            Assert.Equal(new[] { "shape1.Trim(shape2, True, False)", "shape1.Trim(shape3, True, False)", "shape1.Delete()" },
                _fake.Calls.Where(call => call.StartsWith("shape1.")));
            Assert.Equal(2, Number(said["cut"]));
            Assert.Equal(new[] { 30.0, 50 }, ((JsonArray)said["results"]).Select(one => Number(one["width"])));
            Assert.Equal(new[] { 2.0, 3 }, ((JsonArray)said["results"]).Select(one => Number(one["index"])));
            Assert.Null(said["note"]);
        }

        [Fact]
        public void A_shape_the_cut_leaves_nothing_of_is_told()
        {
            _fake.Rectangle(0, 0, 100, 100); // CorelDRAW gives nothing back
            _fake.Rectangle(5, 5, 10, 10);
            var said = Call("trim_shapes", ("indices", new JsonArray(1, 2)));
            Assert.Equal(0, said["results"].Count);
            Assert.Contains("nothing back for 1 of them", said["note"].AsString());
        }

        [Theory]
        [InlineData("weld_shapes", "Weld")]
        [InlineData("intersect_shapes", "Intersect")]
        public void What_one_step_makes_goes_into_the_next(string tool, string member)
        {
            var whole = _fake.Rectangle(0, 0, 90, 10);
            _fake.Shapes.Clear();
            var half = _fake.Make<corel.Shape>("half", (member, _ => whole));
            _fake.Rectangle(0, 0, 30, 10, (member, _ => half));
            _fake.Rectangle(30, 0, 30, 10);
            _fake.Rectangle(60, 0, 30, 10);

            var said = Call(tool, ("all", true));

            Assert.Contains("shape1." + member + "(shape2, False, False)", _fake.Calls);
            Assert.Contains("half." + member + "(shape3, False, False)", _fake.Calls);
            Assert.Equal(90, Number(said["result"]["width"]));
        }

        [Fact]
        public void Shapes_with_nothing_in_common_are_a_failure()
        {
            _fake.Rectangle(0, 0, 10, 10);
            _fake.Rectangle(50, 0, 10, 10);
            var failed = Assert.Throws<InvalidOperationException>(() => Call("intersect_shapes", ("all", true)));
            Assert.Contains("CorelDRAW made nothing of it (intersect, at shape 2 of 2)", failed.Message);
        }

        [Fact]
        public void One_curve_is_broken_apart_too()
        {
            var parts = new List<corel.Shape> { null, null, null };
            _fake.Rectangle(0, 0, 10, 10);
            _fake.Ranges = shapes => _fake.Range(shapes, ("BreakApartEx", _ => _fake.Range(parts)));
            var said = Call("break_apart_shapes", ("index", 1));
            Assert.Equal(new[] { 1.0, 3 }, new[] { Number(said["brokenApart"]), Number(said["into"]) });
        }

        // ------------------------------------------------------------ where shapes are

        [Fact]
        public void A_position_is_the_bottom_left_corner_whatever_the_document_counts_from()
        {
            _fake.Rectangle(7, 8, 20, 10, ("get_PositionX", _ => 17.0), ("get_PositionY", _ => 13.0));
            var listed = Call("list_shapes")["shapes"][0];
            Assert.Equal(new[] { 7.0, 8 }, new[] { Number(listed["positionX"]), Number(listed["positionY"]) });

            Call("set_shape_position", ("index", 1), ("x", 40), ("y", 50));
            Call("set_shape_size", ("index", 1), ("width", 60), ("height", 30));
            Call("scale_shape", ("index", 1), ("factor", 2));

            Assert.Equal(new[]
            {
                "shape1.SetPositionEx(cdrBottomLeft, 40, 50)", "shape1.SetSizeEx(7, 8, 60, 30)", "shape1.SetSizeEx(17, 13, 40, 20)"
            }, _fake.Calls.Where(call => call.StartsWith("shape1.Set")));
        }

        [Fact]
        public void A_shape_turns_round_its_own_centre_or_the_one_that_is_named()
        {
            _fake.Rectangle(7, 8, 20, 10);
            Call("rotate_shape", ("index", 1), ("angle", 30));
            Call("rotate_shape", ("index", 1), ("angle", 30), ("centerX", 0), ("centerY", 5));
            Assert.Equal(new[] { "shape1.RotateEx(30, 17, 13)", "shape1.RotateEx(30, 0, 5)" },
                _fake.Calls.Where(call => call.StartsWith("shape1.Rotate")));
            Assert.Contains("Give both", Assert.Throws<ToolArgumentException>(
                () => Call("rotate_shape", ("index", 1), ("angle", 30), ("centerX", 4))).Message);
        }

        [Fact]
        public void Where_to_look_is_not_which_to_change()
        {
            _fake.Rectangle(0, 0, 10, 10);
            foreach (var place in new[] { "layer", "group" })
            {
                var refused = Assert.Throws<ToolArgumentException>(
                    () => Call("set_shape_size", (place, "Layer 1"), ("width", 60), ("height", 30)));
                Assert.Contains("only say where to look", refused.Message);
            }
            Assert.DoesNotContain(_fake.Calls, call => call.StartsWith("shape1.Set"));
        }

        // ------------------------------------------------------------ what comes in

        [Fact]
        public void What_came_in_is_told_and_nothing_come_in_is_a_failure()
        {
            var path = Path.GetTempFileName();
            try
            {
                _fake.Imports = _ => _fake.Selected.Add(_fake.Rectangle(3, 4, 120, 80));
                _fake.Selected.Add(_fake.Rectangle(0, 0, 1, 1)); // was selected before
                var said = Call("import_image", ("path", path));
                Assert.Equal(new[] { 1.0, 3, 4, 120, 80 },
                    new[] { "imported", "positionX", "positionY", "width", "height" }.Select(name => Number(said[name])));

                _fake.Imports = _ => { };
                Assert.Contains("Nothing came in from",
                    Assert.Throws<InvalidOperationException>(() => Call("import_svg", ("path", path))).Message);
            }
            finally
            {
                File.Delete(path);
            }
            Assert.Contains("There is no file at",
                Assert.Throws<ToolArgumentException>(() => Call("import_image", ("path", path))).Message);
        }

        // ------------------------------------------------------------ colours

        [Theory]
        [InlineData("gray", "0", "app.CreateGrayColor(0)")]
        [InlineData("gray", "50", "app.CreateGrayColor(128)")]
        [InlineData("gray", "100", "app.CreateGrayColor(255)")]
        [InlineData("cmyk", "0, 80.5, 60%, 10", "app.CreateCMYKColor(0, 81, 60, 10)")]
        [InlineData("color", "#FC0", "app.CreateRGBColor(255, 204, 0)")]
        public void A_colour_is_what_was_said(string argument, string value, string made)
        {
            _fake.Rectangle(0, 0, 10, 10, ("get_Fill", _ => _fake.Make<corel.Fill>("fill")));
            Call("set_fill_color", ("index", 1), (argument, value));
            Assert.Contains(made, _fake.Calls);
        }

        [Fact]
        public void A_gradient_may_be_mixed_as_a_print_shop_does()
        {
            _fake.Rectangle(0, 0, 10, 10, ("get_Fill", _ => _fake.Make<corel.Fill>("fill")));
            Call("set_fill_gradient", ("index", 1), ("from", "0,25,90,20"), ("to", "#C9A227"));
            Call("set_fill_pattern", ("index", 1), ("background", " 5, 0, 0, 0"));
            Assert.Equal(new[] { "app.CreateCMYKColor(0, 25, 90, 20)", "app.CreateRGBColor(201, 162, 39)",
                                 "app.CreateRGBColor(0, 0, 0)", "app.CreateCMYKColor(5, 0, 0, 0)" },
                _fake.Calls.Where(call => call.StartsWith("app.Create")));
            Assert.Equal("Missing colour argument 'to'.",
                Assert.Throws<ToolArgumentException>(() => Call("set_fill_gradient", ("index", 1), ("from", "#000"))).Message);
        }

        [Fact]
        public void A_spot_colour_is_read_with_its_name_and_its_parts()
        {
            var parts = new Dictionary<string, object>
            {
                { "get_RGBRed", 255 }, { "get_RGBGreen", 0 }, { "get_RGBBlue", 128 }, { "get_CMYKCyan", 0 },
                { "get_CMYKMagenta", 100 }, { "get_CMYKYellow", 20 }, { "get_CMYKBlack", 0 }
            };
            corel.Color Copy() => _fake.Make<corel.Color>("copy",
                parts.Select(one => (one.Key, (Func<object[], object>)(_ => one.Value))).ToArray());
            var spot = _fake.Make<corel.Color>("spot", ("get_Type", _ => corel.cdrColorType.cdrColorSpot),
                ("get_IsSpot", _ => true), ("get_Name", _ => "CutContour"), ("get_HexValue", _ => "#FF0080"),
                ("GetCopy", _ => Copy()));
            var fill = _fake.Make<corel.Fill>("fill", ("get_Type", _ => corel.cdrFillType.cdrUniformFill),
                ("get_UniformColor", _ => spot));
            _fake.Rectangle(0, 0, 10, 10, ("get_Fill", _ => fill));

            var said = Call("get_shape_color", ("index", 1)).ToString();

            Assert.Contains("{\"model\":\"Spot\",\"name\":\"CutContour\",\"hex\":\"#FF0080\",\"rgb\":[255,0,128]," +
                            "\"cmyk\":[0,100,20,0]}", said.Replace(" ", ""));
            Assert.Contains("copy.ConvertToRGB()", _fake.Calls);
            Assert.DoesNotContain(_fake.Calls, call => call.StartsWith("spot.Convert")); // the shape's own stays spot
        }

        // ------------------------------------------------------------ the rest

        [Fact]
        public void Effects_that_would_not_go_are_a_failure()
        {
            var left = 2;
            var effects = _fake.Make<corel.Effects>("effects", ("get_Count", _ => left));
            Func<object[], object> clear = _ => { left = 0; return null; };
            _fake.Rectangle(0, 0, 10, 10, ("get_Effects", _ => effects), ("ClearEffect", given => clear(given)));

            var said = Call("clear_effect", ("index", 1));
            Assert.Equal(new[] { 2.0, 0 }, new[] { Number(said["effectsBefore"]), Number(said["effectsLeft"]) });

            clear = _ => throw new InvalidOperationException("the layer is locked");
            Assert.Contains("the layer is locked",
                Assert.Throws<InvalidOperationException>(() => Call("clear_effect", ("index", 1))).Message);
        }

        [Fact]
        public void What_a_tool_sets_does_not_choose_the_shapes()
        {
            for (var i = 1; i <= 2; i++)
            {
                var fill = _fake.Make<corel.Fill>("fill" + i);
                var name = "plate" + i;
                _fake.Rectangle(i * 20, 0, 10, 10, ("get_Fill", _ => fill), ("get_Name", _ => name));
            }
            Call("set_fill_pattern", ("index", 2), ("patternIndex", 7));
            Call("set_fill_postscript", ("name", "plate2"), ("fill", "Bars"));
            Call("set_fill_postscript", ("index", 2), ("fillIndex", 3));
            Call("convert_to_symbol", ("name", "plate2"), ("symbol", "bolt"));
            Assert.Equal(new[]
                {
                    "fill2.ApplyPatternFill(cdrTwoColorPattern, , 7, color, color, False)", "fill2.ApplyPostscriptFill(Bars)",
                    "fill2.ApplyPostscriptFill(3)", "shape2.ConvertToSymbol(bolt)"
                },
                _fake.Calls.Where(call => call.StartsWith("fill") || call.Contains("Symbol")));
        }

        // ------------------------------------------------------------ one shape, wherever it is

        /// <summary>A second layer, "Cut", with shapes of these names.</summary>
        private List<corel.Shape> Beside(params string[] names)
        {
            var there = new List<corel.Shape>();
            foreach (var name in names)
            {
                corel.Shape made = null;
                made = _fake.Rectangle(1, 2, 3, 4, ("get_Name", _ => name), ("Delete", _ => { there.Remove(made); return null; }));
                _fake.Shapes.Remove(made);
                there.Add(made);
            }
            var shapes = _fake.Make<corel.Shapes>("there", ("get_Count", _ => there.Count),
                ("get_Item", given => there[Convert.ToInt32(given[0]) - 1]),
                ("GetEnumerator", _ => ((System.Collections.IEnumerable)there.ToList()).GetEnumerator()));
            _fake.Layers = new[] { _fake.Layers[0], _fake.Make<corel.Layer>("cut", ("get_Name", _ => "Cut"), ("get_Shapes", _ => shapes)) };
            return there;
        }

        [Fact]
        public void One_shape_is_found_on_any_layer_by_its_index_or_its_name()
        {
            Beside("hole", "slot", "slot");
            Assert.Equal("slot", Call("get_shape_info", ("layer", "Cut"), ("index", 2))["name"].AsString());
            Assert.Equal(1, Number(Call("get_shape_info", ("layer", "Cut"), ("name", "hole"))["positionX"]));
            Call("set_shape_position", ("layer", "Cut"), ("name", "slot"), ("x", 7), ("y", 8));
            Assert.Single(_fake.Calls, call => call.EndsWith(".SetPositionEx(cdrBottomLeft, 7, 8)"));
            foreach (var tool in new[] { "get_shape_info", "set_shape_position" })
                Assert.Equal("Say which shape: 'index' or 'name'.", Assert.Throws<ToolArgumentException>(
                    () => Call(tool, ("layer", "Cut"), ("x", 7), ("y", 8))).Message);
        }

        [Fact]
        public void What_is_deleted_is_named_never_what_happens_to_be_selected()
        {
            var there = Beside("hole", "slot", "slot", "text");
            _fake.Selected.Add(there[0]);
            Assert.StartsWith("Say which shapes:", Assert.Throws<ToolArgumentException>(() => Call("delete_shape")).Message);
            Assert.Contains("only say where to look",
                Assert.Throws<ToolArgumentException>(() => Call("delete_shape", ("layer", "Cut"))).Message);
            Assert.Equal(4, there.Count);

            var said = Call("delete_shape", ("layer", "Cut"), ("indices", new JsonArray(4, 1)));
            Assert.Equal((2.0, 2.0), (Number(said["deleted"]), Number(said["remaining"])));
            Assert.Equal(new[] { "slot", "slot" }, there.Select(one => one.Name));
            Call("delete_shape", ("layer", "Cut"), ("all", true));
            Assert.Empty(there);
        }

        [Fact]
        public void An_object_is_given_its_name_by_its_index_too()
        {
            var there = Beside("hole", "slot");
            Call("set_object_name", ("layer", "Cut"), ("index", 2), ("name", "keyhole"));
            Call("set_object_name", ("path", "Cut / hole"), ("name", "eye"));
            Assert.Equal(new[] { "keyhole", "eye" },
                _fake.Calls.Where(call => call.Contains(".set_Name(")).Select(call => call.Split('(', ')')[1]));
            foreach (var given in new[] { new (string, JsonValue)[0], new (string, JsonValue)[] { ("index", 1), ("path", "Cut / hole") } })
                Assert.StartsWith("Say which object: 'index' or 'path'", Assert.Throws<ToolArgumentException>(
                    () => Call("set_object_name", given.Concat(new[] { ("name", (JsonValue)"x") }).ToArray())).Message);
        }

        [Fact]
        public void The_layer_shapes_go_to_is_not_where_they_are_looked_for()
        {
            var there = _fake.Make<corel.Layer>("there", ("get_Name", _ => "Cut"));
            _fake.Layers = new[] { _fake.Layers[0], there };
            _fake.Rectangle(0, 0, 10, 10);
            Assert.Equal(1, Number(Call("move_shapes_to_layer", ("index", 1), ("layer", "Cut"))["moved"]));
            Assert.Contains("shape1.MoveToLayer(there)", _fake.Calls);
        }

        private JsonObject Call(string name, params (string name, JsonValue value)[] given)
        {
            Assert.True(_registry.TryGet(name, out var tool), name);
            var args = new JsonObject();
            foreach (var one in given) args[one.name] = one.value;
            return (JsonObject)tool.Handler(args);
        }

        private static double Number(JsonValue value)
        {
            return value.Value<double>();
        }
    }
}
