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

        /// <summary>A circle of that size round 0, 0.</summary>
        private static string Round(double by)
        {
            var bow = by * 0.5523;
            return FormattableString.Invariant($"{by} 0 m {by} {bow} {bow} {by} 0 {by} c {-bow} {by} {-by} {bow} {-by} 0 c ") +
                   FormattableString.Invariant($"{-by} {-bow} {-bow} {-by} 0 {-by} c {bow} {-by} {by} {-bow} {by} 0 c h ");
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
            const string half = "/ExtGState << /Half << /ca 0.5 >> /Full << /ca 1 >> /None << /ca 0 >> /Dark << /BM /Multiply >> /Odd << /BM /Hue >> >>";
            Assert.Equal(Changes + "bottom from 20 to 30 mm; top from 20 to 30 mm",
                All(Look(Card("0 0 0 1 k -3 -3 96 56 re f 1 0 0 rg 20 0 10 50 re f /Half gs 0 0 1 rg -3 -3 96 56 re f", half))));
            // A shadow that ends at the line, one that goes on, and one nobody sees.
            Assert.Equal(Changes + "bottom from 20 to 30 mm; top from 20 to 30 mm", All(Look(Card(Blue + "/Half gs 0 0 0 1 k 20 0 10 50 re f", half))));
            Assert.Equal("", All(Look(Card(Blue + "/Half gs 0 0 0 1 k 20 -3 10 56 re f", half))));
            Assert.Equal("", All(Look(Card(Blue + "/None gs 0 0 0 1 k 20 0 10 50 re f", half))));
            // What only darkens: black does, white doesn't.
            Assert.Equal(Changes + "bottom from 20 to 30 mm; top from 20 to 30 mm", All(Look(Card(Blue + "/Dark gs 0 g 20 0 10 50 re f", half))));
            Assert.Equal("", All(Look(Card(Blue + "/Dark gs 1 g 20 0 10 50 re f", half))));
            // Laid over the blue in a way that isn't worked out here: it is left at that.
            Assert.Equal("", All(Look(Card(Blue + "/Odd gs 0 g 20 0 10 50 re f", half))));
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
        public void A_circle_is_judged_where_it_really_is()
        {
            string At(double x, double y) => FormattableString.Invariant($"1 0 0 0 k q 1 0 0 1 {x} {y} cm ") + Round(20) + "f Q";
            // It touches the line in one place, and only there it is told; the box round it lies along 40 mm.
            var told = All(Look(Card(At(45, 20))));
            Assert.StartsWith(Ends + "bottom from 4", told);
            Assert.DoesNotContain(";", told);
            Assert.EndsWith("to 46 mm", told);
            Assert.Equal("", All(Look(Card(At(45, 22))))); // near it
            Assert.Null(Look(Card(At(45, 5)))["problems"]); // across it, and out of the bleed
        }

        [Fact]
        public void What_goes_only_some_way_into_the_bleed_is_noted()
        {
            var said = Look(Card("1 0 0 0 k -1 10 20 20 re f"));
            Assert.Equal("", All(said));
            Assert.Equal(Stops + "1 mm left from 10 to 30 mm", All(said, "notes"));
            // What goes farthest is what a cut that is off meets, whatever ends before it.
            said = Look(Card("1 0 0 0 k -2 10 20 20 re f 0 15 10 5 re f"));
            Assert.Equal("", All(said));
            Assert.EndsWith(": 2 mm left from 10 to 30 mm", All(said, "notes"));
            said = Look(Card("1 0 0 0 k -2 10 20 10 re f -1 20 20 10 re f"));
            Assert.Equal(Stops + "2 mm left from 10 to 20 mm; 1 mm left from 20 to 30 mm", All(said, "notes"));
        }

        [Fact]
        public void A_page_without_a_bleed_is_noted_when_nobody_asked_for_one()
        {
            var card = Card(Blue, bleed: 0);
            Assert.Equal(("", Bare + AllRound), (All(Look(card)), All(Look(card), "notes")));
            Assert.Equal(("", ""), (All(Look(card, new PdfPlan { Bleed = 0 })), All(Look(card, new PdfPlan { Bleed = 0 }), "notes")));
            Assert.Equal(Bare + "left from 10 to 30 mm", All(Look(Card("1 0 0 0 k 0 10 20 20 re f 0 0 0 0 k 0 0 90 5 re f", bleed: 0)), "notes"));
            Assert.Null(Look(Card("1 0 0 0 k 1 1 88 48 re f", bleed: 0))["notes"]);
            // It may be that nothing of it is there.
            Assert.Equal("", Cut(Card("/Odd gs 1 0 0 0 k 0 10 20 20 re f", "/ExtGState << /Odd << /BM /Hue >> >>", bleed: 0)));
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
        [InlineData("q 0 20 m 20 40 l 40 20 l 20 0 l h W n -3 -3 96 56 re f Q", "")]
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
        [InlineData("-0.8 10 40 20 re f /None gs -0.95 10 40 20 re f", "stops 0.8 mm")]
        // what ends aslant there is one
        [InlineData("20 5 m -0.6 5 l -1.6 30 l 20 30 l h f", "stops 0.6 to 1.6 mm left from 5 to 30 mm")]
        [InlineData("20 5 m -0.6 5 l -0.6 12 l -2.1 12 l -2.1 20 l 20 20 l h f", "stops 0.6 mm left from 5 to 12 mm; 2.1 mm left from 12 to 20 mm")]
        public void Any_form_ends_where_it_does(string drawing, string told)
        {
            Assert.Equal(told, Cut(Card("1 0 0 0 k 60 20 5 5 re f " + drawing, "/ExtGState << /None << /ca 0 >> >>")));
        }

        [Theory]
        [InlineData("4 w 2 20 m 20 20 l S", "")] // cut off 2 mm from the line
        [InlineData("4 w 0 20 m 20 20 l S", "ends left from 18 to 22 mm")]
        [InlineData("4 w 2 J 2 20 m 20 20 l S", "ends left from 18 to 22 mm")]
        [InlineData("4 w 1 J 2 20 m 20 20 l S", "")] // round, it touches it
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
        [InlineData("/Cut CS 1 SCN 1.02 w 0 10 m 0 30 l S", "stops 0.5 mm")]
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
            Assert.Equal("", Told("0.7071 0.7071 -0.7071 0.7071 14.142 10")); // turned, a corner of it lies at the line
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
            Assert.Equal("ends left from 18 to 30 mm", Cut(Card("1 0 0 0 k " + In(20) + In(8) + "0 -28 90 50 re f Q Q")));
            Assert.Equal("ends left from 18 to 22 mm", Cut(Card("1 0 0 0 k " + In(20) + In(8) + "0 -28 90 22 re f Q Q")));
            Assert.Equal("ends left from 5 to 38 mm", Cut(Card("1 0 0 0 k " + In(28) + "0 -28 90 50 re f Q 0 5 20 14 re f"))); // out of it again
        }

        [Fact]
        public void A_hundred_thousand_things_at_the_line_are_told_as_one()
        {
            var said = Look(Card("1 0 0 0 k " + string.Concat(Enumerable.Repeat("0 0 45 50 re f 1 1 89 3 re f ", 100000))));
            Assert.Equal(Ends + "left from 0 to 50 mm; right from 1 to 4 mm; bottom from 0 to 45 mm; top from 0 to 45 mm", All(said));
        }
    }
}
