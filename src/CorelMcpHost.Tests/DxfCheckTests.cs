using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using CorelMcp;
using CorelMcp.Host;
using CorelMcp.Json;
using CorelMcp.Tools;
using Xunit;

namespace CorelMcpHost.Tests
{
    /// <summary>What a cutting table would trip over is told, and a clean file passes with its true sizes.</summary>
    public sealed class DxfCheckTests : IDisposable
    {
        private readonly string _path = Path.Combine(Path.GetTempPath(), "CorelMcpTests-" + Guid.NewGuid().ToString("N") + ".dxf");

        public void Dispose()
        {
            File.Delete(_path);
        }

        [Fact]
        public void A_clean_plate_passes_with_its_true_sizes()
        {
            var said = Checked(Rectangle(0, 0, 200, 100) + Circle(20, 20, 9) + Circle(180, 80, 9), thickness: 10);
            Assert.True(said["clean"].Value<bool>());
            Assert.Equal(new[] { 200.0, 100, 1, 2, 18 }, Numbers(said, "widthMm", "heightMm", "pieces", "holes", "narrowestHoleMm"));
            Assert.Equal(0.71, Number(said["cutMetres"]), 2); // 0.6 and two circles of 56.5 mm
            Assert.Equal("mm 2000", said["unit"].AsString() + " " + said["version"].AsString());
            Assert.Equal(3, Number(said["layers"]["0"]));
            foreach (var nothing in new[] { "problems", "tooThin", "notes", "notCut" }) Assert.Null(said[nothing]);
        }

        [Fact]
        public void Loose_lines_are_joined_whatever_their_order_and_direction()
        {
            var said = Checked(Line(0, 0, 50, 0) + Line(50, 30, 50, 0) + Line(0, 30, 0, 0) + Line(0, 30.02, 50, 30));
            Assert.True(said["clean"].Value<bool>());
            Assert.Equal(1, Number(said["pieces"]));
        }

        [Fact]
        public void An_open_contour_is_told_with_its_ends()
        {
            var said = Checked(Line(0, 0, 50, 0) + Line(50, 0, 50, 30) + Line(50, 30, 0, 30) + Line(0, 30, 0, 0.5));
            Assert.Equal("open contour: from (0, 0) to (0, 0.5), 0.5 mm apart, 159.5 mm long", Only(said, "problems"));
            Assert.Equal(0, Number(said["pieces"]));
        }

        [Fact]
        public void Of_many_open_ones_five_are_written_out()
        {
            var said = Checked(string.Concat(Enumerable.Range(0, 12).Select(i => Line(0, i * 5, 40, i * 5))));
            Assert.Equal(6, said["problems"].Count);
            Assert.Equal("7 more open contours", Texts(said, "problems").Last());
        }

        [Fact]
        public void A_line_on_another_is_cut_twice()
        {
            var said = Checked(Rectangle(0, 0, 50, 30) + Line(10, 0, 40, 0));
            Assert.Contains(Texts(said, "problems"), one => one.StartsWith("30 mm of lines lie on other lines, cut twice: near "));
            said = Checked(Rectangle(0, 0, 50, 30) + Rectangle(0, 0, 50, 30));
            Assert.Contains(Texts(said, "problems"), one => one.StartsWith("160 mm of lines"));
        }

        [Fact]
        public void Contours_that_cross_or_share_an_edge_are_told()
        {
            Assert.Contains("contours cross or touch at", Only(Checked(Rectangle(0, 0, 50, 30) + Circle(50, 15, 5)), "problems"));
            Assert.Contains("30 mm of lines lie on other lines",
                Texts(Checked(Rectangle(0, 0, 50, 30) + Rectangle(50, 0, 50, 30)), "problems")[0]);
            // One that crosses itself.
            Assert.Equal("contours cross or touch at (25, 15)",
                Only(Checked(Outline(new[] { (0.0, 0.0, 0.0), (50, 30, 0), (50, 0, 0), (0, 30, 0) })), "problems"));
        }

        [Fact]
        public void Long_slanting_lines_are_seen_to_cross_among_short_ones()
        {
            var small = string.Concat(Enumerable.Range(0, 300).Select(i => Circle(i * 7, -50, 2)));
            var said = Checked(small + Line(0, 0, 2000, 1500) + Line(0, 1500, 2000, 0.3));
            Assert.Contains(Texts(said, "problems"), one => one == "contours cross or touch at (1000.1, 750.1)");
        }

        [Fact]
        public void Lines_that_cross_anywhere_at_any_angle_are_seen()
        {
            var random = new Random(7);
            var small = string.Concat(Enumerable.Range(0, 20).Select(i => Circle(i * 7, -500, 2)));
            for (var i = 0; i < 150; i++)
            {
                double x = 300 * random.NextDouble(), y = 300 * random.NextDouble(), angle = Math.PI * random.NextDouble();
                string Through(double turned)
                {
                    double before = 5 + random.Next(100), after = 5 + random.Next(100);
                    return Line(x - before * Math.Cos(turned), y - before * Math.Sin(turned),
                                x + after * Math.Cos(turned), y + after * Math.Sin(turned));
                }
                var said = Checked(small + Through(angle) + Through(angle + 0.2 + 2.7 * random.NextDouble()));
                Assert.Contains(Texts(said, "problems"), one => one.StartsWith("contours cross or touch at"));
            }
        }

        [Fact]
        public void Three_ends_in_one_place_are_a_guess()
        {
            var said = Checked(Rectangle(0, 0, 50, 30) + Line(80, 0, 90, 0) + Line(90, 0, 90, 9) + Line(90, 0, 99, 0));
            Assert.Contains(Texts(said, "problems"), one => one.StartsWith("more than two lines meet at (90, 0)"));
        }

        [Fact]
        public void Text_and_fills_are_no_cut_unless_they_lie_on_a_layer_of_marks()
        {
            var words = Entity("TEXT", "MARK", (10, 5), (20, 5), (40, 5), (1, "P12"));
            var said = Checked(Rectangle(0, 0, 50, 30, "CUT") + words + Entity("HATCH", "CUT", (10, 0), (20, 0)));
            Assert.Equal(new[] { "1 hatch on layer CUT", "1 text on layer MARK" },
                Texts(said, "problems").Select(one => one.Split(':')[0]));
            said = Checked(Rectangle(0, 0, 50, 30, "CUT") + words, cut: new[] { "cut" });
            Assert.True(said["clean"].Value<bool>());
            Assert.Equal(1, Number(said["notCut"]));
        }

        [Fact]
        public void Another_unit_than_the_one_asked_for_is_told()
        {
            Assert.Equal("the file says its unit is in, not mm", Only(Checked(Rectangle(0, 0, 50, 30), units: 1), "problems"));
            Assert.Equal("the file says its unit is no. 13, not mm", Only(Checked(Rectangle(0, 0, 50, 30), units: 13), "problems"));
        }

        [Fact]
        public void One_that_could_name_its_unit_and_does_not_must_be_measured()
        {
            var plate = Rectangle(0, 0, 50, 30);
            var said = Checked(plate, units: null);
            Assert.Equal("the file names no unit: its numbers are read as mm, and only 'size' can tell that they are",
                Only(said, "problems"));
            Assert.Equal("null", said["unit"].ToString());
            foreach (var proven in new[]
                     {
                         Checked(plate, units: 0, size: (50, 30)), Checked(plate, units: null, drawn: (50, 30)),
                         Checked(plate, units: null, year: "AC1009") // that one can't
                     })
            {
                Assert.True(proven["clean"].Value<bool>());
                Assert.Equal("the file names no unit: its numbers are read as mm", Only(proven, "notes"));
            }
        }

        [Fact]
        public void What_is_not_as_planned_is_told()
        {
            var plate = Rectangle(0, 0, 200, 100) + Circle(20, 20, 9);
            Assert.True(Checked(plate, size: (100, 200.2), pieces: 1, holes: 1)["clean"].Value<bool>());
            Assert.Equal(new[] { "it measures 200 x 100 mm, not 210.5 x 100", "1 piece, not 2", "1 hole, not 0" },
                Texts(Checked(plate, size: (210.5, 100), pieces: 2, holes: 0), "problems"));
        }

        [Fact]
        public void One_in_another_unit_that_was_asked_for_is_measured_in_mm()
        {
            var said = Checked(Rectangle(0, 0, 10, 4) + Circle(5, 2, 0.5), units: 1, unit: "in", thickness: 12.7);
            Assert.True(said["clean"].Value<bool>());
            Assert.Equal(new[] { 254, 101.6, 25.4 }, Numbers(said, "widthMm", "heightMm", "narrowestHoleMm"));
        }

        [Fact]
        public void One_at_a_wrong_scale_is_told_and_another_difference_is_noted()
        {
            var plate = Rectangle(0, 0, 200, 100);
            Assert.Null(Checked(plate, drawn: (200.1, 99.9))["notes"]);
            Assert.Equal("not at true size: it measures 200 x 100 mm, what is drawn 5080 x 2540",
                Only(Checked(plate, drawn: (5080, 2540)), "problems"));
            var wider = Checked(plate, drawn: (150, 100)); // a frame's contents run on past it
            Assert.True(wider["clean"].Value<bool>());
            Assert.Equal("it measures 200 x 100 mm, what is drawn 150 x 100: look why", Only(wider, "notes"));
            Assert.Contains("not at true size", // a line has a length alone
                Texts(Checked(Line(0, 0, 254, 0), drawn: (10, 0)), "problems").Last());
        }

        [Fact]
        public void A_plate_too_thick_for_its_holes_and_webs()
        {
            var drawing = Rectangle(0, 0, 100, 50) + Circle(20, 25, 4) + Circle(30, 25, 4) + Circle(95, 25, 4.5);
            var said = Checked(drawing, thickness: 8); // a hole as wide as the plate is thick will do
            Assert.False(said["clean"].Value<bool>());
            Assert.Null(said["problems"]);
            Assert.StartsWith("2 webs thinner than the 8 mm plate, from 0.5 mm: at (99.5, 25)", Only(said, "tooThin"));
            said = Checked(drawing, thickness: 10);
            Assert.StartsWith("3 holes narrower than the 10 mm plate, from 8 mm: at ", Texts(said, "tooThin")[0]);
            Assert.True(Checked(Rectangle(0, 0, 100, 50) + Circle(20, 25, 5), thickness: 10)["clean"].Value<bool>());
        }

        [Fact]
        public void The_middle_of_a_letter_comes_loose()
        {
            var letter = Rectangle(0, 0, 100, 100) + Circle(50, 50, 30) + Circle(50, 50, 10);
            var said = Checked(letter);
            Assert.False(said["clean"].Value<bool>());
            Assert.StartsWith("1 piece inside a hole, loose once it is cut: at (50, 50); a letter's", Only(said, "problems"));
            Assert.Equal(new[] { 2.0, 1 }, Numbers(said, "pieces", "holes"));
            Assert.Equal(new[] { "100 x 100", "20 x 20" }, Texts(said, "pieceSizesMm"));

            said = Checked(letter, pieces: 2); // a part nested there, and counted
            Assert.True(said["clean"].Value<bool>());
            Assert.Equal("1 piece inside a hole, loose once it is cut: at (50, 50)", Only(said, "notes"));
            Assert.Equal(2, Checked(letter, pieces: 1)["problems"].Count);
        }

        [Fact]
        public void Pieces_of_one_size_are_counted_together()
        {
            var said = Checked(string.Concat(Enumerable.Range(0, 4).Select(i => Rectangle(i * 60, 0, 50, 30))) + Circle(400, 0, 9));
            Assert.Equal(new[] { "50 x 30 (4)", "18 x 18" }, Texts(said, "pieceSizesMm"));
        }

        [Fact]
        public void A_line_without_a_length_and_an_empty_drawing()
        {
            Assert.Equal("1 line without a length", Only(Checked(Rectangle(0, 0, 50, 30) + Line(5, 5, 5, 5)), "problems"));
            Assert.Equal("there is nothing to cut in it", Only(Checked(""), "problems"));
        }

        [Fact]
        public void Bulges_splines_ellipses_and_arcs_have_their_true_sizes()
        {
            var slot = Checked(Outline(new[] { (0.0, 0.0, 0.0), (40, 0, 1), (40, 20, 0), (0, 20, 1) }));
            Assert.Equal(new[] { 60.0, 20, 0.14 }, Numbers(slot, "widthMm", "heightMm", "cutMetres"));

            var half = Math.Sqrt(2) / 2;
            var around = new[]
            {
                (1, 0, 1), (1, 1, half), (0, 1, 1), (-1, 1, half), (-1, 0, 1), (-1, -1, half), (0, -1, 1), (1, -1, half), (1, 0, 1)
            };
            var knots = new[] { 0, 0, 0, 1, 1, 2, 2, 3, 3, 4, 4, 4 };
            var spline = Entity("SPLINE", "0", new (int, object)[] { (70, 9), (71, 2) }
                .Concat(knots.Select(knot => (40, (object)knot))).Concat(around.Select(one => (41, (object)one.Item3)))
                .Concat(around.SelectMany(one => new (int, object)[] { (10, one.Item1 * 25), (20, one.Item2 * 25) })).ToArray());
            var circle = Checked(spline);
            Assert.True(circle["clean"].Value<bool>());
            Assert.Equal(new[] { 50.0, 50, 0.16 }, Numbers(circle, "widthMm", "heightMm", "cutMetres"));

            var ellipse = Checked(Entity("ELLIPSE", "0", (10, 100), (20, 50), (11, 0), (21, 30), (40, 0.5), (41, 0), (42, Math.PI * 2)));
            Assert.True(ellipse["clean"].Value<bool>());
            Assert.Equal(new[] { 30.0, 60 }, Numbers(ellipse, "widthMm", "heightMm"));

            var halves = Entity("ARC", "0", (10, 0), (20, 0), (40, 10), (50, 90), (51, 270)) +
                         Entity("ARC", "0", (10, 0), (20, 0), (40, 10), (50, 270), (51, 90));
            var joined = Checked(halves);
            Assert.True(joined["clean"].Value<bool>());
            Assert.Equal(new[] { 20.0, 20, 1 }, Numbers(joined, "widthMm", "heightMm", "pieces"));
        }

        [Fact]
        public void An_old_polyline_is_read_without_the_frame_it_was_drawn_on()
        {
            string Corner(double x, double y, int flags = 0) => Entity("VERTEX", "0", (10, x), (20, y), (70, flags));
            var said = Checked(Entity("POLYLINE", "0", (66, 1), (70, 1)) + Corner(0, 0) + Corner(300, 300, 16) + Corner(40, 0) +
                               Corner(40, 25) + Corner(0, 25) + Entity("SEQEND", "0"));
            Assert.True(said["clean"].Value<bool>());
            Assert.Equal(new[] { 40.0, 25 }, Numbers(said, "widthMm", "heightMm"));
        }

        [Fact]
        public void What_faces_down_is_mirrored()
        {
            // Drawn from below: its x runs the other way, so it meets the line that closes it.
            var down = Entity("LWPOLYLINE", "0", (90, 4), (70, 0), (230, -1), (10, -50), (20, 0), (10, 0), (20, 0), (10, 0),
                (20, 30), (10, -50), (20, 30));
            var said = Checked(down + Line(50, 0, 50, 30));
            Assert.True(said["clean"].Value<bool>());
            Assert.Equal(1, Number(said["pieces"]));
        }

        [Fact]
        public void A_block_is_read_where_it_is_put()
        {
            var block = "0\nBLOCK\n8\n0\n2\nHOLES\n10\n0\n20\n0\n" + Circle(10, 0, 4) + "0\nENDBLK\n";
            var put = Entity("INSERT", "CUT", (2, "HOLES"), (10, 50), (20, 25), (41, -1), (50, 90), (70, 2), (44, 20));
            var said = Checked(Rectangle(0, 0, 100, 50) + put, blocks: block);
            Assert.True(said["clean"].Value<bool>());
            Assert.Equal(2, Number(said["holes"]));
            Assert.Equal(new[] { 1.0, 2 }, Numbers((JsonObject)said["layers"], "0", "CUT"));
            Assert.Contains("block that isn't in the file",
                Texts(Checked(Entity("INSERT", "0", (2, "GONE"), (10, 0), (20, 0))), "problems")[0]);
        }

        [Fact]
        public void A_layers_letters_an_older_file_spells_out_are_read()
        {
            var said = Checked(Rectangle(0, 0, 50, 30, @"\U+053F\U+057F\U+0580"));
            Assert.Equal(1, Number(said["layers"]["Կտր"]));
        }

        [Fact]
        public void A_large_file_takes_seconds()
        {
            var many = new StringBuilder();
            for (var i = 0; i < 90; i++)
                for (var j = 0; j < 90; j++) many.Append(Circle(i * 30, j * 30, 10));
            var from = System.Diagnostics.Stopwatch.StartNew();
            var said = Checked(Rectangle(-50, -50, 2800, 2800) + many, thickness: 5);
            Assert.True(said["clean"].Value<bool>());
            Assert.Equal(8100, Number(said["holes"]));
            Assert.InRange(from.Elapsed.TotalSeconds, 0, 20);
        }

        [Theory]
        [InlineData("AutoCAD Binary DXF\r\n\x1a\0", "a binary DXF")]
        [InlineData("%PDF-1.7\n1 0 obj\n", "is no DXF group code")]
        [InlineData("", "no DXF section")]
        [InlineData("0\nSECTION\n2\nENTITIES\n0\nCIRCLE\n10\nleft\n20\n0\n40\n5\n0\nENDSEC\n0\nEOF\n", "\"left\" stands where a number")]
        public void What_is_no_dxf_says_why(string content, string why)
        {
            File.WriteAllText(_path, content, Encoding.ASCII);
            Assert.Contains(why, Assert.Throws<InvalidDataException>(() => DxfCheck.Of(_path, new DxfPlan())).Message);
        }

        // ------------------------------------------------------------ the tool

        [Fact]
        public void The_tool_says_the_same_of_any_file()
        {
            Write(Rectangle(0, 0, 50, 30, "CUT") + Circle(25, 15, 2, "CUT") + Line(0, 0, 9, 9, "MARK"));
            var said = Call(new JsonObject { ["path"] = _path, ["thickness"] = 5, ["cutLayers"] = " cut , holes" });
            Assert.StartsWith("1 hole narrower than the 5 mm plate, from 4 mm: at (25, 15)", Only(said, "tooThin"));
            Assert.Equal(1, Number(said["notCut"]));

            said = Call(new JsonObject
            {
                ["path"] = _path, ["cutLayers"] = "CUT", ["size"] = "30 × 50.5 mm", ["pieces"] = 1, ["holes"] = 2
            });
            Assert.Equal(new[] { "it measures 50 x 30 mm, not 30 x 50.5", "1 hole, not 2" }, Texts(said, "problems"));
        }

        [Fact]
        public void What_it_is_asked_wrongly_is_said_plainly()
        {
            Assert.Contains("There is no file at",
                Assert.Throws<ToolArgumentException>(() => Call(new JsonObject { ["path"] = _path })).Message);
            File.WriteAllText(_path, "%PDF-1.7\n1 0 obj\n");
            Assert.Contains("can't be read as a DXF: \"%PDF-1.7\" is no DXF group code.",
                Assert.Throws<ToolArgumentException>(() => Call(new JsonObject { ["path"] = _path })).Message);
            foreach (var (name, value) in new (string, JsonValue)[]
                         { ("thickness", -1), ("size", "600"), ("size", "60,5x20"), ("pieces", -1), ("holes", "two") })
                Assert.Contains("'" + name + "' must be",
                    Assert.Throws<ToolArgumentException>(() => Call(new JsonObject { ["path"] = _path, [name] = value })).Message);
        }

        private static JsonObject Call(JsonObject args)
        {
            HostContext.Settings = new HostSettings();
            var registry = ToolCatalog.Build();
            DxfExport.Follow(registry);
            Assert.True(registry.TryGet("check_dxf", out var tool));
            return (JsonObject)tool.Handler(args);
        }

        // ------------------------------------------------------------ drawings

        private JsonObject Checked(string entities, double thickness = 0, int? units = 4, string blocks = "", string unit = "mm",
            string[] cut = null, (double, double)? drawn = null, (double, double)? size = null, int? pieces = null,
            int? holes = null, string year = "AC1015")
        {
            Write(entities, units, blocks, year);
            return DxfCheck.Of(_path, new DxfPlan
            {
                Unit = unit, Thickness = thickness, Cut = cut, Drawn = drawn, Size = size, Pieces = pieces, Holes = holes
            });
        }

        private void Write(string entities, int? units = 4, string blocks = "", string year = "AC1015")
        {
            File.WriteAllText(_path, "0\nSECTION\n2\nHEADER\n9\n$ACADVER\n1\n" + year + "\n" +
                                     (units == null ? "" : "9\n$INSUNITS\n70\n" + units + "\n") +
                                     "0\nENDSEC\n0\nSECTION\n2\nBLOCKS\n" + blocks + "0\nENDSEC\n" +
                                     "0\nSECTION\n2\nENTITIES\n" + entities + "0\nENDSEC\n0\nEOF\n");
        }

        private static string Entity(string kind, string layer, params (int code, object value)[] pairs)
        {
            return string.Concat(new (int code, object value)[] { (0, kind), (8, layer) }.Concat(pairs)
                .Select(one => string.Format(CultureInfo.InvariantCulture, "{0}\n{1}\n", one.code, one.value)));
        }

        private static string Line(double x1, double y1, double x2, double y2, string layer = "0")
        {
            return Entity("LINE", layer, (10, x1), (20, y1), (11, x2), (21, y2));
        }

        private static string Circle(double x, double y, double r, string layer = "0")
        {
            return Entity("CIRCLE", layer, (10, x), (20, y), (40, r));
        }

        /// <summary>A closed polyline of corners: x, y and the bulge of the side that follows.</summary>
        private static string Outline(IEnumerable<(double x, double y, double bulge)> corners, string layer = "0")
        {
            var all = corners.ToList();
            return Entity("LWPOLYLINE", layer, new (int, object)[] { (90, all.Count), (70, 1) }.Concat(
                all.SelectMany(one => new (int, object)[] { (10, one.x), (20, one.y), (42, one.bulge) })).ToArray());
        }

        private static string Rectangle(double x, double y, double width, double height, string layer = "0")
        {
            return Outline(new[] { (x, y, 0.0), (x + width, y, 0), (x + width, y + height, 0), (x, y + height, 0) }, layer);
        }

        private static double Number(JsonValue value)
        {
            return value.Value<double>();
        }

        private static double[] Numbers(JsonObject said, params string[] names)
        {
            return names.Select(name => Number(said[name])).ToArray();
        }

        private static List<string> Texts(JsonObject said, string name)
        {
            return ((JsonArray)said[name]).Select(one => one.AsString()).ToList();
        }

        private static string Only(JsonObject said, string name)
        {
            return Assert.Single(Texts(said, name));
        }
    }
}
