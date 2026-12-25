using System;
using System.Collections.Generic;
using System.Linq;
using CorelMcp.Host;
using CorelMcp.Json;
using Xunit;

namespace CorelMcpHost.Tests
{
    /// <summary>What is seen along the cut line, on both sides of it.</summary>
    public sealed class PdfEdgeTests : PdfTests
    {
        private const string AllRound = "left from 0 to 50 mm; right from 0 to 50 mm; bottom from 0 to 90 mm; top from 0 to 90 mm";

        /// <summary>The same in so many drawn lines, one of which lies along the foot of it.</summary>
        private static string Sided(double by, int sides)
        {
            return string.Concat(Enumerable.Range(0, sides).Select(i => (2 * i + 1) * Math.PI / sides - Math.PI / 2).Select((angle, i) =>
                FormattableString.Invariant($"{by / Math.Cos(Math.PI / sides) * Math.Cos(angle):0.####} {by / Math.Cos(Math.PI / sides) * Math.Sin(angle):0.####} ") +
                (i == 0 ? "m " : "l "))) + "h ";
        }

        [Theory]
        [InlineData("0 0 90 50 re f", AllRound)]
        [InlineData("-3 -3 96 53 re f", "top from 0 to 90 mm")]
        [InlineData("-0.3 10 20 20 re f", "left from 10 to 30 mm, 0.3 mm past it")]
        [InlineData("0.4 10 20 20 re f", "left from 10 to 30 mm, 0.4 mm before it")]
        [InlineData("0 0 90 50 re f -3 -3 96 20 re f", "left from 17 to 50 mm; right from 17 to 50 mm; top from 0 to 90 mm")]
        [InlineData("q 0 0 90 50 re W n -3 -3 96 56 re f Q", AllRound)]
        [InlineData("0 10 20 10 re f 0.02 20.01 20 10 re f", "left from 10 to 30 mm")] // side by side, as well as rounded numbers have it
        [InlineData("0 10 20 10 re f -0.3 21 20 10 re f", "left from 10 to 31 mm, up to 0.3 mm past it")]
        [InlineData("0 10 20 10 re f 0 23 20 10 re f", "left from 10 to 20 mm; left from 23 to 33 mm")]
        [InlineData("q 0 10 m 20 20 l 0 30 l h W n -3 -3 96 56 re f Q", "left from 10 to 30 mm")] // in a frame that isn't a rectangle
        [InlineData("q 0 10 m 20 20 l 0 30 l h W n -3 15 96 5 re W n -3 -3 96 56 re f Q", "left from 15 to 20 mm")] // and in another one
        [InlineData("1 0 0 0 K 4 w 2 10 m 2 30 l S", "left from 10 to 30 mm")] // a thick line
        [InlineData("1 0 0 0 K 4 w 2 J 2 10 m 2 30 l S", "left from 8 to 32 mm")] // and half its width more at its ends
        [InlineData("1 0 0 0 K 4 w 1 J 2 10 m 2 30 l S", "left from 10 to 30 mm")] // round ends touch the line in one place
        public void What_ends_at_the_cut_line_is_told_with_where(string drawing, string where)
        {
            var said = Look(Card("1 0 0 0 k " + drawing));
            Assert.False(said["clean"].Value<bool>());
            Assert.Equal(Ends + where, All(said));
        }

        [Fact]
        public void A_page_that_is_turned_has_its_sides_where_they_are_shown()
        {
            string Told(int turn, string drawing) => All(Look(Card("1 0 0 0 k " + drawing, boxes: "/Rotate " + turn + " /TrimBox [" +
                Points(3, 3, 93, 53) + "] /BleedBox [" + Points(0, 0, 96, 56) + "]")));
            // The left side as it is drawn, 10 to 30 mm from its foot, on a card of 90 x 50.
            const string left = "0 10 20 20 re f";
            Assert.Equal(Ends + "top from 10 to 30 mm", Told(90, left)); // a quarter with the clock
            Assert.Equal(Ends + "right from 20 to 40 mm", Told(180, left));
            Assert.Equal(Ends + "bottom from 20 to 40 mm", Told(270, left));
            Assert.Equal(Ends + "bottom from 20 to 40 mm", Told(-90, left));
        }

        [Fact]
        public void A_page_in_a_larger_unit_is_judged_in_mm()
        {
            var said = Look(Card("1 0 0 0 k 0 1 2 2 re f", boxes: "/UserUnit 10 /TrimBox [" + Points(3, 3, 93, 53) + "] /BleedBox [" + Points(0, 0, 96, 56) + "]"));
            Assert.Equal(Ends + "left from 10 to 30 mm", All(said));
        }

        [Fact]
        public void Only_what_fills_the_bleed_fills_it()
        {
            // An outline at the bleed's edge, a line across it, a half of it: the box round each is as large as the bleed.
            foreach (var other in new[] { "0 0 0 1 K 0.1 w -3 -3 96 56 re S", "0 0 0 1 K 0.1 w -3 -3 m 93 53 l S" })
                Assert.StartsWith(Ends + "left from 0 to 50 mm", All(Look(Card("1 0 0 0 k 0 0 90 50 re f " + other))));
            Assert.Equal(Ends + "right from 0 to 50 mm; bottom from 2 to 90 mm; top from 89 to 90 mm",
                All(Look(Card("1 0 0 0 k 0 0 90 50 re f -3 -3 m -3 53 l 93 53 l h f"))));
        }

        [Fact]
        public void What_lies_past_the_cut_line_is_what_lies_inside_it()
        {
            Assert.Equal("", All(Look(Card(Blue + "0 0 0 1 k -3 -3 96 56 re f"))));
            Assert.Equal("", All(Look(Card("1 0 0 0 k 10 10 20 20 re f")))); // nothing reaches it
            Assert.Equal("", All(Look(Card("1 0 0 0 k 10 10 20 20 re f 0 0 0 0 k 0 0 90 50 re f")))); // white on white
            // Black that ends where blue goes on; and white, which leaves a blue edge.
            Assert.Equal(Changes + "bottom from 20 to 30 mm; top from 20 to 30 mm", All(Look(Card(Blue + "0 0 0 1 k 20 0 10 50 re f"))));
            Assert.Equal(Changes + AllRound, All(Look(Card(Blue + "0 0 0 0 k 0 0 90 50 re f"))));
            // Colour that begins at the line.
            Assert.Equal(Changes + "left from 10 to 30 mm", All(Look(Card("1 0 0 0 k -3 10 3 20 re f"))));
            // Two blues nobody tells apart, and one in the inks of the other's name.
            Assert.Equal("", All(Look(Card(Blue + "1 0.62 0.03 0 k 20 0 10 50 re f"))));
            Assert.Equal("", All(Look(Card("0.5 g -3 -3 96 56 re f 0.5 0.5 0.5 rg 20 0 10 50 re f"))));
        }

        [Fact]
        public void What_is_covered_is_not_seen()
        {
            // Under the blue all kinds of things end; under what lets it through they are seen.
            Assert.Equal("", All(Look(Card("0 0 0 1 k 20 0 10 50 re f 0 20 90 5 re f " + Blue))));
            const string half = "/ExtGState << /Half << /ca 0.5 >> /Full << /ca 1 >> /None << /ca 0 >> /Dark << /BM /Multiply >> >>";
            Assert.Equal(Changes + "bottom from 20 to 30 mm; top from 20 to 30 mm",
                All(Look(Card("0 0 0 1 k -3 -3 96 56 re f 1 0 0 rg 20 0 10 50 re f /Half gs 0 0 1 rg -3 -3 96 56 re f", half))));
            // A shadow that ends at the line, one that goes on, and one nobody sees.
            Assert.Equal(Changes + "bottom from 20 to 30 mm; top from 20 to 30 mm", All(Look(Card(Blue + "/Half gs 0 0 0 1 k 20 0 10 50 re f", half))));
            Assert.Equal("", All(Look(Card(Blue + "/Half gs 0 0 0 1 k 20 -3 10 56 re f", half))));
            Assert.Equal("", All(Look(Card(Blue + "/None gs 0 0 0 1 k 20 0 10 50 re f", half))));
            // What only darkens: black does, white doesn't.
            Assert.Equal(Changes + "bottom from 20 to 30 mm; top from 20 to 30 mm", All(Look(Card(Blue + "/Dark gs 0 g 20 0 10 50 re f", half))));
            Assert.Equal("", All(Look(Card(Blue + "/Dark gs 1 g 20 0 10 50 re f", half))));
        }

        [Fact]
        public void White_that_prints_nothing_hides_nothing()
        {
            const string over = "/ExtGState << /Over << /OP true /OPM 1 >> /Old << /OP true /OPM 0 >> >> /ColorSpace << /Pink [/Separation /Pink /DeviceCMYK 9 0 R] >>";
            const string white = " gs 0 0 0 0 k 0 0 90 50 re f";
            Assert.DoesNotContain("cut line", All(Look(Card(Blue + "/Over" + white, over))));
            Assert.Contains(Changes, All(Look(Card(Blue + "/Old" + white, over)))); // it takes the blue out
            // A named ink over the blue leaves it there; on bare paper it is seen.
            Assert.Equal("", All(Look(Card(Blue + "/Over gs /Pink cs 1 scn 20 0 10 50 re f", over))));
            Assert.Equal(Ends + "bottom from 20 to 30 mm; top from 20 to 30 mm", All(Look(Card("/Over gs /Pink cs 1 scn 20 0 10 50 re f", over))));
        }

        [Fact]
        public void Colours_nobody_can_name_are_left_to_the_eye()
        {
            const string shades = "/Shading << /Fade << /ShadingType 2 /ColorSpace /DeviceRGB >> >> /ColorSpace << /Pink [/Separation /Pink /DeviceCMYK 9 0 R] >>";
            // A shade that ends where the blue goes on; one that goes on; one that ends where nothing follows.
            var said = Look(Card(Blue + "q 20 0 10 50 re W n /Fade sh Q", shades));
            Assert.Equal(("", May + "bottom from 20 to 30 mm; top from 20 to 30 mm"), (All(said), All(said, "notes")));
            Assert.Null(Look(Card("q 20 -3 10 56 re W n /Fade sh Q", shades))["notes"]);
            Assert.Equal(Ends + "bottom from 20 to 30 mm; top from 20 to 30 mm", All(Look(Card("q 20 0 10 50 re W n /Fade sh Q", shades))));
            // An ink of its own beside another.
            Assert.Equal(May + "left from 10 to 30 mm", All(Look(Card(Blue + "/Pink cs 1 scn 0 10 20 20 re f", shades)), "notes"));
            Assert.Equal(Changes + "left from 10 to 30 mm", All(Look(Card("/Pink cs 1 scn -3 10 20 20 re f 0.3 scn 0 10 20 20 re f", shades))));
        }

        [Fact]
        public void Something_thin_along_the_line_is_told()
        {
            Assert.Equal(Lies + AllRound, All(Look(Card(Blue + "0 0 0 1 K 0.2 w 0 0 90 50 re S"))));
            Assert.Equal(Lies + "left from 10 to 30 mm", All(Look(Card("0 0 0 1 k 40 20 9 9 re f 0 0 0 1 K 0.1 w -0.2 10 m -0.2 30 l S"))));
            // For a plotter or a die, not for the press; and one that is far enough from it.
            const string spot = "/ColorSpace << /Cut [/Separation /CutContour /DeviceCMYK 9 0 R] >>";
            Assert.Equal("", All(Look(Card(Blue + "/Cut CS 1 SCN 0.2 w 0 0 90 50 re S", spot))));
            Assert.Equal("", All(Look(Card(Blue + "0 0 0 1 K 0.2 w 2 2 86 46 re S"))));
            // Crossing it is no fault.
            Assert.Equal("", All(Look(Card(Blue + "0 0 0 1 K 0.2 w -3 10 m 40 40 l S -3 20 m 40 20 l S"))));
        }

        [Theory]
        [InlineData("-3 10 m 20 10 l 20 13 l -3 33 l h f")] // 41 degrees
        [InlineData("-3 -3 m -3 10 l 30 -3 l h f")] // 21
        [InlineData("20 -3 m 23 -3 l 50 3 l 47 3 l h f")] // 12
        public void What_runs_across_the_line_aslant_goes_on(string drawing)
        {
            var said = Look(Card("1 0 0 0 k " + drawing));
            Assert.Equal("", All(said));
            Assert.Null(said["notes"]);
        }

        [Fact]
        public void What_runs_nearly_along_the_line_does_not()
        {
            // 1 mm in 60: at the line for some of its way
            Assert.StartsWith(Ends + "bottom from ", All(Look(Card("1 0 0 0 k 10 0.5 m 70 -0.5 l 70 20 l 10 20 l h f"))));
        }

        [Fact]
        public void A_bend_that_only_touches_the_line_does_not_end_there()
        {
            // Its foot so far past the bottom's cut line, or before it; in the ink that is set, or as a line round it. It is no fault, only
            // noted: that it comes just to the line, or that it goes past that and is cut through.
            string At(double past, string round, double by = 20, string paint = "f") =>
                Cut(Card("1 0 0 0 k 1 0 0 0 K " + FormattableString.Invariant($"q 1 0 0 1 45 {by - past} cm ") + round + paint + " Q"));
            foreach (var past in new[] { -2, -0.5, -0.33, -0.04, 0, 0.02, 0.2, 0.5, 1, 2, 2.9, 15 })
                foreach (var (paint, pen) in new[] { ("f", 0), ("0.12 w S", 0.06), ("4 w S", 2), ("1 j 4 w S", 2), ("W n -45 -45 90 90 re f", 0) })
                {
                    string Noted(double ends) => ends < -0.1 || ends > 2.8 ? "" : FormattableString.Invariant(
                        $"{(ends <= 0.1 ? "touches" : $"stops {Math.Round(ends, 1)} mm")} bottom from {25 - pen:0} to {65 + pen:0} mm");
                    Assert.Equal((past, paint, Noted(past + pen)), (past, paint, At(past, Round(20), 20, paint)));
                    Assert.Equal((past, paint, Noted(past + pen)), (past, paint, At(past, Sided(20, 48), 20, paint)));
                }
            Assert.Equal("touches bottom from 25 to 65 mm", Cut(Card(Blue + "0 0 0 1 k q 1 0 0 1 45 20 cm " + Round(20) + "f Q")));
            // One that is so large that it goes along the line for long is as good as straight; and so is one with corners that are seen.
            Assert.Equal("touches bottom from 0 to 90 mm", At(0, Round(180), 180));
            Assert.StartsWith("ends bottom from 3", At(0, Round(250), 250));
            Assert.StartsWith("ends bottom from 3", At(0, Sided(250, 400), 250));
            Assert.Equal("ends bottom from 41 to 49 mm", At(0, Sided(20, 16)));
            Assert.Equal("ends bottom from 37 to 53 mm", At(0, Sided(20, 8)));
            // Of a rectangle with round corners it is the side, however its corners are drawn, and of one with a hump where that isn't.
            Assert.Equal("ends", Cut(Card("1 0 0 0 k 0 10 m 0 30 l 0 32 2 34 4 34 c 20 34 l 20 6 l 4 6 l 2 6 0 8 0 10 c h f")));
            Assert.Equal("ends", Cut(Card("1 0 0 0 k 0 10 m 0 30 l 0.08 30.78 l 0.3 31.53 l 0.67 32.22 l 1.17 32.83 l 1.78 33.33 l 2.47 33.7 l " +
                                          "3.22 33.92 l 4 34 l 20 34 l 20 10 l h f")));
            Assert.Equal("ends left from 5 to 15 mm; left from 25 to 40 mm", Cut(Card("1 0 0 0 k 0 5 m 0 15 l 6 18 6 22 0 25 c 0 40 l 20 40 l 20 5 l h f")));
            // A side drawn as a bend that is none, as curves programs make of rectangles are.
            foreach (var side in new[] { "0 26 0 20 0 14", "0 30 0 14 0 14", "0 15 0 29 0 14" })
                Assert.Equal("ends left from 14 to 30 mm", Cut(Card("1 0 0 0 k 0 14 m 40 14 l 40 30 l 0 30 l " + side + " c f")));
            // Points on a straight side make no bend of it, one a hair aside neither.
            Assert.Equal("ends", Cut(Card("1 0 0 0 k 0 10 m 0 13 l 0 16 l 0.002 19 l 0 22 l 0 25 l 0 28 l 0 30 l 20 30 l 20 10 l h f")));
            // What a pen adds round its corner or its end is no bend on the side of the line itself: a frame may cut it off there.
            string Framed(string line) => Cut(Card("1 0 0 0 K q 0 0 90 50 re W n 8 w " + line + " S Q"));
            Assert.Equal("ends left from 14 to 44 mm", Framed("1 j 0 14 m 0 40 l 30 40 l"));
            Assert.Equal("ends left from 16 to 24 mm", Framed("1 J 0 20 m 30 20 l"));
            // A row of them that all touch it, one by the other, is an edge of its own.
            Assert.StartsWith("ends bottom from ", Cut(Card("1 0 0 0 k " + string.Concat(Enumerable.Range(0, 45).Select(i => "q 1 0 0 1 " + (1 + 2 * i) + " 1 cm " + Round(1) + "f Q ")))));
        }

        [Theory]
        // a round, a tip, a thin line, what is written in curves, a drop; they end in the bleed, by the cut, past the bleed or before the cut
        [InlineData("1 0 0 0 k q 1 0 0 1 4 20 cm {round 5} f Q", "stops 1 mm left from 15 to 25 mm")]
        [InlineData("1 0 0 0 k q 1 0 0 1 5.05 20 cm {round 5} f Q", "touches left from 15 to 25 mm")]
        [InlineData("1 0 0 0 k q 1 0 0 1 4.95 20 cm {round 5} f Q", "touches left from 15 to 25 mm")]
        [InlineData("1 0 0 0 k q 1 0 0 1 5.2 20 cm {round 5} f Q", "")]
        [InlineData("1 0 0 0 k q 1 0 0 1 2.1 20 cm {round 5} f Q", "")]
        [InlineData("1 0 0 0 k -0.97 20 m 10 23 l 7 20 l 10 17 l f", "stops 1 mm left from 17 to 23 mm")]
        [InlineData("1 0 0 0 k -0.97 20 m 10 20.4 l 10 19.6 l f", "stops 1 mm left at 20 mm")] // as sharp as a needle
        [InlineData("1 0 0 0 k -0.97 20 m 10 20.02 l 10 19.98 l f", "")] // and as thin as nothing
        [InlineData("1 0 0 0 K 0.3 w 0 20 m 30 20 l S", "touches left at 20 mm")]
        [InlineData("1 0 0 0 K 0.3 w -1 20 m 30 20 l S", "stops 1 mm left at 20 mm")]
        [InlineData("1 0 0 0 K 0.3 w -1 20 m -1 21 l 30 21 l 30 40 l -2 40 l S", "stops 2 mm left from 20 to 40 mm")] // one thing, however it winds
        [InlineData("1 0 0 0 K 0.3 w -3 20 m 30 20 l S", "")]
        [InlineData("1 0 0 0 K 0.3 w 0.5 20 m 30 20 l S", "")]
        [InlineData("1 0 0 0 K 0.3 w 20 -1.5 m 20 51.5 l S", "stops 1.5 mm bottom at 20 mm; 1.5 mm top at 20 mm")]
        [InlineData("1 0 0 0 K 0.3 w 20 20 m 90 20 l S 20 0 m 20 20 l S", "touches right at 20 mm; bottom at 20 mm")]
        // what it lies on, and what lies on it
        [InlineData("1 0 0 0 k -3 -3 96 56 re f 0 0 0 0 k q 1 0 0 1 4 20 cm {round 5} f Q", "stops 1 mm left from 15 to 25 mm")]
        [InlineData("1 0 0 0 k -3 -3 96 56 re f q 1 0 0 1 4 20 cm {round 5} f Q", "")] // nobody sees it
        [InlineData("1 0 0 0 k q 1 0 0 1 4 20 cm {round 5} f Q 0 1 0 0 k -3 -3 96 56 re f", "")]
        [InlineData("0 0 0 0 k q 1 0 0 1 4 20 cm {round 5} f Q 1 0 0 0 k 50 20 5 5 re f", "")]
        [InlineData("0 1 0 0 k -3 15 5 10 re f 1 0 0 0 k q 1 0 0 1 4 20 cm {round 5} f Q", "stops 1 mm left from 15 to 25 mm")]
        [InlineData("1 0 0 0 k q 1 0 0 1 4 20 cm {round 5} f Q 0 1 0 0 k -3 18 5 4 re f", "")] // its tip lies under something
        // a frame in which its tip isn't seen, one that cuts it off where the page is cut, and one it lies in as a whole
        [InlineData("q 0.6 0 60 50 re W n 1 0 0 0 k -0.97 20 m 10 23 l 7 20 l 10 17 l f Q", "")]
        [InlineData("q 0 0 60 50 re W n 1 0 0 0 k q 1 0 0 1 4 20 cm {round 5} f Q Q", "ends left from 17 to 23 mm")]
        [InlineData("q 1 0 0 1 4 20 cm {round 5} W n 1 0 0 0 k -99 -99 198 198 re f Q", "stops 1 mm left from 15 to 25 mm")]
        [InlineData("/Half gs 1 0 0 0 k q 1 0 0 1 4 20 cm {round 5} f Q", "stops 1 mm left from 15 to 25 mm")]
        [InlineData("/Cut cs 1 scn q 1 0 0 1 4 20 cm {round 5} f Q", "stops 1 mm left from 15 to 25 mm")]
        [InlineData("/Cut CS 1 SCN 0.3 w -1 20 m 30 20 l S", "")] // for a plotter
        // two that end as far out are told together, others by themselves
        [InlineData("1 0 0 0 k q 1 0 0 1 4 12 cm {round 5} f Q q 1 0 0 1 4 18 cm {round 5} f Q", "stops 1 mm left from 7 to 23 mm")]
        [InlineData("1 0 0 0 k q 1 0 0 1 4 12 cm {round 5} f Q q 1 0 0 1 3 38 cm {round 5} f Q", "stops 1 mm left from 7 to 17 mm; 2 mm left from 33 to 43 mm")]
        public void What_is_cut_through_is_noted(string drawing, string told)
        {
            var with = "/ExtGState << /Half << /ca 0.5 >> >> /ColorSpace << /Cut [/Separation /CutContour /DeviceCMYK 9 0 R] >>";
            var said = Look(Card(drawing.Replace("{round 5}", Round(5)), with));
            if (!told.StartsWith("ends")) Assert.Equal("", All(said)); // never a fault by itself
            Assert.Equal(told, Cut(Card(drawing.Replace("{round 5}", Round(5)), with)));
        }

        [Fact]
        public void Things_strewn_over_a_page_are_not_told_one_by_one()
        {
            // Rounds that go out over the page's sides, so far each: a pattern somebody laid there; and as many that all go as far.
            string Strewn(Func<int, double> past) => Cut(Card("1 0 0 0 k " + string.Concat(Enumerable.Range(0, 16).Select(i =>
            {
                double along = 6 + i % 4 * 12, by = 4 - past(i);
                var (x, y) = i < 4 ? (by, along) : i < 8 ? (90 - by, along) : i < 12 ? (along * 1.7, by) : (along * 1.7, 50 - by);
                return FormattableString.Invariant($"q 1 0 0 1 {x} {y} cm ") + Round(4) + "f Q ";
            }))));
            Assert.Equal("", Strewn(i => 0.4 + i * 7 % 16 * 0.45));
            Assert.Equal("", Strewn(i => 3));
            Assert.Equal("stops 1.5 mm left from 14 to 22 mm", Strewn(i => i == 1 ? 1.5 : -1));
        }

        [Fact]
        public void A_small_bleed_is_looked_at_as_a_large_one()
        {
            string Told(double bleed, double past, double x = 10, double wide = 60) => Cut(Card(FormattableString.Invariant(
                $"1 0 0 0 k {x} {-past} {wide} {20 + past} re f"), bleed: bleed));
            foreach (var bleed in new[] { 0.15, 0.25, 0.3, 0.5, 0.6, 1, 2, 5 })
            {
                Assert.Equal((bleed, "ends bottom from 10 to 70 mm"), (bleed, Told(bleed, 0)));
                Assert.Equal((bleed, ""), (bleed, Told(bleed, bleed)));
                Assert.Equal((bleed, ""), (bleed, Told(bleed, bleed + 1)));
            }
            Assert.Equal("ends bottom from 10 to 70 mm, 0.2 mm past it", Told(0.5, 0.2));
            Assert.Equal("short 0.6 mm bottom from 10 to 70 mm", Told(1, 0.6));
            Assert.Equal("bare bottom from 10 to 70 mm", Told(0.05, 0.05)); // as good as none
        }

        [Fact]
        public void What_goes_only_some_way_into_the_bleed_is_told()
        {
            string Told(string drawing, PdfPlan plan = null, string boxes = null) => Cut(Card("1 0 0 0 k " + drawing, boxes: boxes), plan);
            // One edge, that something crosses: the short part of it is as wrong as the long one.
            Assert.Equal("short 2.5 to 2.7 mm bottom from 0 to 40 mm; 2.7 mm bottom from 43 to 50 mm",
                Told("-4 -2.4 m 94 -3.05 l 94 30 l -4 30 l f 0 0 0 1 k 40 -3 3 10 re f 50 -3 43 10 re f"));
            Assert.Equal(Short + "1 mm left from 10 to 30 mm", All(Look(Card("1 0 0 0 k -1 10 20 20 re f"))));
            // What goes farthest is what a cut that is off meets, whatever ends before it.
            Assert.Equal("short 2 mm", Told("-2 10 20 20 re f 0 15 10 5 re f"));
            Assert.Equal("short 2 mm left from 10 to 20 mm; 1 mm left from 20 to 30 mm", Told("-2 10 20 10 re f -1 20 20 10 re f"));
            // A little of it is noted: 6 mm, though not where there is as much again beside it, unless that ends elsewhere.
            Assert.Equal("stops 1 mm left from 10 to 16 mm", Told("-1 10 20 6 re f"));
            Assert.Equal("short 0.9 mm left from 10 to 16 mm; 1.1 mm left from 24 to 30 mm", Told("-0.92 10 20 6 re f -1.08 24 20 6 re f"));
            Assert.Equal("stops 1 mm left from 10 to 16 mm; 2 mm left from 24 to 30 mm", Told("-1 10 20 6 re f -2 24 20 6 re f"));
            // As far as was asked for is enough, or as shops ask for when nobody did; and more than that need only be there.
            const string wide = "/TrimBox [14.173 14.173 255.118 147.402] /BleedBox [0 0 272.126 158.74]"; // 5 mm on the left and at the foot
            Assert.Equal("", Told("-2 10 20 20 re f", new PdfPlan { Bleed = 2 }));
            Assert.Equal("", Told("-1.85 10 20 20 re f", new PdfPlan { Bleed = 2 }));
            Assert.Equal("short 1.7 mm", Told("-1.7 10 20 20 re f", new PdfPlan { Bleed = 2 }));
            Assert.Equal("stops 3 mm left from 8 to 28 mm", Told("-1 10 20 20 re f", null, wide));
            Assert.Equal("short 2 mm left from 8 to 28 mm", Told("0 10 20 20 re f", null, wide));
            Assert.Equal("", Told("-1 10 20 20 re f", new PdfPlan { Bleed = 3 }, wide));
            Assert.EndsWith("short 3 mm left from 8 to 28 mm", Told("-1 10 20 20 re f", new PdfPlan { Bleed = 5 }, wide));
            // Where something is seen again farther out nobody meets paper: it is cut through all the same.
            Assert.Equal("stops 1 mm", Told("-1 10 20 20 re f -3 10 1.5 20 re f"));
            Assert.Equal("short 1 mm left from 10 to 20 mm", Told("-1 10 20 20 re f -3 20 1.5 10 re f"));
            // A line farther out is no more of it, and a thin white one across it no end. What little goes on parts no edge.
            Assert.Equal("short 1 mm", Told("-1 10 20 20 re f 0 0 0 1 k -2.3 5 0.3 40 re f"));
            Assert.Equal("", Told("-2.9 10 30 20 re f 0 0 0 0 k -1.3 5 0.2 40 re f"));
            Assert.Equal("short 2.5 mm", Told("-2.5 10 30 20 re f 0 0 0 0 k -1.3 5 0.2 40 re f"));
            Assert.Equal("short 1 mm, stops 2.5 mm left from 19 to 20 mm", Told("-1 10 20 20 re f -2.5 19 20 0.8 re f")); // but it is cut through
        }

        /// <summary>Things as large as that, so far from one to the next; those of every second row are moved by so much.</summary>
        private static string Many(double wide, double high, double across, double up, double x, double y, double moved = 0, double to = 1000)
        {
            var many = "";
            for (var row = 0; y + row * up < 60; row++)
                for (var at = x + (row % 2) * moved; at < 100 && at + wide <= to; at += across)
                    many += FormattableString.Invariant($"{at:0.###} {y + row * up:0.###} {wide} {high} re ");
            return many + "f ";
        }

        [Theory]
        // bricks on grey: an edge of every second row at the line, or by it; all of them on white
        [InlineData("0 0 0 0.2 k -3 -3 96 56 re f 0 0.8 0.8 0 k ", 11, 4, 12, 5, -11, -4, 6, "pattern left from 6 to 10 mm; left from 16 to 20 mm; ")]
        [InlineData("0 0 0 0.2 k -3 -3 96 56 re f 0 0.8 0.8 0 k ", 11, 4, 12, 5, -10.7, -4, 6, "pattern left from 6 to 10 mm; left from 16 to 20 mm; ")]
        [InlineData("0 0.8 0.8 0 k ", 11, 4, 12, 5, -11, -4, 6, "pattern left from 6 to 10 mm; left from 16 to 20 mm; ")]
        // a chessboard of 5 mm that goes on, and stripes across; stripes with less between them than the bleed is wide, and with more
        [InlineData("0 0 0 1 k ", 5, 5, 10, 5, -5, -5, 5, "pattern left from 0 to 50 mm; right from 0 to 50 mm; ")]
        [InlineData("0 0 0 1 k ", 4, 56, 6, 60, -4.2, -3, 0, "pattern left from 0 to 50 mm")]
        [InlineData("0 0 0 1 k ", 4, 56, 8, 60, -0.2, -3, 0, "pattern left from 0 to 50 mm")]
        [InlineData("0 0 0 1 k ", 4, 56, 8, 60, -1.2, -3, 0, "stops 1.2 mm left from 0 to 50 mm")]
        // and thin lines, one of which nearly always lies there
        [InlineData("0 0 0 1 k ", 0.3, 56, 2, 60, -2.1, -3, 0, "pattern left from 0 to 50 mm")]
        public void A_pattern_ends_where_it_does_as_long_as_it_goes_on(string before, double wide, double high, double across, double up, double x,
            double y, double moved, string told)
        {
            var said = Look(Card(before + Many(wide, high, across, up, x, y, moved)));
            Assert.Equal("", All(said));
            Assert.Contains(told, Cut(Card(before + Many(wide, high, across, up, x, y, moved))));
        }

        [Fact]
        public void What_makes_a_pattern_is_how_large_its_things_are()
        {
            string Told(string drawing) => Cut(Card(drawing));
            // Stripes of 9 mm side by side, each in another colour, or a hair wider; the frame that cuts them off doesn't matter.
            string Rainbow(double at, double wider = 0) => string.Concat(Enumerable.Range(0, 12).Select(i => FormattableString.Invariant(
                $"0 {0.1 * (i % 7) + 0.2:0.0} {(i % 2 == 0 ? 0.9 : 0.1)} 0 k {at + 9 * i} -30 {9 + wider * (i % 2)} 110 re f ")));
            Assert.Equal("pattern left from 0 to 50 mm; right from 0 to 50 mm", Told(Rainbow(-9)));
            Assert.Equal("pattern left from 0 to 50 mm; right from 0 to 50 mm", Told("q -3 -3 96 56 re W n " + Rainbow(-9, 0.04) + "Q"));
            Assert.StartsWith("changes left from 0 to 50 mm", Told("0 0 0 1 k -3 -3 10 56 re f " + Rainbow(0).Replace(" 9 110 re", " 8 110 re")));
            // Aslant by 6 degrees they are cut off anywhere.
            Assert.Equal("", Told("0 0 0 1 k q 0.99452 0.10453 -0.10453 0.99452 45 0 cm " + Many(4, 200, 9, 300, -80, -70, to: 90) + "Q"));
            // Three side by side that end by the cut were put there; five are a pattern, and so are three that go on past it elsewhere.
            string Row(int count, double last) => "0 0 0 1 k " + Many(10, 20, 15, 100, last - 10 - 15 * (count - 1), 10, to: last + 1);
            Assert.Equal("ends right from 10 to 30 mm, 0.3 mm before it", Told(Row(3, 89.7)));
            Assert.Equal("ends right from 10 to 30 mm, 0.3 mm before it", Told(Row(4, 89.7)));
            Assert.Equal("pattern right from 10 to 30 mm", Told(Row(5, 89.7)));
            Assert.Equal("pattern right from 10 to 30 mm", Told(Row(3, 89.7) + "-4 10 10 20 re f"));
            Assert.Equal("ends right from 10 to 30 mm", Told(Row(6, 90))); // where the page is cut to a hair nobody's pattern ends
            Assert.Equal("ends right from 10 to 30 mm, 0.3 mm past it", Told(Row(3, 90.3)));
            // The lines of a table are none, however many; those that go on past the cut are.
            string Table(double from, double step) => "0 0 0 1 K 0.2 w " + string.Concat(Enumerable.Range(0, 12).Select(i =>
                FormattableString.Invariant($"{from + step * i} -4 m {from + step * i} 54 l S ")));
            Assert.Equal("line right from 0 to 50 mm", Told(Table(2, 8)));
            Assert.Equal("pattern right from 0 to 50 mm", Told(Table(-2.5, 92.5 / 11)));
            // What begins by the cut is followed by the next one as far on as it is from one to the other: past the bleed, or in it.
            Assert.Equal("pattern right from 0 to 50 mm", Told("0 0 0 1 k " + Many(0.6, 56, 3.4, 100, 1.15, -3, to: 91)));
            Assert.Equal("line right from 0 to 50 mm", Told("0 0 0 1 k " + Many(0.6, 56, 3.2, 100, 3.15, -3, to: 91)));
        }

        [Theory]
        // drawn as far as the page is cut, or a mm more; with stripes, though they would have ended there themselves
        [InlineData(5, 5, 10, 5, 0, 0, 5, 90, "ends left from 0 to 5 mm; left from 10 to 15 mm; ")]
        [InlineData(5, 5, 10, 5, -1, -1, 5, 91, "short 1 mm left from 0 to 4 mm; 1 mm left from 9 to 14 mm; ")]
        [InlineData(4, 56, 6, 60, 0, -3, 0, 1000, "ends left from 0 to 50 mm")]
        [InlineData(4, 56, 8, 60, 0, -3, 0, 1000, "ends left from 0 to 50 mm")]
        [InlineData(4, 56, 5, 60, -1, -3, 0, 1000, "short 1 mm left from 0 to 50 mm")]
        // two of them are no pattern
        [InlineData(20, 20, 30, 30, 0, 10, 0, 60, "ends; left from 40 to 50 mm")]
        public void One_that_does_not_go_on_ends_as_anything_else(double wide, double high, double across, double up, double x, double y, double moved,
            double to, string told)
        {
            Assert.StartsWith(told, Cut(Card("0 0 0 1 k " + Many(wide, high, across, up, x, y, moved, to))));
        }

        [Fact]
        public void What_only_looks_as_a_pattern_does_is_none()
        {
            // The frame cuts it off, not its own edge; and what is of another size.
            var many = Many(11, 4, 12, 5, -11, -4, 6);
            Assert.StartsWith("ends left from 1 to 5 mm; left from 11 to 15 mm; ", Cut(Card("0 0 0 1 k q 0 0 90 50 re W n " + many + " Q")));
            Assert.StartsWith("ends left from 2 to 5 mm; left from 11 to 15 mm; ", Cut(Card("0 0 0 1 k q 0 2 m 0 48 l 90 48 l 90 0 l h W n " + many + " Q")));
            const string odd = "0 10 11 20 re f ";
            Assert.Equal("ends", Cut(Card("0 0 0 1 k " + Many(11.4, 4, 24, 40, 24, 2) + odd)));
            Assert.DoesNotContain("ends", Cut(Card("0 0 0 1 k " + Many(11, 4, 12, 40, -12, 2) + odd))); // but this is one
            // Three as wide as the page, each some mm aside.
            Assert.Equal("ends right from 10 to 30 mm", Cut(Card("0 0 0 1 k 2 40 93 5 re f -3 10 93 20 re f -6 2 93 3 re f")));
        }

        [Fact]
        public void A_page_without_a_bleed_is_noted_when_nobody_asked_for_one()
        {
            var card = Card(Blue, bleed: 0);
            Assert.Equal(("", Bare + AllRound), (All(Look(card)), All(Look(card), "notes")));
            Assert.Equal(("", ""), (All(Look(card, new PdfPlan { Bleed = 0 })), All(Look(card, new PdfPlan { Bleed = 0 }), "notes")));
            Assert.Equal(Bare + "left from 10 to 30 mm", All(Look(Card("1 0 0 0 k 0 10 20 20 re f 0 0 0 0 k 0 0 90 5 re f", bleed: 0)), "notes"));
            Assert.Null(Look(Card("1 0 0 0 k 1 1 88 48 re f", bleed: 0))["notes"]);
            // On white nothing is seen of what only gives its hue to it.
            Assert.Equal("", Cut(Card("1 g 0 0 90 50 re f /Odd gs 1 0 0 0 k 0 10 20 20 re f", "/ExtGState << /Odd << /BM /Hue >> >>", bleed: 0)));
            // Some of a page's shapes: they are as large as they are.
            Assert.Equal("only some of the page's shapes went out, so what it measures was held to nothing",
                All(Look(card, new PdfPlan { Part = true }), "notes"));
        }

        /// <summary>Yellow out to the bleed's edge, and what comes after it in cyan.</summary>
        private const string Sun = "0 0 1 0 k -3 -3 96 56 re f 1 0 0 0 k ";

        [Theory]
        // the same contours, what lies in two of them out of it or not; and one that runs the other way round
        [InlineData("0 10 40 20 re 0 15 30 10 re f*", "ends left from 10 to 15 mm; left from 25 to 30 mm")]
        [InlineData("0 10 40 20 re 0 15 30 10 re f", "ends")]
        [InlineData("0 10 40 20 re 0 25 m 30 25 l 30 15 l 0 15 l h f", "ends left from 10 to 15 mm; left from 25 to 30 mm")]
        [InlineData("1 0 0 0 K 0 w 0 10 40 20 re 0 15 30 10 re B*", "ends left from 10 to 15 mm; left from 25 to 30 mm, line left from 15 to 25 mm")]
        [InlineData("1 0 0 0 K 0 w 0 10 40 20 re 0 15 30 10 re b*", "ends left from 10 to 15 mm; left from 25 to 30 mm, line left from 15 to 25 mm")]
        [InlineData("1 0 0 0 K 0 w 0 10 40 20 re 0 15 30 10 re B", "ends")]
        [InlineData("q 0 10 40 20 re 0 15 30 10 re W* n -3 -3 96 56 re f Q", "ends left from 10 to 15 mm; left from 25 to 30 mm")]
        [InlineData("q 0 10 40 20 re 0 15 30 10 re W n -3 -3 96 56 re f Q", "ends")]
        // a frame that touches the line in one place, one that crosses it, one in another, and all that nothing is left of
        [InlineData("q 0 20 m 20 40 l 40 20 l 20 0 l h W n -3 -3 96 56 re f Q", "touches left from 0 to 40 mm; bottom from 0 to 40 mm")]
        [InlineData("q -3 20 m 20 43 l 43 20 l 20 -3 l h W n 0 10 40 20 re f Q", "ends left from 17 to 23 mm")]
        [InlineData("q -3 20 m 20 43 l 43 20 l 20 -3 l h W n -3 10 m 40 10 l 40 20 l -3 20 l -3 19 l h W n 0 -3 90 56 re f Q", "ends left from 17 to 20 mm")]
        [InlineData("-3 -3 96 56 re f 0 0 0 1 k q W n 0 10 40 20 re f Q", "")]
        [InlineData("-3 -3 96 56 re f 0 0 0 1 k q 10 10 5 5 re W n q -3 10 9 9 re W n 0 10 40 20 re f Q Q", "")]
        // through a crack between two that touch, as well as rounded numbers have it, nothing is seen; through a gap it is
        [InlineData(Sun + "0 10 40 10 re f -3 20 3 10 re f 0 20 40 1.5 re f 0 21.505 40 8.495 re f", "changes left from 10 to 20 mm")]
        [InlineData(Sun + "0 10 40 10 re f -3 20 3 10 re f 0 20 40 1.5 re f 0 21.55 40 8.45 re f", "changes left from 10 to 22 mm")]
        // of two that end one before the other what goes farthest counts
        [InlineData("-0.3 10 40 20 re f 0 0 0 1 k 0.2 10 40 20 re f", "ends, 0.3 mm past it")]
        // what only begins in the bleed, or lies in it
        [InlineData("-3 10 1 20 re f", "")]
        [InlineData("-2 10 1 20 re f", "")]
        [InlineData("-3 10 40 20 re f 0 0 0 1 k -3 10 1.5 20 re f", "")]
        // where something ends that nobody sees, nothing does
        [InlineData("-0.8 10 40 20 re f /None gs -0.95 10 40 20 re f", "short 0.8 mm")]
        // what ends aslant there is one
        [InlineData("20 5 m -0.6 5 l -1.6 30 l 20 30 l h f", "short 0.6 to 1.6 mm left from 5 to 30 mm")]
        [InlineData("20 5 m -0.6 5 l -0.6 12 l -2.1 12 l -2.1 20 l 20 20 l h f", "stops 0.6 mm left from 5 to 12 mm; 2.1 mm left from 12 to 20 mm")]
        public void Any_form_ends_where_it_does(string drawing, string told)
        {
            Assert.Equal(told, Cut(Card("1 0 0 0 k 60 20 5 5 re f " + drawing, "/ExtGState << /None << /ca 0 >> >>")));
        }

        [Theory]
        [InlineData("4 w 2 20 m 20 20 l S", "")] // cut off 2 mm from the line
        [InlineData("4 w 0 20 m 20 20 l S", "ends left from 18 to 22 mm")]
        [InlineData("4 w 2 J 2 20 m 20 20 l S", "ends left from 18 to 22 mm")]
        [InlineData("4 w 1 J 2 20 m 20 20 l S", "touches left from 18 to 22 mm")] // round, it only touches it
        [InlineData("10 w 1 J 1 20 m 20 20 l S", "")] // and passes it
        [InlineData("10 w 1 J 0 20 m 0 20 l S", "")] // a dot
        [InlineData("4 w 0 j 30 40 m 2 40 l 2 10 l 30 10 l S", "ends left from 8 to 42 mm")] // corners with their tips
        [InlineData("4 w 2 j 30 40 m 2 40 l 2 10 l 30 10 l S", "ends left from 10 to 40 mm")]
        [InlineData("4 w 1.2 M 30 40 m 2 40 l 2 10 l 30 10 l S", "ends left from 10 to 40 mm")]
        [InlineData("/Pens gs 30 40 m 2 40 l 2 10 l 30 10 l S", "ends left from 10 to 40 mm")]
        [InlineData("/Flat gs 30 40 m 2 40 l 2 10 l 30 10 l S", "ends left from 10 to 40 mm")]
        [InlineData("/Longer gs 2 20 m 20 20 l S", "ends left from 18 to 22 mm")]
        [InlineData("8 w 2 j 20 20 m 1 20 1 20.5 20 20.5 c 39 20.5 39 20 20 20 c h S", "")] // round a bend it is round
        // in the bleed half a line of 2 mm; a thin one that lies a little beside the cut, and one farther off
        [InlineData("2 w -1.8 10 m -1.8 30 l S", "")]
        [InlineData("0.1 w 0.25 10 m 0.25 30 l S", "line")]
        [InlineData("0.1 w -0.25 10 m -0.25 30 l S", "line")]
        [InlineData("0.1 w 0.7 10 m 0.7 30 l S", "")]
        [InlineData("0.1 w -0.7 10 m -0.7 30 l S", "")]
        // in an ink of its own a thin one is for a plotter, a thick one is a line as any other
        [InlineData("/Cut CS 1 SCN 1.005 w 0 10 m 0 30 l S", "")]
        [InlineData("/Cut CS 1 SCN 1.02 w 0 10 m 0 30 l S", "short 0.5 mm")]
        [InlineData("/Cut CS 1 SCN 3 w 1.5 10 m 1.5 30 l S", "ends")]
        public void A_line_ends_where_its_pen_leaves_off(string drawing, string told)
        {
            const string with = "/ColorSpace << /Cut [/Separation /CutContour /DeviceCMYK 9 0 R] >> " +
                "/ExtGState << /Pens << /LW 4 /LC 0 /LJ 0 /ML 1.2 >> /Flat << /LW 4 /LJ 2 >> /Longer << /LW 4 /LC 2 >> >>";
            Assert.Equal(told, Cut(Card("1 0 0 0 k 60 20 5 5 re f 1 0 0 0 K " + drawing, with)));
        }

        [Fact]
        public void A_drawing_in_the_drawing_is_framed_by_its_own_box_however_it_lies()
        {
            string Told(string matrix)
            {
                var made = Card("1 0 0 0 k /Form Do", "/XObject << /Form 5 0 R >>");
                made.Stream("/Subtype /Form /BBox [0 0 20 20] /Matrix [" + matrix + "]", "-99 -99 999 999 re f");
                return Cut(made);
            }
            Assert.Equal("ends", Told("1 0 0 1 0 10"));
            Assert.Equal("touches left from 10 to 38 mm", Told("0.7071 0.7071 -0.7071 0.7071 14.142 10")); // turned, a corner of it lies at the line
            Assert.Equal("", Told("0.7071 0.7071 -0.7071 0.7071 11 10")); // and now past it
            Assert.Equal("ends left from 20 to 30 mm", Told("0.5 0 0 0.5 0 20"));
        }

        [Fact]
        public void Patterns_reach_as_far_as_what_they_fill()
        {
            var made = Card("/Pattern cs /Tile scn 0 10 20 20 re f",
                "/Pattern << /Tile 5 0 R >>");
            made.Stream("/Type /Pattern /PatternType 1 /PaintType 1 /BBox [0 0 5 5] /XStep 5 /YStep 5 /Resources << >>", "1 0 0 rg 0 0 1 1 re f");
            Assert.Equal(Ends + "left from 10 to 30 mm", All(Look(made)));
        }

        [Fact]
        public void What_a_pattern_is_made_of_is_a_part_of_it()
        {
            // Its black begins at the cut line, as it happens.
            var made = Card(Blue + "/Pattern cs /Tile scn -3 10 40 20 re f", "/Pattern << /Tile 5 0 R >>");
            made.Stream("/Type /Pattern /PatternType 1 /PaintType 1 /BBox [0 0 99 99] /XStep 99 /YStep 99 /Matrix [" + Points(1) + " 0 0 " + Points(1) + " 0 0] /Resources << >>",
                "0 0 0 1 k 0 13 3 20 re f");
            Assert.Equal("", Cut(made));
        }

        [Fact]
        public void A_frame_of_bends_lets_through_what_lies_in_it()
        {
            // A circle of 10 mm round a place of the cut line, and in it another one that lies higher.
            string In(double higher) => FormattableString.Invariant($"q 1 0 0 1 0 {higher} cm ") + Round(10) + "W n ";
            Assert.Equal("ends", Cut(Card("1 0 0 0 k " + In(20) + "0 -20 90 50 re f Q")));
            Assert.Equal("", Cut(Card("1 0 0 0 k " + In(20) + "-3 -23 96 56 re f Q")));
            // One wholly on the page ends what lies in it, though that itself goes far past the cut.
            foreach (var (past, told) in new[] { (0.0, "touches"), (1.5, "stops 1.5 mm"), (-0.5, ""), (3, "") })
                foreach (var (x, y, where) in new[] { (10 - past, 20.0, ""), (80 + past, 20, "right from 10 to 30 mm"), (45, 10 - past, "bottom from 35 to 55 mm") })
                    Assert.Equal(told == "" ? "" : (told + " " + where).Trim(), Cut(Card("1 0 0 0 k " + FormattableString.Invariant($"q 1 0 0 1 {x} {y} cm ") +
                        Round(10) + "W n -99 -99 198 198 re f Q")));
            Assert.Equal("ends left from 18 to 30 mm", Cut(Card("1 0 0 0 k " + In(20) + In(8) + "0 -28 90 50 re f Q Q")));
            Assert.Equal("ends left from 18 to 22 mm", Cut(Card("1 0 0 0 k " + In(20) + In(8) + "0 -28 90 22 re f Q Q")));
            Assert.Equal("ends left from 5 to 38 mm", Cut(Card("1 0 0 0 k " + In(28) + "0 -28 90 50 re f Q 0 5 20 14 re f"))); // out of it again
            // Where nothing lies in it its bends are nobody's: what ends there isn't one of them.
            string Beside(double low, double from = 0) => Cut(Card(FormattableString.Invariant(
                $"1 0 0 0 k 0 10 20 20 re f q 1 0 0 1 20 20 cm {Round(20)}W n {from - 20} {low} 40 3 re f Q")));
            Assert.Equal("ends, touches bottom from 0 to 40 mm", Beside(-20));
            Assert.Equal("ends left from 10 to 19 mm; left from 21 to 30 mm", Beside(-1.5));
            // Nor by the cut, where something is seen through it only farther in.
            Assert.Equal("ends", Beside(-1.5, 0.3));
        }

        [Fact]
        public void What_turns_only_aslant_is_told_no_surer_than_what_ends_there()
        {
            // Up to the line one ink, from there on another; what they look like only the press knows. They begin 13 to 15 mm up, aslant.
            string Ink(string name) => "/" + name + " [/Separation /" + name + " /DeviceGray << /FunctionType 2 /Domain [0 1] /C0 [1] /C1 [0] /N 1 >>] ";
            string Two(string past) => Cut(Card("/One cs 1 scn 10 31.3 m 10 40 l -0.46 40 l -0.46 13.27 l f " + past + " -3 13.27 2.54 26.73 re f",
                "/ColorSpace << " + Ink("One") + Ink("Other") + ">>"));
            Assert.Equal("may change left from 13 to 40 mm", Two("/Other cs 1 scn"));
            // The other way round: that the first one ends aslant past the line makes nothing surer either.
            Assert.Equal("may change left from 15 to 40 mm", Cut(Card("/One cs 1 scn 0.46 15 9 25 re f /Other cs 1 scn 0.46 15 m -3 9.02 l -3 40 l 0.46 40 l f",
                "/ColorSpace << " + Ink("One") + Ink("Other") + ">>")));
        }

        [Fact]
        public void Where_a_frame_cuts_a_bend_off_it_is_nobodys()
        {
            // A field that ends at the cut line, and a circle that comes to it at 20 mm.
            string With(string frame) => Cut(Card("1 0 0 0 k 0 10 20 20 re f q " + frame + " re W n 1 0 0 1 160 20 cm " + Round(160) + "f Q"));
            Assert.Equal("ends left from 10 to 17 mm; left from 23 to 30 mm", With("-9 -9 200 90"));
            Assert.Equal("ends left from 10 to 20 mm; left from 23 to 30 mm", With("-9 20 200 60"));
            Assert.Equal("ends left from 10 to 17 mm; left from 20 to 30 mm", With("-9 -40 200 60"));
            Assert.Equal("ends", With("0.6 -9 200 90"));
        }

        [Fact]
        public void A_hundred_thousand_things_at_the_line_are_told_as_one()
        {
            var said = Look(Card("1 0 0 0 k " + string.Concat(Enumerable.Repeat("0 0 45 50 re f 1 1 89 3 re f ", 100000))));
            Assert.Equal(Ends + "left from 0 to 50 mm; right from 1 to 4 mm; bottom from 0 to 45 mm; top from 0 to 45 mm", All(said));
        }
    }
}
