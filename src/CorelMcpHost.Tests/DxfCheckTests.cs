using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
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

        [Theory]
        [InlineData(0.0005, true)]
        [InlineData(0.002, true)]
        [InlineData(0.019, true)]
        [InlineData(0.021, false)]
        public void Cuts_nearer_than_a_table_can_tell_apart_touch(double apart, bool touch)
        {
            void Is(string entities, string at)
            {
                var said = Checked(entities);
                Assert.Equal(!touch, said["clean"].Value<bool>());
                if (touch) Assert.Equal("contours cross or touch at " + at, Only(said, "problems"));
            }
            // A corner of a hole before the plate's edge, two holes corner to corner, and a notch that all but cuts it in two.
            string Diamond(double x) => Outline(new[] { (x, 25.0, 0.0), (x + 10, 15, 0), (x + 20, 25, 0), (x + 10, 35, 0) });
            Is(Rectangle(0, 0, 100, 50) + Diamond(apart), "(0, 25)");
            Is(Rectangle(0, 0, 100, 50) + Diamond(20) + Diamond(40 + apart), "(40, 25)");
            Is(Outline(new[] { (0.0, 0.0, 0.0), (20, 0, 0), (30, 30 - apart, 0), (40, 0, 0), (60, 0, 0), (60, 30, 0), (0, 30, 0) }),
                "(30, 30)");
            // The blunt end of a point is the contour going on.
            Assert.True(Checked(Outline(new[] { (0.0, 0.0, 0.0), (60, 15 - apart / 2, 0), (60, 15 + apart / 2, 0), (0, 30, 0) }))
                ["clean"].Value<bool>());
        }

        [Theory]
        [InlineData(0.5, false)] // a jag, as a traced picture has them: there and back again it is 1 mm
        [InlineData(3, true)]
        public void A_contour_comes_near_itself_only_round_more_than_a_jag(double deep, bool touches)
        {
            var said = Checked(Outline(new[] { (0.0, 0.0, 0.0), (30, 0, 0), (30.005, deep, 0), (30.01, 0, 0), (60, 0, 0), (60, 30, 0), (0, 30, 0) }));
            Assert.Equal(touches, said["problems"] != null && Texts(said, "problems").Any(one => one.StartsWith("contours cross or touch at (30, ")));
        }

        [Fact]
        public void Cuts_are_held_to_each_other_across_the_squares_they_are_kept_by()
        {
            // Sides of 10 mm are kept by squares of 20: these two lie either side of x = 20.
            var said = Checked(Rectangle(9.995, 0, 10, 10) + Rectangle(20.005, 0, 10, 10));
            Assert.Contains(Texts(said, "problems"), one => one.StartsWith("10 mm of lines lie on other lines"));
        }

        [Fact]
        public void An_end_of_a_line_that_all_but_reaches_another_touches_it()
        {
            foreach (var one in new[] { Line(20, 0.01, 20, 20), Line(20, 20, 20, 0.01) })
                foreach (var both in new[] { one + Line(0, 0, 50, 0), Line(0, 0, 50, 0) + one })
                    Assert.Contains("contours cross or touch at (20, 0)", Texts(Checked(both), "problems"));
        }

        [Fact]
        public void Circles_that_touch_do_so_whatever_way_they_lie()
        {
            for (var degrees = 0; degrees < 360; degrees += 7)
            {
                double x = 40 * Math.Cos(degrees * Math.PI / 180), y = 40 * Math.Sin(degrees * Math.PI / 180);
                Assert.Contains(Texts(Checked(Circle(0, 0, 20) + Circle(x, y, 20)), "problems"),
                    one => one.StartsWith("contours cross or touch at"));
            }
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
            // The two nearest belong together, and the third is an end of its own.
            said = Checked(Line(0, 0, 50, 0) + Line(50, 0.01, 50, 30) + Line(50, 30, 0, 30) + Line(0, 30, 0, 0) + Line(50.04, 0, 80, 0));
            Assert.Equal(1, Number(said["pieces"]));
            Assert.Contains("open contour: from (50.04, 0) to (80, 0), 29.96 mm apart, 30 mm long", Texts(said, "problems"));
        }

        [Fact]
        public void Ends_a_hair_apart_are_joined_all_the_way_round_and_no_farther()
        {
            string Corners(double apart) => Line(0, 0, 50, 0) + Line(50, apart, 50, 30) + Line(50 - apart, 30, 0, 30) + Line(0, 30 - apart, 0, apart);
            var said = Checked(Corners(0.045));
            Assert.True(said["clean"].Value<bool>());
            Assert.Equal(1, Number(said["pieces"]));
            said = Checked(Corners(0.055));
            Assert.Equal(0, Number(said["pieces"]));
            Assert.Equal(4, Texts(said, "problems").Count(one => one.StartsWith("open contour")));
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
            // On the layer that is cut it is told, however many there are, and isn't one of the marks.
            string Hatch(string layer) => Entity("HATCH", layer, (10, 0), (20, 0));
            said = Checked(Rectangle(0, 0, 50, 30, "CUT") + words + Hatch("CUT") + Hatch("CUT") + Hatch("MARK"), cut: new[] { "CUT" });
            Assert.StartsWith("2 hatches on layer CUT: nothing to cut", Only(said, "problems"));
            Assert.Equal(2, Number(said["notCut"]));
            Assert.Equal(new[] { "3 text on layer MARK", "1 HELIX on layer 0" }.OrderBy(one => one),
                Texts(Checked(Rectangle(0, 0, 50, 30) + words + words + words + Entity("HELIX", "0", (10, 0), (20, 0))), "problems")
                    .Select(one => one.Split(':')[0]).OrderBy(one => one));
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
            foreach (var (line, drawn) in new[] { (Line(0, 0, 254, 0), (10.0, 0.0)), (Line(0, 0, 0, 254), (0, 10)) }) // it has a length alone
                Assert.Contains("not at true size", Texts(Checked(line, drawn: drawn), "problems")[0]);
            foreach (var drawn in new[] { (200.0, 90.0), (190, 100) })
                Assert.Contains("look why", Only(Checked(plate, drawn: drawn), "notes"));
        }

        [Fact]
        public void A_plate_too_thick_for_its_holes_and_webs()
        {
            var drawing = Rectangle(0, 0, 100, 50) + Circle(20, 25, 4) + Circle(30, 25, 4) + Circle(95, 25, 4.5);
            var said = Checked(drawing, thickness: 8); // a hole as wide as the plate is thick will do
            Assert.False(said["clean"].Value<bool>());
            Assert.Null(said["problems"]);
            Assert.StartsWith("steel thinner than the 8 mm plate in 2 places, from 0.5 mm: at (99.5, 25)", Only(said, "tooThin"));
            said = Checked(drawing, thickness: 10);
            Assert.StartsWith("3 holes narrower than the 10 mm plate, from 8 mm: at ", Texts(said, "tooThin")[0]);
            Assert.True(Checked(Rectangle(0, 0, 100, 50) + Circle(20, 25, 5), thickness: 10)["clean"].Value<bool>());
        }

        [Theory]
        [InlineData(0)]
        [InlineData(30)]
        [InlineData(45)]
        [InlineData(200)]
        public void A_slot_is_as_narrow_as_its_sides_are_apart_however_it_lies(double degrees)
        {
            foreach (var slot in new[]
                     {
                         new[] { (1.5, 0.0, 0.0), (58.5, 0, 1), (58.5, 3, 0), (1.5, 3, 1) },
                         new[] { (0.0, 0.0, 0.0), (40, 0, 0), (40, 3, 0), (3, 3, 0), (3, 40, 0), (0, 40, 0) } // an L of two
                     })
            {
                var drawing = Rectangle(-100, -100, 300, 300) + Outline(Turned(slot, degrees, 50, 50));
                var said = Checked(drawing, thickness: 5);
                Assert.StartsWith("1 hole narrower than the 5 mm plate, from 3 mm: at ", Only(said, "tooThin"));
                Assert.Equal(3, Number(said["narrowestHoleMm"]));
                Assert.True(Checked(drawing, thickness: 3)["clean"].Value<bool>());
                Assert.Equal(3, Number(Checked(drawing)["narrowestHoleMm"]));
            }
        }

        [Fact]
        public void A_hole_that_is_a_triangle_is_as_wide_as_the_largest_circle_in_it()
        {
            var drawing = Rectangle(0, 0, 100, 100) + Outline(new[] { (40.0, 40.0, 0.0), (50, 40, 0), (45, 48.66, 0) });
            Assert.StartsWith("1 hole narrower than the 7 mm plate, from 5.8 mm", Only(Checked(drawing, thickness: 7), "tooThin"));
            Assert.True(Checked(drawing, thickness: 5)["clean"].Value<bool>());
        }

        [Theory]
        [InlineData(0)]
        [InlineData(17)]
        public void What_has_teeth_or_rays_is_as_wide_as_the_largest_circle_in_it(double degrees)
        {
            // Long around for its area, as a thin strip is, and 60 mm thick.
            var sun = Turned(Toothed(60, 30, 45), degrees).ToList();
            Assert.True(Checked(Outline(sun), thickness: 10)["clean"].Value<bool>());
            var said = Checked(Rectangle(-100, -100, 200, 200) + Outline(sun), thickness: 10);
            Assert.True(said["clean"].Value<bool>());
            Assert.Equal(60, Number(said["narrowestHoleMm"]), 1);
            // One in which no circle as wide as the plate is thick finds room, though none of its places is narrow by itself.
            var cross = new[]
            {
                (4.0, 0.0, 0.0), (13, 0, 0), (13, 4, 0), (17, 4, 0), (17, 13, 0), (13, 13, 0),
                (13, 17, 0), (4, 17, 0), (4, 13, 0), (0, 13, 0), (0, 4, 0), (4, 4, 0)
            };
            said = Checked(Outline(Turned(cross, degrees)), thickness: 14);
            Assert.StartsWith("steel thinner than the 14 mm plate in 1 place, from 12.7 mm: at ", Only(said, "tooThin"));
            Assert.True(Checked(Outline(Turned(cross, degrees)), thickness: 12.7)["clean"].Value<bool>());
            // A gear: its teeth are no longer than they are wide, and slope off from root to tip.
            var way = new[] { -0.25, -0.125, 0.125, 0.25 };
            var gear = Enumerable.Range(0, 160).Select(i => (r: i % 4 == 1 || i % 4 == 2 ? 42.0 : 38, a: Math.PI / 20 * (i / 4 + way[i % 4])))
                .Select(one => (one.r * Math.Cos(one.a), one.r * Math.Sin(one.a), 0.0)).ToList();
            foreach (var thickness in new[] { 5, 10 })
                Assert.True(Checked(Outline(Turned(gear, degrees)), thickness: thickness)["clean"].Value<bool>());
        }

        [Fact]
        public void A_neck_is_found_in_what_is_long_around()
        {
            // Two blocks 40 mm wide on a neck of 9.5, both with fine teeth: four times its area is 8.1 times as much as around it.
            var foot = Enumerable.Range(0, 81).Select(i => (i * 0.5, i % 2 == 0 ? 0.0 : -10.0, 0.0));
            var top = Enumerable.Range(0, 81).Select(i => (40 - i * 0.5, i % 2 == 0 ? 92.0 : 102.0, 0.0));
            var corners = foot.Concat(new[] { (40.0, 40.0, 0.0), (24.75, 40, 0), (24.75, 52, 0), (40, 52, 0) }).Concat(top)
                .Concat(new[] { (0.0, 52.0, 0.0), (15.25, 52, 0), (15.25, 40, 0), (0, 40, 0) }).ToList();
            Assert.StartsWith("steel thinner than the 10 mm plate in 1 place, from 9.5 mm: at (20, ",
                Only(Checked(Outline(corners), thickness: 10), "tooThin"));
            Assert.True(Checked(Outline(corners), thickness: 9.5)["clean"].Value<bool>());
        }

        [Fact]
        public void The_largest_circle_is_found_wherever_it_lies()
        {
            void Is(double width, double x, double y, params double[] places)
            {
                var corners = Enumerable.Range(0, places.Length / 2).Select(i => new Spot(places[2 * i], places[2 * i + 1])).ToList();
                corners.Add(corners[0]);
                var (found, middle) = ThinPlaces.Circle(corners, double.PositiveInfinity, new Looking());
                Assert.InRange(found, width - 0.021, width + 1e-9);
                Assert.InRange(middle.To(new Spot(x, y)), 0, 0.3);
                // No farther than to one wide enough.
                Assert.InRange(ThinPlaces.Circle(corners, 5, new Looking()).width, 5, width);
            }
            Is(40, 20, 20, 0, 0, 60, 0, 0, 80);
            // A room of 30 and one of 31 at the ends of a passage of 6, bent so that the middle of it all lies outside.
            Is(31, 115.5, 100, 0, 0, 30, 0, 30, 12, 118.5, 12, 118.5, 84.5, 131, 84.5, 131, 115.5, 100, 115.5, 100, 84.5, 112.5, 84.5, 112.5, 18, 30, 18, 30, 30, 0, 30);
            // Where many are as wide, it is no long look.
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var strip = new[] { (0.0, 0.0), (20000, 700), (19999.9, 710.1), (9000, 325.1), (8999.9, 324), (-0.4, 10) }.Select(one => new Spot(one.Item1, one.Item2)).ToList();
            strip.Add(strip[0]);
            Assert.InRange(ThinPlaces.Circle(strip, 12, new Looking()).width, 5, 10.2);
            Assert.InRange(watch.ElapsedMilliseconds, 0, 5000);
        }

        /// <summary>A wheel with pointed teeth, or a star: so many corners on one circle, and as many between them on the other.</summary>
        private static IEnumerable<(double x, double y, double bulge)> Toothed(int teeth, double root, double tip)
        {
            return Enumerable.Range(0, 2 * teeth).Select(i => (r: i % 2 == 0 ? root : tip, a: Math.PI * i / teeth))
                .Select(one => (one.r * Math.Cos(one.a), one.r * Math.Sin(one.a), 0.0));
        }

        public static IEnumerable<object[]> Slender()
        {
            const string steel = "steel thinner than the 10 mm plate in 1 place, from ";
            yield return new object[] { "a strip", new double[] { 0, 0, 100, 0, 100, 3, 0, 3 }, steel + "3 mm" };
            yield return new object[] { "a letter's strokes", new[] { 0, 0, 60, 0, 60, 3, 3, 3, 3, 48.5, 40, 48.5, 40, 51.5, 3, 51.5, 3, 97, 60, 97, 60, 100, 0, 100 }, steel + "3 mm" };
            yield return new object[] { "a neck", new double[] { 0, 0, 48, 0, 50, 14, 52, 0, 100, 0, 100, 30, 52, 30, 50, 16, 48, 30, 0, 30 }, steel + "2 mm: at (50, 15)" };
            yield return new object[] { "a cut that nearly parts it", new double[] { 0, 0, 100, 0, 100, 30, 60, 30, 50, 4, 40, 30, 0, 30 }, steel + "4 mm: at (50, 2)" };
            yield return new object[] { "a tab", new double[] { 0, 0, 100, 0, 100, 50, 52, 50, 52, 55, 49, 55, 49, 50, 0, 50 }, steel + "3 mm" };
            yield return new object[] { "a tongue cut askew at its end", new double[] { 105, 10, 105, 15, 65, 40, 50, 55, 15, 60 }, steel + "4.7 mm: at (98.3, 16.4)" };
            yield return new object[] { "a needle", new double[] { 0, 0, 60, 0, 60, 60, 35, 60, 30, 117, 25, 60, 0, 60 }, steel };
            yield return new object[] { "a notch", new double[] { 0, 0, 49, 0, 49, 20, 51, 20, 51, 0, 100, 0, 100, 50, 0, 50 }, "1 gap narrower than the 10 mm plate, from 2 mm" };
        }

        [Theory]
        [MemberData(nameof(Slender))]
        public void Steel_and_gaps_of_one_contour_thinner_than_the_plate_are_told(string name, double[] places, string told)
        {
            var corners = Enumerable.Range(0, places.Length / 2).Select(i => (places[2 * i], places[2 * i + 1], 0.0)).ToList();
            // Wherever it begins, and whichever way round it goes.
            foreach (var way in corners.SelectMany((_, n) => new[] { 1, -1 }.Select(step =>
                         corners.Select((__, i) => corners[(n + step * i + corners.Count) % corners.Count]).ToList())))
            {
                var said = Checked(Outline(way), thickness: 10);
                Assert.StartsWith(told, Only(said, "tooThin"));
                Assert.Null(said["problems"]);
                // A plate it is wide enough for. A needle is thin at its end whatever the plate: the thinner, the less of it.
                Assert.True(Checked(Outline(way), thickness: name == "a needle" ? 0.1 : 2)["clean"].Value<bool>());
            }
        }

        [Fact]
        public void Corners_points_and_rough_edges_are_as_they_are_drawn()
        {
            var star = Enumerable.Range(0, 10).Select(i => (i % 2 == 0 ? 80 : 30.6, Math.PI * i / 5))
                .Select(one => (one.Item1 * Math.Cos(one.Item2), one.Item1 * Math.Sin(one.Item2), 0.0)).ToArray();
            foreach (var corners in new[]
                     {
                         new[] { (0.0, 0.0, 0.0), (40, 0, 0), (40, 40, 0), (0, 40, 0) }, star,
                         new[] { (0.0, 0.0, 0.0), (45, 0, 0), (50, 18.7, 0), (55, 0, 0), (100, 0, 0), (100, 50, 0), (0, 50, 0) }, // cut to a point
                         new[] { (0.0, 0.0, 0.0), (60, 0, 0), (60, 60, 0), (35, 60, 0), (30, 88.4, 0), (25, 60, 0), (0, 60, 0) }, // 20 degrees
                         new[] { (0.0, 0.0, 0.0), (60, 0, 0), (60, 60, 0), (32, 60, 0), (30, 80, 0), (28, 60, 0), (0, 60, 0) }, // 11, and short
                         new[] { (18.75, 10.0, 0.0), (15, 6.25, 0), (16.25, 5, 0), (32.5, 12.5, 0), (8.75, 35, 0) }, // 20, and blunt
                         new[] { (0.0, 0.0, 0.0), (100, 0, 0), (100, 50, 0), (51, 50, 0), (51, 50.3, 0), (50, 50.3, 0), (50, 50, 0), (0, 50, 0) }
                     })
                foreach (var degrees in new[] { 0, 45, 160 })
                    Assert.True(Checked(Outline(Turned(corners, degrees)), thickness: 10)["clean"].Value<bool>());
        }

        [Fact]
        public void No_width_is_measured_across_another_line()
        {
            var said = Checked(Outline(new[] { (17.0, 8.0, 0.0), (0, 22, 0), (4, 26, 0), (23, 1, 0), (7, 20, 0) }), thickness: 6);
            Assert.StartsWith("steel thinner than the 6 mm plate in 1 place, from 1.1 mm: at (8.6, 18.9)", Only(said, "tooThin"));
        }

        [Fact]
        public void What_lies_between_two_cuts_is_steel_or_a_gap()
        {
            // Between a plate's edge and its hole and between holes there is steel; between two pieces, and between a hole and
            // a piece nested in it, a gap.
            var said = Checked(Rectangle(0, 0, 100, 100) + Rectangle(104, 0, 50, 100) + Rectangle(7, 7, 60, 60) +
                               Rectangle(11, 11, 40, 40) + Rectangle(7, 70, 60, 20), thickness: 8, pieces: 3);
            Assert.Equal(new[] { "steel thinner than the 8 mm plate in 3 places, from 3 mm", "2 gaps narrower than the 8 mm plate, from 4 mm" },
                Texts(said, "tooThin").Select(told => told.Split(':')[0]));
            // A piece in a hole is near the hole's edge, and as near to nothing beyond it.
            said = Checked(Rectangle(0, 0, 100, 100) + Rectangle(2, 2, 60, 60) + Rectangle(4, 4, 40, 40), thickness: 5, pieces: 2);
            Assert.Equal(new[] { "steel thinner than the 5 mm plate in 1 place, from 2 mm", "1 gap narrower than the 5 mm plate, from 2 mm" },
                Texts(said, "tooThin").Select(told => told.Split(':')[0]));
            // A tongue that stands in a hole is steel too.
            var comb = new[] { (20.0, 20.0, 0.0), (80, 20, 0), (80, 50, 0), (52, 50, 0), (52, 32, 0), (48, 32, 0), (48, 50, 0), (20, 50, 0) };
            Assert.StartsWith("steel thinner than the 8 mm plate in 1 place, from 4 mm: at (50, ",
                Only(Checked(Rectangle(0, 0, 100, 100) + Outline(comb), thickness: 8), "tooThin"));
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

        [Theory]
        [InlineData(0, 360)]
        [InlineData(100, 460)]
        [InlineData(-270, -270)]
        [InlineData(-350, 730)]
        public void An_arc_goes_round_once_at_most_and_all_the_way_when_it_ends_where_it_began(double from, double to)
        {
            foreach (var round in new[]
            {
                Entity("ARC", "0", (10, 0), (20, 0), (40, 10), (50, from), (51, to)),
                Entity("ELLIPSE", "0", (10, 0), (20, 0), (11, 10), (21, 0), (40, 1), (41, from * Math.PI / 180), (42, to * Math.PI / 180))
            })
            {
                var said = Checked(round);
                Assert.True(said["clean"].Value<bool>());
                Near(said, 20, 20, 0.06);
            }
        }

        [Fact]
        public void An_ellipse_that_faces_down_goes_round_the_other_way()
        {
            // Half of one, under its long axis when it is looked at from above, and a box over that.
            foreach (var (down, height) in new[] { (1, 25.0), (-1, 35) })
            {
                var half = Entity("ELLIPSE", "0", (10, 0), (20, 0), (11, 40), (21, 0), (40, 0.25), (41, Math.PI), (42, 2 * Math.PI), (230, -down));
                var box = down == 1 ? 15 : -25;
                var said = Checked(half + Line(-40, 0, -40, -box) + Line(-40, -box, 40, -box) + Line(40, -box, 40, 0));
                Assert.Equal(1, Number(said["pieces"]));
                Near(said, 80, height, down == 1 ? 0.196 : 0.216);
            }
        }

        [Fact]
        public void A_curve_that_runs_past_its_end_and_turns_back_is_as_long_as_it_reaches()
        {
            var said = Checked(Entity("SPLINE", "0", new (int, object)[] { (70, 8), (71, 3) }
                .Concat(new[] { 0, 0, 0, 0, 1, 1, 1, 1 }.Select(knot => (40, (object)knot)))
                .Concat(new[] { 0, 60, 105, 100 }.SelectMany(x => new (int, object)[] { (10, x), (20, 0) })).ToArray()));
            Assert.Equal(100.38, Number(said["widthMm"]), 2);
        }

        /// <summary>A spline of which only the points it goes through are told: x, y and so on.</summary>
        private static string Through(double[] points, int flags = 8, string layer = "0", params (int, object)[] more)
        {
            return Entity("SPLINE", layer, new (int, object)[] { (70, flags), (71, 3) }.Concat(more)
                .Concat(points.Select((value, i) => (i % 2 == 0 ? 11 : 21, (object)value))).ToArray());
        }

        private static readonly double[] Square = { 0, 0, 100, 0, 100, 100, 0, 100, 0, 0 };

        /// <summary>As a cubic spline of scipy's goes through the same points, and as AutoCAD's does.</summary>
        [Theory]
        [InlineData(8, "", 129.81, 129.81, 0.426, 17.4, 117.4, 50.9)]
        [InlineData(8, "start", 134.35, 120.45, 0.438, 22.4, 122.4, 41)]
        [InlineData(8, "end", 139.5, 134.35, 0.442, 22.9, -22.9, 35)]
        [InlineData(9, "", 137.5, 137.5, 0.438, 18.7, double.NaN, double.NaN)] // as far on every side
        public void A_spline_told_only_by_its_points_is_bent_as_drawing_programs_bend_it_and_told(
            int flags, string tangent, double width, double height, double metres, double off, double x, double y)
        {
            // How long a tangent is counts for nothing.
            var more = tangent == "start" ? new (int, object)[] { (12, 0), (22, 7.5) } : new (int, object)[] { (13, 0.2), (23, 0) };
            var said = Checked(Through(Square, flags, more: tangent == "" ? new (int, object)[0] : more));
            Near(said, width, height, metres);
            Assert.Equal(1, Number(said["pieces"]));
            Assert.Single(Texts(said, "problems"));
            Guessed(said, 1, off, new[] { x, y }.Where(one => !double.IsNaN(one)).ToArray());
        }

        /// <summary>So many splines are told only by points, the worst of them so far off, there; none: not a word of it.</summary>
        private static void Guessed(JsonObject said, int many, double off = 0, params double[] places)
        {
            var told = said["problems"] == null ? null : Texts(said, "problems").SingleOrDefault(one => one.Contains("told only by points"));
            if (many == 0)
            {
                Assert.Null(told);
                return;
            }
            var read = Regex.Match(told, @"^(\d+) (splines?) told only by points to go through: how to bend between them each program " +
                                         @"decides itself, by as much as ([\d.]+) mm from a straight line at (.+); export the drawing " +
                                         "with polylines instead$");
            Assert.Equal(many + (many == 1 ? " spline" : " splines"), read.Groups[1].Value + " " + read.Groups[2].Value);
            double Parsed(string number) => double.Parse(number, CultureInfo.InvariantCulture);
            Assert.InRange(Parsed(read.Groups[3].Value), off - 0.11, off + 0.11);
            var at = Regex.Matches(read.Groups[4].Value, @"-?[\d.]+").Cast<Match>().Select(one => Parsed(one.Value)).ToList();
            if (places.Length > 0) Assert.Equal(places.Length, at.Count);
            for (var i = 0; i < places.Length; i++) Assert.InRange(at[i], places[i] - 1.5, places[i] + 1.5); // it lies nearly level there
        }

        [Fact]
        public void A_closed_one_closes_whether_or_not_its_first_point_comes_again()
        {
            var said = Checked(Through(Square.Take(8).ToArray(), flags: 9));
            Near(said, 137.5, 137.5, 0.438);
            Assert.Equal(1, Number(said["pieces"]));
            // A point told twice is one.
            var twice = Square.Take(4).Concat(Square.Skip(2)).ToArray();
            Near(Checked(Through(twice)), 129.81, 129.81, 0.426);
            // Round two points it goes there and back.
            Assert.Contains("lie on other lines", Texts(Checked(Through(new double[] { 0, 0, 100, 0 }, flags: 9)), "problems")[0]);
            // Round 72 points of a circle there is nothing left to guess.
            var round = Enumerable.Range(0, 72).SelectMany(i => new[] { 25 * Math.Cos(i * Math.PI / 36), 25 * Math.Sin(i * Math.PI / 36) });
            said = Checked(Through(round.ToArray(), flags: 9));
            Assert.True(said["clean"].Value<bool>());
            Near(said, 50, 50, 0.157);
        }

        [Fact]
        public void How_far_a_spline_is_guessed_counts_where_it_is_cut()
        {
            var plate = Rectangle(-50, -50, 300, 300, "Cut");
            Assert.True(Checked(plate + Through(Square, layer: "Marks"), cut: new[] { "Cut" })["clean"].Value<bool>());
            Guessed(Checked(plate + Through(Square, layer: "Marks"), tables: Layer("Marks", colour: -7)), 0);
            Guessed(Checked(Through(Square.Select(one => one / 25).ToArray()), units: 1, unit: "in"), 1, 17.7, 119.3, 51.7);
            // The worst comes first, wherever it stands in the file.
            var half = Through(Square.Select((one, i) => i % 2 == 0 ? one / 2 + 300 : one / 2).ToArray());
            Guessed(Checked(half + Through(Square)), 2, 17.4, 117.4, 50.9, 358.7, 25.4);

            // In a block it is as far off as that is put down large, to each side.
            string Block(string inIt) => "0\nBLOCK\n8\n0\n2\nBENT\n10\n0\n20\n0\n" + inIt + "0\nENDBLK\n";
            string Put(double x, double y) => Entity("INSERT", "0", (2, "BENT"), (10, 0), (20, 0), (41, x), (42, y));
            Guessed(Checked(Put(0.01, 0.01), blocks: Block(Through(Square))), 0);
            Guessed(Checked(Put(2, 2), blocks: Block(Through(Square))), 1, 34.9, 234.9, 101.7);
            Guessed(Checked(Put(0.1, 1), blocks: Block(Through(Square))), 1, 17.4, 5.1, 117.4);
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

            // By the point it is held at, wherever that is in the block; a scale of nothing is none; from below it is mirrored.
            block = "0\nBLOCK\n8\n0\n2\nHELD\n10\n1000\n20\n-500\n" + Circle(1010, -495, 4) + "0\nENDBLK\n";
            foreach (var (put_, x, y) in new[]
                     {
                         (Entity("INSERT", "0", (2, "HELD"), (10, 50), (20, 25), (41, 0), (42, 0)), 60, 30),
                         (Entity("INSERT", "0", (2, "HELD"), (10, 50), (20, 25), (41, 2), (42, 1)), 70, 30),
                         (Entity("INSERT", "0", (2, "HELD"), (10, -50), (20, 25), (230, -1)), 40, 30)
                     })
            {
                said = Checked(Rectangle(0, 0, 100, 50) + put_, blocks: block, thickness: 30);
                Assert.Equal(1, Number(said["holes"]));
                Assert.Contains(" narrower than the 30 mm plate, from 8 mm: at (" + x + ", " + y + ")", Texts(said, "tooThin")[0]);
            }
        }

        [Fact]
        public void What_is_put_in_and_is_not_there_is_told()
        {
            var plate = Rectangle(0, 0, 100, 50);
            string Put(string name) => Entity("INSERT", "0", (2, name), (10, 0), (20, 0));
            const string why = " on layer 0: what it shows isn't there to be cut; put it into the drawing, and export that anew";
            Assert.Equal("1 block that isn't in the file" + why, Only(Checked(plate + Put("GONE")), "problems"));
            Assert.Equal("2 blocks that aren't in the file" + why, Only(Checked(plate + Put("GONE") + Put("OTHER")), "problems"));
            string Block(int flags, string inIt) => "0\nBLOCK\n8\n0\n2\nPLAN\n70\n" + flags + "\n10\n0\n20\n0\n1\nplan.dwg\n" + inIt + "0\nENDBLK\n";
            foreach (var flags in new[] { 4, 8, 12, 36 }) // put in, laid under, and one that was found when the file was written
                Assert.Equal("1 linked drawing" + why, Only(Checked(plate + Put("PLAN"), blocks: Block(flags, "")), "problems"));
            // What was taken in from it is there, and a block with nothing in it shows nothing.
            Assert.Equal(1, Number(Checked(plate + Put("PLAN"), blocks: Block(4, Circle(50, 25, 9)))["holes"]));
            Assert.True(Checked(plate + Put("PLAN"), blocks: Block(0, ""))["clean"].Value<bool>());
            Assert.Equal("1 object of another program on layer 0: nothing to cut; make it curves, or keep it out of the file",
                Only(Checked(plate + Entity("ACAD_PROXY_ENTITY", "0", (90, 498))), "problems"));
        }

        [Fact]
        public void A_curve_in_a_block_is_as_round_as_one_that_is_not()
        {
            string Block(string name, string inIt) => "0\nBLOCK\n8\n0\n2\n" + name + "\n10\n0\n20\n0\n" + inIt + "0\nENDBLK\n";
            string Put(string name, double x, double y) => Entity("INSERT", "0", (2, name), (10, 0), (20, 0), (41, x), (42, y));
            var turned = Entity("LWPOLYLINE", "0", (90, 2), (70, 1), (10, -0.05), (20, 0), (42, 1), (10, 0.05), (20, 0), (42, 1));
            var stretched = Entity("ELLIPSE", "0", (10, 0), (20, 0), (11, 0.05), (21, 0), (40, 1), (41, 0), (42, 2 * Math.PI));
            var fitted = Through(Enumerable.Range(0, 12).SelectMany(i => new[] { 0.05 * Math.Cos(i * Math.PI / 6), 0.05 * Math.Sin(i * Math.PI / 6) })
                .ToArray(), flags: 9);
            foreach (var one in new[] { Circle(0, 0, 0.05), turned, stretched, fitted })
            {
                // Put down ten times larger in one that is put down twenty times larger, both by other names: capitals count for none.
                // It lies a little turned, so that it isn't the ends of its straight pieces that reach farthest.
                var blocks = Block("Hole", one) + Block("Holes", Entity("INSERT", "0", (2, "HOLE"), (10, 0), (20, 0), (41, -10), (42, 10), (50, 10)));
                foreach (var scale in new[] { 20.0, -20 })
                {
                    var said = Checked(Put("holes", scale, scale), blocks: blocks);
                    Assert.Equal(1, Number(said["pieces"]));
                    Near(said, 20, 20, 0.063);
                }
                // Stretched, it is as fine as its longer side asks for.
                Near(Checked(Put("holes", 100, 1), blocks: blocks), 100, 1, 0.2);
                Near(Checked(Put("holes", 1, 100), blocks: blocks), 1, 100, 0.2);
            }
        }

        [Fact]
        public void A_corner_told_twice_is_one_whatever_bulge_it_names()
        {
            var said = Checked(Outline(new[] { (0.0, 0.0, 0.0), (40, 0, 1), (40, 0, 1), (40, 20, 0), (0, 20, 1), (0, 20, 1) }));
            Assert.True(said["clean"].Value<bool>());
            Assert.Equal(new[] { 60.0, 20, 0.14 }, Numbers(said, "widthMm", "heightMm", "cutMetres"));
        }

        [Fact]
        public void A_file_put_together_carelessly_is_read_all_the_same()
        {
            // A value before any variable and a second one; an end of a block that never began and a line in none; an old
            // polyline that is the last thing in it and has no end of its own; a closed spline without a point.
            string Corner(double x, double y) => Entity("VERTEX", "0", (10, x), (20, y));
            File.WriteAllText(_path, "0\nSECTION\n2\nHEADER\n70\n1\n9\n$ACADVER\n1\nAC1015\n1\nAC1032\n9\n$INSUNITS\n70\n4\n0\nENDSEC\n" +
                                     "0\nSECTION\n2\nBLOCKS\n0\nENDBLK\n" + Line(0, 0, 900, 900) + "0\nBLOCK\n2\nA\n0\nENDBLK\n0\nENDSEC\n" +
                                     "0\nSECTION\n2\nENTITIES\n" + Entity("SPLINE", "0", (70, 9), (71, 3)) +
                                     Entity("POLYLINE", "0", (66, 1), (70, 1)) + Corner(0, 0) + Corner(40, 0) + Corner(40, 25) + Corner(0, 25));
            var said = DxfCheck.Of(_path, new DxfPlan());
            Assert.True(said["clean"].Value<bool>());
            Assert.Equal(new[] { 40.0, 25, 1 }, Numbers(said, "widthMm", "heightMm", "pieces"));
            Assert.Equal("mm 2000", said["unit"].AsString() + " " + said["version"].AsString());
        }

        public static IEnumerable<object[]> Beyond()
        {
            const string number = "stands where a number belongs", nowhere = "a line in it lies nowhere: its numbers are too large";
            string Round(string radius) => Entity("CIRCLE", "0", (10, 0), (20, 0), (40, radius));
            foreach (var none in new[] { "NaN", "Infinity", "-Infinity", "1,5", "" }) yield return new object[] { Round(none), "\"" + none + "\" " + number };
            yield return new object[] { Round(new string('7', 40)), nowhere };
            yield return new object[] { Round(new string('x', 40)), "\"" + new string('x', 40) + "\" " + number };
            yield return new object[] { Round(new string('x', 41)), "\"" + new string('x', 40) + "...\" " + number };
            yield return new object[] { Line(0, 0, 1e300, 0), nowhere };
            yield return new object[] { Line(0, 0, 0, -1e300), nowhere };

            string Spline(int degree, int points, IEnumerable<double> knots) => Entity("SPLINE", "0", new (int, object)[] { (71, degree) }
                .Concat(knots.Select(knot => (40, (object)knot)))
                .Concat(Enumerable.Range(0, points).SelectMany(i => new (int, object)[] { (10, i), (20, i * i % 7) })).ToArray());
            IEnumerable<double> Even(int count) => Enumerable.Range(0, count).Select(i => (double)i);
            const string knots_ = "a spline's knots don't match its points";
            yield return new object[] { Spline(0, 4, Even(5)), knots_ };
            yield return new object[] { Spline(60, 70, Even(131)), knots_ };
            yield return new object[] { Spline(3, 4, Even(7)), knots_ };
            yield return new object[] { Spline(3, 4, Even(9)), knots_ };
            yield return new object[] { Spline(3, 4, Enumerable.Repeat(1.0, 8)), "a spline has no length" };
        }

        [Theory]
        [MemberData(nameof(Beyond))]
        public void Numbers_that_are_none_and_curves_no_program_draws_are_refused(string drawn, string why)
        {
            Write(Rectangle(0, 0, 50, 30) + drawn);
            Assert.Equal(why, Assert.Throws<InvalidDataException>(() => DxfCheck.Of(_path, new DxfPlan())).Message);
        }

        [Fact]
        public void A_layers_letters_an_older_file_spells_out_are_read()
        {
            var said = Checked(Rectangle(0, 0, 50, 30, @"\U+053F\U+057F\U+0580"));
            Assert.Equal(1, Number(said["layers"]["Կտր"]));
        }

        [Fact]
        public void A_layer_that_is_not_there_is_told()
        {
            var drawing = Rectangle(0, 0, 50, 30, "Cut") + Circle(25, 15, 6, "Holes") + Entity("TEXT", "MARK", (1, "P12"));
            Assert.Equal("no layer Hole in it: what it has lies on Cut, Holes, MARK",
                Only(Checked(drawing, cut: new[] { "CUT", "Hole" }), "problems"));
            Assert.True(Checked(drawing, cut: new[] { "CUT", "holes" })["clean"].Value<bool>());
            // One the file knows and has nothing on is no slip.
            Assert.True(Checked(drawing, cut: new[] { "CUT", "HOLES", "BEND" }, tables: Layer("Bend"))["clean"].Value<bool>());
            Assert.Equal(new[] { "no layer Cut in it: what it has lies on none", "there is nothing to cut in it" },
                Texts(Checked("", cut: new[] { "Cut" }), "problems"));
        }

        [Fact]
        public void What_is_not_shown_is_not_measured_and_told()
        {
            var plate = Rectangle(0, 0, 50, 30);
            string tables = Layer("OFF", colour: -7) + Layer("Ice", flags: 5);
            string Block(string inIt) => "0\nBLOCK\n8\n0\n2\nHOLE\n10\n0\n20\n0\n" + inIt + "0\nENDBLK\n";
            var unseen = Line(0, 0, 500, 500, "off") + Circle(900, 900, 5, "ice") + Entity("TEXT", "0", (1, "A4"), (67, 1)) +
                         Entity("CIRCLE", "0", (60, 1), (10, 700), (20, 0), (40, 9)) +
                         Entity("INSERT", "ICE", (2, "HOLE"), (10, 25), (20, 15));
            var said = Checked(plate + unseen, tables: tables, 
                blocks: Block(Circle(0, 0, 4) + Line(300, 0, 400, 0, "ICE") + Circle(0, 0, 3, "CUT")));
            Assert.Equal(new[] { 50.0, 30, 1, 0 }, Numbers(said, "widthMm", "heightMm", "pieces", "holes"));
            Assert.StartsWith("7 lines and texts not shown (on a layer that is off", Only(said, "problems"));
            // A block put on a layer that is only off shows what lies on layers of its own that aren't.
            said = Checked(plate + Entity("INSERT", "OFF", (2, "HOLE"), (10, 25), (20, 15)), tables: tables,
                blocks: Block(Circle(0, 0, 4, "CUT") + Circle(0, 0, 90)));
            Assert.Equal(1, Number(said["holes"]));
            Assert.StartsWith("1 line or text not shown", Only(said, "problems"));
            // On a layer that isn't cut it is one of the marks.
            said = Checked(plate + Line(0, 0, 500, 500, "off"), tables: tables, cut: new[] { "0" });
            Assert.True(said["clean"].Value<bool>());
            Assert.Equal(1, Number(said["notCut"]));
            said = Checked(plate + Line(0, 0, 500, 500, "off"), tables: tables, cut: new[] { "0", "OFF" });
            Assert.StartsWith("1 line or text not shown", Only(said, "problems"));
            Assert.Null(said["notCut"]);
        }

        [Fact]
        public void An_older_file_is_read_in_the_code_page_it_names_and_only_to_its_end()
        {
            string Old(string page) => "0\nSECTION\n2\nHEADER\n9\n$ACADVER\n1\nAC1009\n9\n$DWGCODEPAGE\n3\n" + page +
                                       "\n0\nENDSEC\n0\nSECTION\n2\nENTITIES\n" + Rectangle(0, 0, 50, 30, "Рез") +
                                       "0\nENDSEC\n0\nEOF\n\n\nsaved by a program that goes on\n";
            File.WriteAllText(_path, Old("ansi_1251"), Encoding.GetEncoding(1251));
            var said = DxfCheck.Of(_path, new DxfPlan { Cut = new[] { "рез" } });
            Assert.True(said["clean"].Value<bool>());
            Assert.Equal(1, Number(said["layers"]["Рез"]));
            foreach (var none in new[] { "ANSI_99999", "dos" }) // there is none, or none is named: as Windows has it
            {
                File.WriteAllText(_path, Old(none), Encoding.GetEncoding(1251));
                Assert.Equal(1, Number(DxfCheck.Of(_path, new DxfPlan())["layers"]["Ðåç"]));
            }
        }

        [Fact]
        public void All_that_is_drawn_is_compared_with_the_drawing_and_only_what_is_cut_with_the_plan()
        {
            var drawing = Rectangle(0, 0, 200, 100, "Cut") + Rectangle(-50, -50, 300, 300, "Frame");
            var said = Checked(drawing, cut: new[] { "Cut" }, drawn: (300, 300), size: (200, 100));
            Assert.True(said["clean"].Value<bool>());
            Assert.Null(said["notes"]);
            Assert.Equal(new[] { 200.0, 100 }, Numbers(said, "widthMm", "heightMm"));
            said = Checked(drawing, cut: new[] { "Cut" }, drawn: (30, 30));
            Assert.Equal("not at true size: it measures 300 x 300 mm, what is drawn 30 x 30", Only(said, "problems"));
        }

        [Fact]
        public void What_is_too_much_to_look_at_side_by_side_does_not_pass()
        {
            Write(Rectangle(0, 0, 200, 100) + Circle(50, 50, 20));
            var said = DxfCheck.Of(_path, new DxfPlan { MostSides = 60, Thickness = 5 });
            Assert.False(said["clean"].Value<bool>());
            Assert.StartsWith("too many lines (", Only(said, "problems"));
            Assert.Equal(new[] { 200.0, 100, 1, 1 }, Numbers(said, "widthMm", "heightMm", "pieces", "holes"));

            using (var large = File.Create(_path)) large.SetLength((60L << 20) + 1); // of noughts, which take no room on the disk
            Assert.Equal("it is too large to be looked at line by line",
                Assert.Throws<InvalidDataException>(() => DxfCheck.Of(_path, new DxfPlan())).Message);
        }

        [Fact]
        public void A_line_to_the_end_of_the_world_takes_no_longer()
        {
            var from = System.Diagnostics.Stopwatch.StartNew();
            var said = Checked(Rectangle(0, 0, 50, 30) + Circle(25, 15, 6) + Line(100, 0, 1e9, 1e9), thickness: 3);
            Assert.StartsWith("open contour: from (100, 0)", Only(said, "problems"));
            Assert.InRange(from.Elapsed.TotalSeconds, 0, 20);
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

        [Fact]
        public void Nothing_in_a_file_holds_the_server_up()
        {
            string Refused(string entities, string blocks, double seconds)
            {
                Write(entities, blocks: blocks);
                return Assert.Throws<InvalidDataException>(() => DxfCheck.Of(_path, new DxfPlan(), new Looking(TimeSpan.FromSeconds(seconds)))).Message;
            }
            // A block laid down 30000 x 30000 times, with a line in it and with nothing.
            string Laid(string name) => Entity("INSERT", "0", (2, name), (10, 0), (20, 0), (70, 30000), (71, 30000), (44, 5), (45, 5));
            string Block(string name, string holds) => "0\nBLOCK\n2\n" + name + "\n10\n0\n20\n0\n" + holds + "0\nENDBLK\n";
            // It is refused in 7 s, and in more on a PC that is busy with other things: for what is in it, not for how long it takes.
            Assert.Equal("there is more in it than can be looked at", Refused(Laid("A"), Block("A", Line(0, 0, 1, 1)), 120));
            Assert.Equal("it takes longer than 0.5 s to be looked through", Refused(Laid("A"), Block("A", ""), 0.5));

            // An arc no program draws.
            var from = System.Diagnostics.Stopwatch.StartNew();
            Assert.Equal(0, Number(Checked(Entity("ARC", "0", (10, 0), (20, 0), (40, 1e11), (50, 0), (51, 1)))["pieces"]));
            Assert.InRange(from.Elapsed.TotalSeconds, 0, 30);
        }

        [Fact]
        public void Thousands_of_lines_in_one_place_take_seconds()
        {
            var from = System.Diagnostics.Stopwatch.StartNew();
            var said = Checked(string.Concat(Enumerable.Range(1, 5000).Select(i => Line(0, 0, 1000, i))));
            Assert.Contains(Texts(said, "problems"), one => one.StartsWith("more than two lines meet at (0, 0)"));
            Assert.InRange(from.Elapsed.TotalSeconds, 0, 20);
        }

        [Fact]
        public void Thousands_of_lines_on_each_other_take_seconds()
        {
            var from = System.Diagnostics.Stopwatch.StartNew();
            var said = Checked(string.Concat(Enumerable.Repeat(Line(0, 0, 1000, 0), 3000)));
            Assert.Contains(Texts(said, "problems"), one => one.EndsWith("mm of lines lie on other lines, cut twice: near (500, 0)"));
            Assert.InRange(from.Elapsed.TotalSeconds, 0, 20);
        }

        [Fact]
        public void Many_contours_that_all_have_a_corner_in_one_place_are_joined()
        {
            // Two hundred thin triangles of loose lines, each with its point at the same place: 400 ends there.
            var said = Checked(string.Concat(Enumerable.Range(0, 200).Select(i =>
            {
                double Turn(double by) => (i + by) * Math.PI / 100;
                double ax = 100 * Math.Cos(Turn(0)), ay = 100 * Math.Sin(Turn(0)), bx = 100 * Math.Cos(Turn(0.5)), by = 100 * Math.Sin(Turn(0.5));
                return Line(0, 0, ax, ay) + Line(ax, ay, bx, by) + Line(bx, by, 0, 0);
            })));
            Assert.Contains(Texts(said, "problems"), one => one.StartsWith("more than two lines meet at (0, 0)"));
            Assert.DoesNotContain(Texts(said, "problems"), one => one.StartsWith("open contour"));
        }

        [Fact]
        public void Of_many_ends_in_one_place_the_nearest_belong_together()
        {
            // The same, each with its point a hair off the middle in its own way: all of them could be joined to any other.
            var random = new Random(3);
            var said = Checked(string.Concat(Enumerable.Range(0, 200).SelectMany(i =>
            {
                double Turn(double by) => (i + by) * Math.PI / 100;
                double x = 0.02 * Math.Cos(Turn(0.25)), y = 0.02 * Math.Sin(Turn(0.25));
                double ax = 100 * Math.Cos(Turn(0)), ay = 100 * Math.Sin(Turn(0)), bx = 100 * Math.Cos(Turn(0.5)), by = 100 * Math.Sin(Turn(0.5));
                return new[] { Line(x, y, ax, ay), Line(ax, ay, bx, by), Line(bx, by, x, y) };
            }).OrderBy(_ => random.Next())));
            Assert.Equal(200, Number(said["pieces"]));
            Assert.DoesNotContain(Texts(said, "problems"), one => one.StartsWith("open contour"));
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
            Write(Rectangle(0, 0, 50, 30, "CUT") + Circle(25, 15, 2, "Holes") + Line(0, 0, 9, 9, "MARK"));
            var said = Call(new JsonObject { ["path"] = _path, ["thickness"] = 5, ["cutLayers"] = " cut , holes" });
            Assert.StartsWith("1 hole narrower than the 5 mm plate, from 4 mm: at (25, 15)", Only(said, "tooThin"));
            Assert.Equal(1, Number(said["notCut"]));

            said = Call(new JsonObject
            {
                ["path"] = _path, ["cutLayers"] = "CUT,HOLES", ["size"] = "30 × 50.5 mm", ["pieces"] = 1, ["holes"] = 2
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
                         { ("thickness", -1), ("thickness", 1000.5), ("size", "600"), ("size", "60,5x20"), ("pieces", -1), ("holes", "two") })
                Assert.Contains("'" + name + "' must be",
                    Assert.Throws<ToolArgumentException>(() => Call(new JsonObject { ["path"] = _path, [name] = value })).Message);
        }

        private static JsonObject Call(JsonObject args)
        {
            var registry = ToolCatalog.Build();
            DxfExport.Follow(registry);
            Assert.True(registry.TryGet("check_dxf", out var tool));
            return (JsonObject)tool.Handler(args);
        }

        // ------------------------------------------------------------ drawings

        private JsonObject Checked(string entities, double thickness = 0, int? units = 4, string blocks = "", string unit = "mm",
            string[] cut = null, (double, double)? drawn = null, (double, double)? size = null, int? pieces = null,
            int? holes = null, string year = "AC1015", string tables = "")
        {
            Write(entities, units, blocks, year, tables);
            return DxfCheck.Of(_path, new DxfPlan
            {
                Unit = unit, Thickness = thickness, Cut = cut, Drawn = drawn, Size = size, Pieces = pieces, Holes = holes
            });
        }

        private void Write(string entities, int? units = 4, string blocks = "", string year = "AC1015", string tables = "")
        {
            File.WriteAllText(_path, "0\nSECTION\n2\nHEADER\n9\n$ACADVER\n1\n" + year + "\n" +
                                     (units == null ? "" : "9\n$INSUNITS\n70\n" + units + "\n") +
                                     "0\nENDSEC\n0\nSECTION\n2\nTABLES\n0\nTABLE\n2\nLAYER\n70\n9\n" + tables +
                                     "0\nENDTAB\n0\nENDSEC\n0\nSECTION\n2\nBLOCKS\n" + blocks + "0\nENDSEC\n" +
                                     "0\nSECTION\n2\nENTITIES\n" + entities + "0\nENDSEC\n0\nEOF\n");
        }

        private static string Entity(string kind, string layer, params (int code, object value)[] pairs)
        {
            return string.Concat(new (int code, object value)[] { (0, kind), (8, layer) }.Concat(pairs)
                .Select(one => string.Format(CultureInfo.InvariantCulture, "{0}\n{1}\n", one.code, one.value)));
        }

        /// <summary>A layer's own entry: off by a colour below nothing, frozen by the first of its flags.</summary>
        private static string Layer(string name, int flags = 0, int colour = 7)
        {
            return "0\nLAYER\n2\n" + name + "\n70\n" + flags + "\n62\n" + colour + "\n";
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

        /// <summary>The corners turned round the origin and moved.</summary>
        private static IEnumerable<(double x, double y, double bulge)> Turned(
            IEnumerable<(double x, double y, double bulge)> corners, double degrees, double x = 0, double y = 0)
        {
            double cos = Math.Cos(degrees * Math.PI / 180), sin = Math.Sin(degrees * Math.PI / 180);
            return corners.Select(one => (one.x * cos - one.y * sin + x, one.x * sin + one.y * cos + y, one.bulge));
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

        /// <summary>So wide, so high and so many metres of cut, but for what flattening its curves takes away.</summary>
        private static void Near(JsonObject said, double width, double height, double metres)
        {
            var found = Numbers(said, "widthMm", "heightMm", "cutMetres");
            Assert.InRange(found[0], width - 0.025, width + 0.025);
            Assert.InRange(found[1], height - 0.025, height + 0.025);
            Assert.InRange(found[2], metres - 0.0051, metres + 0.0051);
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
