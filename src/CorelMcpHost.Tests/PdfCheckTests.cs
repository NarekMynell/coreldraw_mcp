using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using CorelMcp.Host;
using CorelMcp.Json;
using Xunit;

namespace CorelMcpHost.Tests
{
    /// <summary>What a print shop would call about is told, and nothing else is.</summary>
    public sealed class PdfCheckTests : PdfTests
    {
        // ------------------------------------------------------------ sizes

        [Fact]
        public void A_card_that_is_right_is_clean_and_its_numbers_are_told()
        {
            var said = Look(Card(Blue + "0 0 0 0 k 10 20 30 5 re f 0 0 0 1 K 0.25 w 10 10 m 80 10 l S"), new PdfPlan
            {
                Drawn = new List<(double, double)> { (90, 50) }, Bleed = 3, Colors = "cmyk", Curves = true
            });
            Assert.Equal("{\"clean\":true,\"pages\":1,\"sizeMm\":\"90 x 50\",\"bleedMm\":3,\"colors\":{\"cmyk\":2},\"thinnestLineMm\":0.25," +
                         "\"nearestToCutMm\":9.9}", BriefJson.Of(said));
        }

        [Fact]
        public void Every_page_is_measured()
        {
            var card = Card(Blue, pages: 3);
            Assert.Equal("90 x 50", Look(card)["sizeMm"].AsString());
            Assert.Equal("it measures 90 x 50 mm, not 100 x 50", All(Look(Card(Blue), new PdfPlan { Size = (100, 50) })));
            Assert.Equal("page 1 measures 90 x 50 mm, not 100 x 50", All(Look(card, new PdfPlan { Size = (100, 50) })));
            Assert.Equal("page 2 measures 90 x 50 mm, not 90 x 55", All(Look(card, new PdfPlan
            {
                Drawn = new List<(double, double)> { (90, 50), (90, 55), (90, 50) }
            })));
            Assert.Equal("3 pages, not 2", All(Look(card, new PdfPlan { Drawn = new List<(double, double)> { (90, 50), (90, 50) } })));
            card.Change(6, "<< /Type /Page /Parent 2 0 R /Contents 3 0 R /TrimBox [" + Points(3, 3, 83, 43) + "] >>");
            Assert.Equal("90 x 50 (2), 80 x 40 (1)", Look(card)["sizeMm"].AsString());
            card.Change(6, "<< /Type /Page /Parent 2 0 R /Contents 3 0 R /TrimBox [" + Points(3, 3, 93, 53) + "] >>");
            Assert.Equal("", All(Look(card, new PdfPlan { Size = (50, 90) }))); // either way round
            Assert.Equal("it measures 90 x 50 mm, not 50 x 90", // a drawn page lies as it was drawn
                All(Look(Card(Blue), new PdfPlan { Drawn = new List<(double, double)> { (50, 90) } })));
        }

        [Fact]
        public void A_page_on_its_side_and_one_in_a_larger_unit_measure_what_they_show()
        {
            Assert.Equal("50 x 90", Look(Card(Blue, boxes: "/Rotate 90 /TrimBox [" + Points(3, 3, 93, 53) + "]"))["sizeMm"].AsString());
            Assert.Equal("90 x 50", Look(Card(Blue, boxes: "/Rotate 180 /TrimBox [" + Points(3, 3, 93, 53) + "]"))["sizeMm"].AsString());
            var large = Look(Card(Blue, boxes: "/UserUnit 10 /TrimBox [" + Points(3, 3, 93, 53) + "] /BleedBox [" + Points(0, 0, 96, 56) + "]"));
            Assert.Equal("900 x 500", large["sizeMm"].AsString());
            Assert.Equal(30, large["bleedMm"].Value<double>());
            // So are its lines, its pictures, and how far off the cut something ends: 0.1 mm of it is 1 mm.
            var made = Card("0 0 0 1 K 0.05 w 10 10 m 40 10 l S q 50.8 0 0 25.4 0.1 15 cm /Photo Do Q", "/XObject << /Photo 5 0 R >>",
                boxes: "/UserUnit 10 /TrimBox [" + Points(3, 3, 93, 53) + "] /BleedBox [" + Points(0, 0, 96, 56) + "]");
            made.Stream("/Type /XObject /Subtype /Image /Width 600 /Height 400 /BitsPerComponent 8 /ColorSpace /DeviceGray /Filter /FlateDecode",
                PdfMade.Deflated(new byte[600 * 400]));
            var said = Look(made);
            Assert.Equal((0.5, 30.0, 1.0), (said["thinnestLineMm"].Value<double>(), said["lowestDpi"].Value<double>(), said["nearestToCutMm"].Value<double>()));
            Assert.Equal("", All(said)); // and not at the cut line
        }

        [Theory]
        [InlineData("/CropBox")]
        [InlineData("/CropBox [0 0 200 100] /TrimBox")]
        public void A_page_is_as_large_as_the_box_it_is_cut_to_whatever_corner_that_begins_at(string box)
        {
            foreach (var mm in new[] { new double[] { 3, 3, 93, 53 }, new double[] { 93, 53, 3, 3 }, new double[] { 3, 53, 93, 3 } })
                Assert.Equal("90 x 50", Look(Card(Blue, boxes: box + " [" + Points(mm) + "]"))["sizeMm"].AsString());
        }

        [Fact]
        public void What_reaches_past_the_paper_ends_with_it()
        {
            string Said(string boxes)
            {
                var said = Look(Card(Blue, boxes: boxes));
                return said["sizeMm"].AsString() + ", " + (said["bleedMm"]?.Value<double>() ?? 0);
            }
            // The paper is 96 x 56 mm.
            Assert.Equal("90 x 50, 3", Said("/TrimBox [" + Points(3, 3, 93, 53) + "] /BleedBox [" + Points(-7, -7, 103, 63) + "]"));
            Assert.Equal("93 x 53, 0", Said("/TrimBox [" + Points(3, 3, 193, 153) + "] /BleedBox [" + Points(-7, -7, 103, 63) + "]"));
            Assert.Equal("93 x 53, 0", Said("/TrimBox [" + Points(-100, -100, 93, 53) + "] /BleedBox [" + Points(-7, -7, 103, 63) + "]"));
            Assert.Equal("96 x 56, 0", Said("/TrimBox [" + Points(103, 3, 193, 53) + "]")); // beside it is nowhere
        }

        [Fact]
        public void How_far_the_drawing_reaches_is_where_it_is_cut_by_a_shops_standard_alone()
        {
            var made = Card(Blue, boxes: "/ArtBox [" + Points(3, 3, 93, 53) + "]");
            Assert.Equal("96 x 56", Look(made)["sizeMm"].AsString());
            made.Trailer += " /Info << /GTS_PDFXVersion (PDF/X-4) >>";
            Assert.Equal("90 x 50", Look(made)["sizeMm"].AsString());
        }

        [Fact]
        public void A_bleed_that_is_not_the_one_asked_for_is_told()
        {
            Assert.Equal("its bleed is 1 mm, not 3", // where there is least of it
                All(Look(Card(Blue, boxes: "/TrimBox [" + Points(3, 3, 93, 53) + "] /BleedBox [" + Points(2, 0, 96, 56) + "]"),
                    new PdfPlan { Bleed = 3 })));
            Assert.Equal("it has no bleed: asked for 3 mm", All(Look(Card(Blue, bleed: 0), new PdfPlan { Bleed = 3 })));
            Assert.Equal("its bleed is 2 mm, not 3", All(Look(Card(Blue, bleed: 2), new PdfPlan { Bleed = 3 })));
            Assert.Equal("", All(Look(Card(Blue), new PdfPlan { Bleed = 2 }))); // more of it does no harm
            Assert.Equal("", All(Look(Card(Blue), new PdfPlan { Bleed = 0 })));
            Assert.Equal("", All(Look(Card(Blue, bleed: 0), new PdfPlan { Bleed = 0 })));
        }

        [Theory]
        [InlineData(2, 0, 96, 56, "its bleed is 1 mm, not 3")]
        [InlineData(0, 2, 96, 56, "its bleed is 1 mm, not 3")]
        [InlineData(0, 0, 94, 56, "its bleed is 1 mm, not 3")]
        [InlineData(0, 0, 96, 54, "its bleed is 1 mm, not 3")]
        [InlineData(5, 0, 96, 56, "it has no bleed: asked for 3 mm")] // it ends before the cut line
        public void The_side_with_the_least_bleed_counts(double left, double bottom, double right, double top, string told)
        {
            var boxes = "/TrimBox [" + Points(3, 3, 93, 53) + "] /BleedBox [" + Points(left, bottom, right, top) + "]";
            Assert.Equal(told, All(Look(Card(Blue, boxes: boxes), new PdfPlan { Bleed = 3 })));
        }

        [Fact]
        public void Paper_that_begins_elsewhere_is_no_wider_for_that()
        {
            // It begins where it is cut, left and at the bottom: there is no room for a bleed there.
            var said = Look(Card(Blue, boxes: "/MediaBox [" + Points(3, 3, 96, 56) + "] /TrimBox [" + Points(3, 3, 93, 53) + "]"), new PdfPlan { Bleed = 3 });
            Assert.Equal("it has no bleed: asked for 3 mm", All(said));
            foreach (var paper in new[] { new[] { -5.0, 0, 96, 56 }, new[] { 0, -5.0, 96, 56 } })
            {
                var boxes = "/MediaBox [" + Points(paper) + "] /TrimBox [" + Points(paper) + "]"; // larger than planned one way
                Assert.StartsWith("it measures ", All(Look(Card(Blue, boxes: boxes), new PdfPlan { Size = (90, 50), Bleed = 3 })));
            }
        }

        [Fact]
        public void Room_for_marks_round_a_page_is_no_bleed()
        {
            // The frame for the marks alone, and a background that ends where the page does, as it was drawn.
            var said = Look(Card("1 0 0 0 k 0 0 90 50 re f", boxes: "/TrimBox [" + Points(3, 3, 93, 53) + "]"));
            Assert.Null(said["bleedMm"]);
            Assert.True(said["clean"].Value<bool>());
            Assert.Equal(Bare + "left from 0 to 50 mm; right from 0 to 50 mm; bottom from 0 to 90 mm; top from 0 to 90 mm", All(said, "notes"));
        }

        private const string Unnamed = "it doesn't say that it has a bleed (no BleedBox), so tell the shop: what is drawn past the cut line was " +
            "looked at all the same";

        [Fact]
        public void A_bleed_that_the_file_does_not_name_is_looked_at_all_the_same()
        {
            (string, string) Said(string drawing, double? asked, double room = 3, string more = "")
            {
                var said = Look(Card(drawing, boxes: "/TrimBox [" + Points(room, room, 90 + room, 50 + room) + "]" + more, bleed: room), new PdfPlan { Bleed = asked });
                Assert.Null(said["bleedMm"]);
                return (All(said), All(said, "notes"));
            }
            Assert.Equal(("", Unnamed), Said(Blue, 3));
            Assert.Equal(("", Unnamed), Said(Blue, null));
            Assert.Equal(("", ""), Said("0 g 10 10 9 9 re f", 3)); // nothing reaches the cut, and nothing need lie past it
            const string wide = "0 g -9 -9 108 68 re f ";
            Assert.Equal(("", Unnamed), Said(wide, 3, 9));
            Assert.Equal(("", Unnamed), Said(wide, null, 9));

            // What ends at the cut is wrong when a bleed was asked for, and else what it is without one.
            const string right = "0 g 0 -3 93 56 re f ", at = "left from 0 to 50 mm";
            Assert.Equal((Ends + at, Unnamed), Said(right, 3));
            Assert.Equal(("", Bare + at + " | " + Unnamed), Said(right, null));
            const string other = "1 0 0 rg -3 -3 3 56 re f ";
            Assert.Equal((Changes + at, Unnamed), Said(right + other, 3));
            Assert.Equal(("", Changes + at + " | " + Unnamed), Said(right + other, null));

            // As far as was asked for, or as is usual, and no farther: there may lie marks.
            const string two = "0 g -2 -2 94 54 re f ", four = "0 g -4 -4 98 58 re f ";
            Assert.StartsWith(Short + "2 mm left", Said(two, 3, 9).Item1);
            Assert.StartsWith(Stops + "2 mm left", Said(two, null, 9).Item2);
            Assert.Equal(("", Unnamed), Said(four, 3, 9));
            Assert.Equal(("", Unnamed), Said(four, null, 9));
            Assert.StartsWith(Short + "4 mm left", Said(four, 5, 9).Item1);

            // There is only so much paper; none at all says so too.
            Assert.Equal(("its bleed is 2 mm, not 3", Unnamed), Said("0 g -9 -9 108 68 re f ", 3, 2));
            Assert.Equal(("it has no bleed: asked for 3 mm", ""), Said("0 g -9 -9 108 68 re f ", 3, 0));
            Assert.Equal(("", ""), Said(right, 0)); // none was wanted
        }

        [Fact]
        public void What_a_file_calls_its_bleed_is_all_it_has()
        {
            // By its own word nothing past the cut line is printed, whatever is drawn there.
            var boxes = "/TrimBox [" + Points(3, 3, 93, 53) + "] /BleedBox [" + Points(3, 3, 93, 53) + "]";
            Assert.Equal("it has no bleed: asked for 3 mm", All(Look(Card(Blue, boxes: boxes), new PdfPlan { Bleed = 3 })));
            var said = Look(Card(Blue, boxes: boxes));
            Assert.Null(said["bleedMm"]);
            Assert.DoesNotContain(Unnamed, All(said, "notes"));
        }

        [Fact]
        public void A_page_with_its_bleed_that_does_not_say_where_it_is_cut_is_taken_as_planned()
        {
            var card = Card(Blue, boxes: "");
            Assert.Equal("96 x 56", Look(card)["sizeMm"].AsString());
            const string taken = "it doesn't say where in its paper it is cut, so tell the shop: its pages are taken to be as large as planned, " +
                                 "with the bleed round them";
            void Is(PdfMade made, PdfPlan plan)
            {
                var said = Look(made, plan);
                Assert.Equal(("90 x 50", 3.0, "", taken), (said["sizeMm"].AsString(), said["bleedMm"].Value<double>(), All(said), All(said, "notes")));
            }
            Is(card, new PdfPlan { Size = (50, 90), Bleed = 3 });
            // As large as in the drawing, which way round too.
            Is(card, new PdfPlan { Drawn = new List<(double, double)> { (90, 50) }, Bleed = 3 });
            Assert.Equal("it measures 96 x 56 mm, not 50 x 90 | it has no bleed: asked for 3 mm",
                All(Look(card, new PdfPlan { Drawn = new List<(double, double)> { (50, 90) }, Bleed = 3 })));
            Assert.StartsWith("1 page, not 2 | it has no bleed", All(Look(card, new PdfPlan { Drawn = new List<(double, double)> { (90, 50), (90, 50) }, Bleed = 3 })));
            // Some programs say that it is cut at the paper's edge.
            var paper = "/TrimBox [0 0 " + Points(96, 56) + "] /BleedBox [0 0 " + Points(96, 56) + "]";
            Is(Card(Blue, boxes: paper), new PdfPlan { Size = (90, 50), Bleed = 3 });
            Assert.Equal("it measures 96 x 56 mm, not 80 x 50 | it has no bleed: asked for 3 mm",
                All(Look(card, new PdfPlan { Size = (80, 50), Bleed = 3 })));
            Assert.Equal("it measures 96 x 56 mm, not 90 x 40 | it has no bleed: asked for 3 mm",
                All(Look(card, new PdfPlan { Size = (90, 40), Bleed = 3 })));
            // What is shown of the paper may be less than there is.
            Is(Card(Blue, boxes: "/CropBox [0 0 " + Points(96, 56) + "] /MediaBox [0 0 " + Points(100, 60) + "]"), new PdfPlan { Size = (90, 50), Bleed = 3 });
            // One that is cut elsewhere is not; nor is it when only one of its pages is as large as planned.
            var smaller = "/TrimBox [0 0 " + Points(96, 56) + "] /MediaBox [0 0 " + Points(100, 60) + "]";
            Assert.StartsWith("it measures 96 x 56 mm, not 90 x 50", All(Look(Card(Blue, boxes: smaller), new PdfPlan { Size = (90, 50), Bleed = 3 })));
            var two = Card(Blue, boxes: "", pages: 2);
            Is(Card(Blue, boxes: "", pages: 2), new PdfPlan { Drawn = new List<(double, double)> { (90, 50), (90, 50) }, Bleed = 3 });
            two.Change(5, "<< /Type /Page /Parent 2 0 R /Contents 3 0 R /MediaBox [0 0 " + Points(90, 50) + "] >>");
            Assert.StartsWith("page 1 measures 96 x 56 mm, not 90 x 50", All(Look(two, new PdfPlan { Size = (90, 50), Bleed = 3 })));
        }

        [Fact]
        public void Whether_some_of_a_page_has_a_bleed_is_told_only_by_a_file_that_names_it()
        {
            var plan = new PdfPlan { Bleed = 3, Part = true };
            Assert.Equal("", All(Look(Card(Blue, boxes: ""), plan)));
            Assert.Equal("it has no bleed: asked for 3 mm", All(Look(Card(Blue, bleed: 0), plan)));
            Assert.Equal("its bleed is 2 mm, not 3", All(Look(Card(Blue, bleed: 2), plan)));
            Assert.Equal(Ends + "left from 0 to 50 mm", All(Look(Card("0 g 0 -3 93 56 re f "), plan)));
            // Nobody spoke of a bleed: how the shapes that went out lie to a cut line is no matter.
            var said = Look(Card("0 g 0 -3 93 56 re f 1 0 0 rg -3 -3 3 56 re f", boxes: "/TrimBox [" + Points(3, 3, 93, 53) + "]"), new PdfPlan { Part = true });
            Assert.Equal("only some of the page's shapes went out, so what it measures was held to nothing", All(said, "notes"));
        }

        // ------------------------------------------------------------ colours

        private const string Spaces = "/ColorSpace << /Pink [/Separation /PANTONE#20213#20C /DeviceCMYK 9 0 R] /Four [/ICCBased << /N 4 >>] " +
            "/Three [/ICCBased << /N 3 >>] /One [/ICCBased << /N 1 >>] /Two [/DeviceN [/Cyan /CutContour] /DeviceCMYK 9 0 R] " +
            "/K [/Separation /Black /DeviceCMYK 9 0 R] /Table [/Indexed /DeviceCMYK 1 (abcdefgh)] /Shades [/Indexed /DeviceGray 1 (ab)] " +
            "/Lab [/Lab << >>] >>";

        [Fact]
        public void Colours_are_told_by_kind_and_named_inks_by_their_names()
        {
            var each = new[] { "1 0 0 rg", "0.5 g", "0 0 0 1 k", "/Pink cs 1 scn", "/Four cs 0 0 0 1 sc", "/Three cs 1 0 0 sc", "/One cs 0 sc",
                               "/Two cs 1 1 scn", "/K cs", "/Table cs 0 sc", "/Lab cs 50 0 0 sc", "/Shades cs 1 sc" }; // the last: no white, a place in its table
            var said = Look(Card(string.Concat(each.Select((one, i) => one + " " + (10 + i) + " 10 1 5 re f ")), Spaces));
            Assert.Equal("cmyk 4, gray 3, rgb 2, PANTONE 213 C 1, CutContour 1, lab 1", Inks(said));
        }

        [Theory]
        [InlineData("cmyk", "rgb 2: ")]
        [InlineData("rgb", "cmyk 1")]
        [InlineData("gray", "rgb 2, cmyk 1")]
        public void What_is_not_in_the_colours_asked_for_is_told_with_where(string asked, string wrong)
        {
            var said = Look(Card("1 0 0 rg 10 10 6 6 re f 0 0 1 RG 1 w 20 10 m 30 10 l S 0.5 g 40 10 5 5 re f 0 1 0 0 k 50 10 5 5 re f " +
                                 "/Pink cs 1 scn 60 10 5 5 re f", Spaces), new PdfPlan { Colors = asked });
            var told = All(said);
            Assert.StartsWith("not everything is " + asked + ": ", told);
            foreach (var one in wrong.Split(','))
                Assert.Equal(int.Parse(one.Trim().Split(' ')[1].TrimEnd(':')),
                    told.Split(':', ';').Count(part => part.Trim().StartsWith(one.Trim().Split(' ')[0] + " ")));
            Assert.DoesNotContain("PANTONE", told);
            if (asked == "cmyk") Assert.EndsWith("rgb shape of 6 x 6 mm at 13,13; rgb line at 25,10", told);
        }

        [Theory]
        [InlineData("0 0 0 1 k", "")]
        [InlineData("0 0 0 0.3 k", "")] // a grey of it
        [InlineData("/Four cs 0 0 0 1 sc", "")]
        [InlineData("/K cs", "")]
        [InlineData("0 0 0.1 1 k", "cmyk ")]
        [InlineData("0 0 0 rg", "rgb ")] // of that a printer may make a black of all four
        public void Black_alone_is_gray(string colour, string wrong)
        {
            var made = Card(colour + " 10 10 6 6 re f", Spaces);
            Assert.Equal(wrong == "" ? "" : "not everything is gray: " + wrong + "shape of 6 x 6 mm at 13,13", All(Look(made, new PdfPlan { Colors = "gray" })));
        }

        [Fact]
        public void A_colour_nobody_can_name_is_not_the_one_asked_for()
        {
            const string spaces = "/ColorSpace << /Odd [/ICCBased << /N 7 >>] >>";
            Assert.Equal("not everything is cmyk: of unknown colours, shape of 6 x 6 mm at 13,13",
                All(Look(Card("/Odd cs 1 0 0 0 0 0 0 scn 10 10 6 6 re f", spaces), new PdfPlan { Colors = "cmyk" })));
        }

        [Fact]
        public void A_colour_has_all_the_numbers_it_is_written_with()
        {
            // White in screen colours, though its last number is that of a full ink; black, though it is a nought.
            Assert.Equal("nothing is drawn on it", All(Look(Card("/Three cs 1 1 1 scn 10 10 5 5 re f /Four cs 0 0 0 0 scn 10 10 5 5 re f", Spaces))));
            Assert.Equal("rgb 1, cmyk 1", Inks(Look(Card("/Three cs 1 1 0.2 scn 10 10 5 5 re f /Four cs 1 0 0 0 scn 10 10 5 5 re f", Spaces))));
            Assert.Contains("words without what they need (1)", All(Look(Card(Blue + "/Four cs 1 0 0 scn 10 10 5 5 re f", Spaces))));
        }

        [Fact]
        public void A_strip_that_only_touches_the_cut_line_is_the_bleed()
        {
            // The page in inks and its bleed laid round it in a screen's blue.
            Assert.Contains("not everything is cmyk: rgb shape of 3 x 50 mm at 0,25",
                All(Look(Card("1 0.6 0 0 k 0 -3 93 56 re f 0 0.4 1 rg -3 0 3 50 re f"), new PdfPlan { Colors = "cmyk" })));
        }

        [Fact]
        public void What_lies_beside_the_page_is_there_for_the_printer()
        {
            // A strip of a screen's colours, marks that go up to the page's corner, and those in the registration colour.
            const string all = "/ColorSpace << /All [/Separation /All /DeviceCMYK 9 0 R] >>";
            foreach (var mark in new[]
                     {
                         "1 0 0 rg -2.8 10 2 20 re f", "1 0 0 RG 0.1 w -3 0 m 0 0 l S 0 -3 m 0 0 l S", "/All CS 1 SCN 0.1 w 90 53 m 90 50 l S",
                         "/All cs 1 scn -3 50 3 0.1 re f"
                     })
            {
                var said = Look(Card(Blue + mark, all), new PdfPlan { Colors = "cmyk" });
                Assert.Equal((mark, "cmyk 1", "", mark.Contains(" S")), (mark, Inks(said), All(said), said["cropMarks"] != null));
            }
            Assert.Equal("not everything is cmyk: rgb line at 0,10", All(Look(Card(Blue + "1 0 0 RG 0.1 w -3 10 m 0.5 10 l S"), new PdfPlan { Colors = "cmyk" })));
        }

        [Fact]
        public void What_comes_nearer_to_the_cut_line_than_the_bleed_is_wide_is_noted()
        {
            const string near = "nearest to the cut line inside it: 1.5 mm from the ";
            string Said(string drawing, double? bleed) => All(Look(Card(Blue + "0 0 0 1 k " + drawing, bleed: 3), new PdfPlan { Bleed = bleed }), "notes");
            Assert.Equal(near + "bottom edge, shape of 60 x 4.5 mm at 40,4", Said("10 1.5 60 4.5 re f", 3));
            Assert.Equal(near + "right edge, shape of 5 x 20 mm at 86,20", Said("83.5 10 5 20 re f", 3));
            Assert.Equal("", Said("10 3.5 60 4.5 re f", 3)); // as far off as is asked for
            Assert.Equal("", Said("10 1.5 60 4.5 re f", null)); // nobody said how far off is far enough
            Assert.Equal("", Said("10 1.5 60 4.5 re f", 0));
        }

        [Fact]
        public void Too_much_ink_is_noted_white_that_prints_nothing_and_the_colour_of_marks_are_problems()
        {
            Assert.Equal("as much as 340 % ink in one place, more than most papers take (300): shape of 20 x 20 mm at 40,30",
                All(Look(Card("1 1 0.4 1 k 30 20 20 20 re f")), "notes"));
            var over = "/ExtGState << /Over << /OP true /OPM 1 >> /Not << /op false >> /Old << /op true /OPM 0 >> >>";
            Assert.Equal("white set to overprint, which prints nothing: shape of 6 x 6 mm at 13,13",
                All(Look(Card(Blue + "/Over gs 0 0 0 0 k 10 10 6 6 re f 1 g 30 10 5 5 re f /Not gs 0 0 0 0 k 20 10 5 5 re f /Old gs 40 10 5 5 re f", over))));
            Assert.Equal("drawn in the registration colour, every ink at once, which is for marks beside the page: shape of 6 x 6 mm at 13,13",
                All(Look(Card("/All cs 1 scn 10 10 6 6 re f", "/ColorSpace << /All [/Separation /All /DeviceCMYK 9 0 R] >>"))));
        }

        [Fact]
        public void Patterns_and_shades_have_the_colours_they_are_made_of()
        {
            var made = Card("/Pattern cs /Tile scn 10 10 20 20 re f /Shade scn 40 10 5 5 re f /Bare cs 0 1 0 0 /Plain scn 50 10 5 5 re f q 60 10 6 6 re W n /Fade sh Q",
                "/ColorSpace << /Bare [/Pattern /DeviceCMYK] >> /Shading << /Fade << /ShadingType 2 /ColorSpace /DeviceRGB >> >> " +
                "/Pattern << /Tile 5 0 R /Plain 6 0 R /Shade << /PatternType 2 /Shading << /ShadingType 2 /ColorSpace [/ICCBased << /N 4 >>] >> >> >>");
            made.Stream("/Type /Pattern /PatternType 1 /PaintType 1 /BBox [0 0 5 5] /XStep 5 /YStep 5 /Resources << >>",
                "1 0 0 rg 0 0 1 1 re f 0.5 g 2 2 1 1 re f");
            made.Stream("/Type /Pattern /PatternType 1 /PaintType 2 /BBox [0 0 5 5] /XStep 5 /YStep 5 /Resources << >>", "0 0 1 1 re f");
            var said = Look(made, new PdfPlan { Colors = "cmyk" });
            Assert.Equal("rgb 2, cmyk 2, gray 1", Inks(said));
            Assert.Equal("not everything is cmyk: rgb shape of 20 x 20 mm at 20,20; rgb shape of 6 x 6 mm at 63,13", All(said));
        }

        [Theory]
        [InlineData("/Pattern cs /Tile scn 0 0 60 40 re f", 0.1, 254)]
        [InlineData("q 0.5 0 0 0.5 0 0 cm /Pattern cs /Tile scn 0 0 60 40 re f Q", 0.1, 254)] // it lies on the page whatever is drawn in it
        [InlineData("q 0.5 0 0 0.5 0 0 cm /Half Do Q", 0.142, 179)] // and on a drawing in the page as that lies: each point is half a millimetre
        public void What_a_pattern_is_made_of_is_as_large_as_what_it_is_used_in(string drawing, double thin, double dpi)
        {
            var made = Card(drawing, "/Pattern << /Tile 6 0 R >> /XObject << /Half 5 0 R >>");
            made.Stream("/Type /XObject /Subtype /Form /BBox [0 0 90 50] /Resources << /Pattern << /Tile 6 0 R >> >>", "/Pattern cs /Tile scn 0 0 60 40 re f");
            // In points, for a pattern of the page: 0.1 mm and 10 mm.
            made.Stream("/Type /Pattern /PatternType 1 /PaintType 1 /BBox [0 0 99 99] /XStep 99 /YStep 99 /Resources << /XObject << /Photo 7 0 R >> >>",
                "0 0 0 1 K " + Points(0.1) + " w 0 50 m 99 50 l S q " + Points(10) + " 0 0 " + Points(10) + " 0 0 cm /Photo Do Q");
            made.Stream("/Type /XObject /Subtype /Image /Width 100 /Height 100 /ColorSpace /DeviceGray /BitsPerComponent 1", new byte[13 * 100]);
            var said = Look(made);
            Assert.Equal((thin, dpi), (said["thinnestLineMm"].Value<double>(), said["lowestDpi"].Value<double>()));
        }

        // ------------------------------------------------------------ letters and lines

        private const string Fonts = "/Font << /In << /Type /Font /Subtype /TrueType /BaseFont /ABCDEF+Sylfaen /FirstChar 64 /Widths [2000 600 1200] " +
            "/FontDescriptor << /CapHeight 700 /Descent -200 /FontFile2 5 0 R >> >> /Out << /Type /Font /Subtype /Type1 /BaseFont /Helvetica >> " +
            "/Wide << /Type /Font /Subtype /Type0 /BaseFont /GHEAGrapalat /DescendantFonts [<< /W [1 [250 750] 5 7 2000] /DW 1000 " +
            "/FontDescriptor << /FontFile3 5 0 R >> >>] >> /Hand << /Type /Font /Subtype /Type3 /Name /Drawn /FontMatrix [0.01 0 0 0.01 0 0] " +
            "/FirstChar 65 /Widths [50] >> >> /ExtGState << /Set << /Font [<< /Subtype /TrueType /BaseFont /Sylfaen /FirstChar 65 /Widths [600] " +
            "/FontDescriptor << /FontFile2 5 0 R >> >> 5] >> >>";

        private PdfMade Written(string drawing)
        {
            var made = Card(drawing, Fonts);
            made.Stream("", "the letters");
            return made;
        }

        [Fact]
        public void Text_is_told_by_its_fonts_and_letters_that_are_not_in_the_file_are_a_problem()
        {
            var said = Look(Written("BT /In 5 Tf 10 10 Td (A) Tj /Wide 5 Tf <00010002> Tj /Hand 5 Tf (A) Tj ET"));
            Assert.Equal(("Drawn, GHEAGrapalat, Sylfaen", ""), (All(said, "fonts").Replace(" | ", ", "), All(said)));
            Assert.Equal("letters that aren't in the file, so a printer without them puts others: Helvetica",
                All(Look(Written("BT /Out 5 Tf 10 10 Td (Text) Tj ET"))));
            Assert.Equal("it still has text, not curves: in Sylfaen",
                All(Look(Written("BT /In 5 Tf 10 10 Td (A) Tj ET"), new PdfPlan { Curves = true })));
        }

        [Fact]
        public void A_font_that_breaks_off_is_told()
        {
            var made = Card(Blue + "BT /In 5 Tf 10 10 Td (A) Tj ET", Fonts);
            var letters = PdfMade.Deflated(Enumerable.Range(0, 900).Select(i => (byte)(i * i)).ToArray());
            made.Stream("/Filter /FlateDecode", letters.Take(letters.Length / 2).ToArray());
            Assert.Contains(": a part whose data is damaged (1). Export", All(Look(made)));
        }

        [Fact]
        public void Text_nobody_sees_is_none()
        {
            var said = Look(Written(Blue + "BT /Out 5 Tf 3 Tr 10 10 Td (Text) Tj 0 Tr (  ) Tj ET"));
            Assert.Null(said["fonts"]);
        }

        [Theory]
        // each letter's width: 3 mm for an A of 5 mm, 6 for a B, 10 for an @
        [InlineData("/In 5 Tf 80 10 Td (AA) Tj", 4)]
        [InlineData("/In 5 Tf 80 10 Td [(A) -200 (A)] TJ", 3)]
        [InlineData("/In 5 Tf 50 Tz 80 10 Td (AA) Tj", 7)]
        [InlineData("/In 5 Tf 50 Tz 80 10 Td [(A) -2000 (A)] TJ", 2)] // what lies between two is as narrow as they are
        [InlineData("/Set gs 80 10 Td (AA) Tj", 4)]
        [InlineData("/In 5 Tf 1 Tc 80 10 Td (AA) Tj", 3)] // 2.5, 1 between them and 2.5; what would come after the last one isn't printed
        [InlineData("/In 5 Tf 2 Tw 78 10 Td (A A) Tj", 1.5)] // the blank is 2.5 wide and 2 more
        [InlineData("/In 5 Tf 0 2 -2 0 85 10 Tm (AA) Tj", 3)] // upright, twice as large: 2 mm of its foot past where it stands
        [InlineData("/Wide 5 Tf 79 10 Td <000100020003> Tj", 1)] // 1.25 + 3.75 + 5
        [InlineData("/Wide 5 Tf 75 10 Td <0006> Tj", 5)]
        [InlineData("/Hand 5 Tf 80 10 Td (A) Tj", 7.5)]
        [InlineData("/In 5 Tf 6 TL 70 30 Td (A) Tj T* (A) Tj (A) ' (AAAA) '", 8)]
        [InlineData("/In 5 Tf 70 30 TD 0 -5 TD T* (AAAA) Tj", 8)] // the last one 5 mm lower than the one before
        [InlineData("/In 5 Tf 75 25 Td (\\101\\102) Tj", 6)] // AB by their numbers
        [InlineData("/In 5 Tf 75 25 Td <4> Tj", 5)] // an @: the nought left out
        // how high they stand: 1 mm below where they are written, 3.5 above
        [InlineData("/In 5 Tf 6 TL 40 20 Td T* T* (A) Tj", 7)]
        [InlineData("/In 5 Tf 40 20 Td 0 -5 TD T* (A) Tj", 9)]
        [InlineData("/In 5 Tf 4 Ts 40 40 Td (A) Tj", 2.5)]
        public void Text_is_as_long_as_its_letters_are_wide(string text, double left)
        {
            Assert.Equal(left, Look(Written(Blue + "0 0 0 1 k BT " + text + " ET"))["nearestToCutMm"].Value<double>(), 1);
        }

        [Fact]
        public void Text_the_cut_may_go_through_is_noted()
        {
            Assert.Equal("text that lies on the cut line, or hard by it: text at 3,11", // its foot is at the line
                All(Look(Written(Blue + "0 0 0 1 k BT /In 5 Tf 0 10 Td (AA) Tj 40 0 Td (A) Tj ET")), "notes"));
            Assert.Equal("", All(Look(Written("0 0 0 1 k BT /In 5 Tf 0 10 Td (AA) Tj ET")))); // letters need no bleed
        }

        [Fact]
        public void In_two_frames_that_share_nothing_nothing_is_printed()
        {
            const string red = "re W n 1 0 0 rg 0 0 90 50 re f Q";
            Assert.Equal("cmyk 1, rgb 1", Inks(Look(Card(Blue + "q 10 10 5 5 re W n 12 10 5 5 " + red))));
            Assert.Equal("cmyk 1", Inks(Look(Card(Blue + "q 10 10 5 5 re W n 50 10 5 5 " + red))));
        }

        [Fact]
        public void Text_frames_what_comes_after_it()
        {
            // The blue is seen only where the letters are, 6 by 4.5 mm.
            var said = Look(Written("BT /In 5 Tf 7 Tr 20 20 Td (AA) Tj ET " + Blue), new PdfPlan { Colors = "gray" });
            Assert.Equal("not everything is gray: cmyk shape of 6 x 4.5 mm at 23,21", All(said));
            said = Look(Written("BT /In 5 Tf 2 Tr 20 20 Td (AA) Tj ET " + Blue)); // filled, and drawn round
            Assert.Equal("gray 2, cmyk 1", Inks(said));
        }

        [Fact]
        public void Lines_are_as_thin_as_they_print()
        {
            var said = Look(Card("0 0 0 1 K 0.5 w 10 10 m 20 10 l S q 0.1 0 0 0.1 0 0 cm 0.5 w 100 200 m 200 200 l S Q 0 w 10 30 m 20 30 l S"));
            Assert.Equal(0, said["thinnestLineMm"].Value<double>());
            Assert.Equal("lines thinner than 0.09 mm (a quarter point) may not print: 0 mm at 15,30; 0.05 mm at 15,20", All(said, "notes"));
            said = Look(Card("0 0 0 1 K " + string.Concat(Enumerable.Range(0, 7).Select(i => "0.0" + (7 - i) + " w 10 " + (10 + i) + " m 20 " + (10 + i) + " l S "))));
            Assert.Equal("lines thinner than 0.09 mm (a quarter point) may not print: 0.01 mm at 15,16; 0.02 mm at 15,15; 0.03 mm at 15,14; " +
                         "0.04 mm at 15,13; 0.05 mm at 15,12 and 2 more", All(said, "notes")); // the thinnest first, wherever it stands
            said = Look(Card("0 0 0 1 K " + string.Concat(Enumerable.Range(1, 5).Select(i => "0.0" + i + " w 10 " + (10 + i) + " m 20 " + (10 + i) + " l S "))));
            Assert.EndsWith("; 0.05 mm at 15,15", All(said, "notes")); // all five of them
            var set = Look(Card("0 0 0 1 K /Thick gs 10 10 m 20 10 l S", "/ExtGState << /Thick << /LW 0.7 >> >>"));
            Assert.Equal(0.7, set["thinnestLineMm"].Value<double>());
            // A white one is as hard to keep open in a colour; on the paper it is nothing.
            Assert.Equal("lines thinner than 0.09 mm (a quarter point) may not print: white 0.05 mm at 15,10",
                All(Look(Card(Blue + "0 0 0 0 K 0.05 w 10 10 m 20 10 l S")), "notes"));
            Assert.Null(Look(Card("1 0 0 0 k 40 20 9 9 re f 0 0 0 0 K 0.05 w 10 10 m 20 10 l S"))["notes"]);
        }

        [Theory]
        [InlineData("/Cut", "", null, "")] // for a plotter, whatever else is drawn in its ink
        [InlineData("/Cut", "/Cut cs 1 scn 40 20 9 9 re f", null, "")]
        [InlineData("/Own", "", null, "")] // for one too, as far as anybody can tell
        [InlineData("/Own", "/Own cs 1 scn 40 20 9 9 re f", 0.05, "0.05 mm at 15,10")] // it is printed
        [InlineData("/Own", "/Own cs 0 scn 40 20 9 9 re f", null, "")] // of nothing there is nothing
        [InlineData("/Own", "/Own CS 1 SCN 2 w 40 20 m 50 20 l S", 0.05, "0.05 mm at 15,10")]
        [InlineData("/Own", "/Other cs 1 scn 40 20 9 9 re f", null, "")]
        [InlineData("/Pink", "", 0.05, "0.05 mm at 15,10")] // of a book
        public void A_thin_line_in_an_ink_of_its_own_is_for_a_plotter_unless_that_is_printed(string ink, string other, double? thinnest, string told)
        {
            const string more = "/Cut [/Separation /CutContour /DeviceCMYK 9 0 R] /Own [/Separation /Own /DeviceCMYK 9 0 R] /Other [/Separation /Other /DeviceCMYK 9 0 R] ";
            foreach (var first in new[] { true, false })
            {
                var line = ink + " CS 1 SCN 0.05 w 10 10 m 20 10 l S ";
                var said = Look(Card("1 0 0 0 k 60 20 9 9 re f " + (first ? line + other : other + " " + line), Spaces.Replace("/Pink [", more + "/Pink [")));
                Assert.Equal(thinnest, said["thinnestLineMm"]?.Value<double>());
                Assert.Equal(told == "" ? "" : "lines thinner than 0.09 mm (a quarter point) may not print: " + told, All(said, "notes"));
            }
            // And so it is with one that lies along the cut.
            Assert.Equal(told == "" ? "" : "line left from 0 to 50 mm; right from 0 to 50 mm; bottom from 0 to 90 mm; top from 0 to 90 mm",
                Cut(Card("1 0 0 0 k 60 20 9 9 re f " + ink + " CS 1 SCN 0.3 w 0 0 90 50 re S " + other, Spaces.Replace("/Pink [", more + "/Pink ["))));
        }

        [Theory]
        [InlineData("0.6 0.5 0.5 1 k", 3, true)]
        [InlineData("0.6 0.5 0.5 1 k", 4, false)] // 11 points: large enough
        [InlineData("0 0 0 1 k", 3, false)]
        [InlineData("0.6 0 0 1 k", 3, false)] // two of them
        [InlineData("0.6 0.05 0.05 1 k", 3, false)] // and next to nothing of the others
        [InlineData("0.3 0.2 0.2 0.1 k", 3, false)] // a light grey
        [InlineData("1 0.9 0.9 0.2 k", 3, true)] // as black without much of the black
        [InlineData("1 0.9 0 0.2 k", 3, false)] // a dark blue
        [InlineData("0 0 0 rg", 3, false)]
        [InlineData("/Four cs 0.6 0.5 0.5 1 sc", 3, true)]
        public void Small_letters_in_a_black_of_several_inks_are_noted(string colour, double size, bool isTold)
        {
            string Said(string setting)
            {
                var made = Card(colour + FormattableString.Invariant($" BT /In {size} Tf ") + setting + " 20 20 Td (AA) Tj ET", Spaces + Fonts);
                made.Stream("", "the letters");
                return All(Look(made), "notes");
            }
            const string told = "small letters in a black of several inks, which get coloured edges when a press is a hair off: make them black alone: text at ";
            Assert.Equal(isTold, Said("").Contains(told));
            Assert.Equal(isTold || size == 4 && colour == "0.6 0.5 0.5 1 k", Said("0.7 0 0 0.7 0 0 Tm").Contains(told)); // drawn smaller
        }

        [Theory]
        // a bow whose middle, not its handles, is the highest it goes: 7.5 mm over its ends
        [InlineData("10 40 m 10 50 80 50 80 40 c f", 2.5)]
        [InlineData("10 40 m 45 55 80 40 v f", 3.3)] // its first handle is where it begins
        [InlineData("10 40 m 45 55 80 40 y f", 3.3)] // its second, where it ends
        [InlineData("10 10 m 20 45 l 30 10 l h f", 5)]
        public void A_curve_goes_as_far_as_it_really_goes(string path, double left)
        {
            var said = Look(Card(Blue + "0 0 0 1 k " + path));
            Assert.Equal(left, said["nearestToCutMm"].Value<double>(), 1);
        }

        // ------------------------------------------------------------ standards, and what is broken

        [Fact]
        public void The_standard_it_keeps_is_told_wherever_it_says_so()
        {
            var made = Keeps(Card(Blue), "");
            made.Trailer = "/Info << /GTS_PDFXVersion (PDF/X-1:2001) /GTS_PDFXConformance (PDF/X-1a:2001) >>";
            Assert.Equal("PDF/X-1a:2001", Look(made, new PdfPlan { Standard = "x1a" })["standard"].AsString());
            Assert.Equal("it isn't PDF/X-4: it says PDF/X-1a:2001", All(Look(made, new PdfPlan { Standard = "x4" })));
            Assert.Equal("it isn't PDF/X-3: it says nothing of a standard", All(Look(Card(Blue), new PdfPlan { Standard = "x3" })));

            // In letters of two bytes each, as a text for people may be.
            made.Trailer = "/Info << /GTS_PDFXVersion (\u00fe\u00ff" + string.Concat("PDF/X-4".Select(one => "\0" + one)) + ") >>";
            Assert.Equal(("PDF/X-4", ""), (Look(made)["standard"].AsString(), All(Look(made, new PdfPlan { Standard = "x4" }))));
            made.Trailer = "/Info << /GTS_PDFXVersion () >>";
            Assert.Null(Look(made)["standard"]);

            made = new PdfMade();
            made.Add("<< /Type /Catalog /Pages 2 0 R /Metadata 4 0 R >>");
            made.Add("<< /Kids [3 0 R] >>");
            made.Add("<< /MediaBox [0 0 100 100] /Contents 5 0 R /Resources << /ExtGState << /Half << /ca 0.5 >> >> >> >>");
            made.Stream("/Type /Metadata", "<rdf><pdfx:GTS_PDFXVersion> </pdfx:GTS_PDFXVersion><pdfxid:GTS_PDFXVersion>\n PDF/X-4</pdfxid:GTS_PDFXVersion></rdf>");
            made.Stream("", "/Half gs 0 0 0 1 k 10 10 20 20 re f");
            Assert.Equal("PDF/X-4", Look(made)["standard"].AsString());
            Assert.DoesNotContain("it isn't", All(Look(made, new PdfPlan { Standard = "x4" })));
            made.Trailer = "/Info << /GTS_PDFXVersion ( ) >>"; // nothing is said there
            Assert.Equal("PDF/X-4", Look(made)["standard"].AsString());
            Assert.Contains("something in it is transparent, which PDF/X-1a has no room for", All(Look(made, new PdfPlan { Standard = "x1a" })));
        }

        [Fact]
        public void One_that_says_it_keeps_a_standard_is_held_to_it()
        {
            string Said(string standard, string drawing, string asked = null, string colors = null)
            {
                var made = Card(Blue + drawing, "/ExtGState << /Half << /ca 0.5 >> /Lines << /CA 0.5 >> >>");
                return All(Look(Keeps(made, standard), new PdfPlan { Standard = asked, Colors = colors }));
            }
            const string red = "1 0 0 rg 10 10 6 6 re f", glass = "/Half gs 0 1 0 0 k 10 10 6 6 re f";
            Assert.Equal("not everything is gray: cmyk shape of 96 x 56 mm at 45,25; rgb shape of 6 x 6 mm at 13,13", Said("PDF/X-1a:2003", red, "x1a", "gray"));
            Assert.Equal("not everything is cmyk, as PDF/X-1a has it: rgb shape of 6 x 6 mm at 13,13", Said("PDF/X-1a:2003", red));
            Assert.Equal("something in it is transparent, which PDF/X-1a has no room for", Said("PDF/X-1a:2003", glass));
            Assert.Equal("not everything is cmyk: rgb shape of 6 x 6 mm at 13,13", Said("PDF/X-1a:2003", red, "x1a", "cmyk"));
            Assert.Equal("", Said("PDF/X-3:2002", "0.5 g 10 10 6 6 re f"));
            Assert.Equal("something in it is transparent, which PDF/X-3 has no room for", Said("PDF/X-3:2002", glass));
            // What is said of lines is for lines, and what is said of fields for these.
            Assert.Equal("something in it is transparent, which PDF/X-3 has no room for", Said("PDF/X-3:2002", "/Lines gs 10 10 6 6 re S"));
            Assert.Equal("", Said("PDF/X-3:2002", "/Lines gs 0 1 0 0 k 10 10 6 6 re f /Lines gs /Half gs 10 10 6 6 re n"));
            Assert.Equal("", Said("PDF/X-3:2002", "/Half gs 10 10 6 6 re S"));
            Assert.Equal("", Said("PDF/X-4", glass));
            Assert.Equal("it isn't PDF/X-4: it says PDF/X-1a:2003", Said("PDF/X-1a:2003", red, "x4")); // it is held to what was asked
        }

        [Theory]
        [InlineData("PDF/X-1a:2003", "", "/N 4", "")]
        [InlineData("PDF/X-3:2002", "/OutputConditionIdentifier (FOGRA39)", "/N 4", "")] // everybody knows it by its name
        [InlineData("PDF/X-1a:2003", "/OutputConditionIdentifier ( )", "/N 4", NoPress + ", which PDF/X-1a asks for: export it anew")]
        [InlineData("PDF/X-4", "/OutputConditionIdentifier (FOGRA39)", "/N 4",
            "it only names the press its colours are meant for, and has no profile of it, which PDF/X-4 asks for: export it anew")]
        [InlineData("PDF/X-4p", "/OutputConditionIdentifier (FOGRA39) /DestOutputProfileRef << /N 4 >>", "/N 4", "")]
        [InlineData("PDF/X-4", "/Not 1", "/N 4", NoPress + ", which PDF/X-4 asks for: export it anew")]
        public void A_standard_asks_for_what_press_the_colours_are_meant(string standard, string press, string profile, string told)
        {
            var made = press == "" ? Keeps(Card(Blue), standard) : Keeps(Card(Blue), standard, press, profile);
            Assert.Equal(told, All(Look(made)));
            made.Change(1, "<< /Type /Catalog /Pages 2 0 R /OutputIntents [null 5 << /S /GTS_PDFA1 /DestOutputProfile 5 0 R >>] >>"); // for something else
            var asked = standard.StartsWith("PDF/X-1a") ? "PDF/X-1a" : standard.StartsWith("PDF/X-3") ? "PDF/X-3" : "PDF/X-4";
            Assert.Equal(NoPress + ", which " + asked + " asks for: export it anew", All(Look(made)));
        }

        private const string NoPress = "it doesn't say what press its colours are meant for (no output intent)";

        [Fact]
        public void A_press_that_is_only_named_prints_with_four_inks_and_one_described_elsewhere_nobody_knows()
        {
            string Said(string standard, string press) => All(Look(Keeps(Card("1 0 0 rg 10 10 6 6 re f"), standard, press)));
            Assert.Equal("colours without a profile, which PDF/X-3 has no room for when it is made for a press that prints cmyk: rgb shape of 6 x 6 mm at 13,13",
                Said("PDF/X-3:2002", "/OutputConditionIdentifier (FOGRA39)"));
            Assert.Equal("", Said("PDF/X-4p", "/OutputConditionIdentifier (FOGRA39) /DestOutputProfileRef << >>"));
        }

        [Fact]
        public void A_presss_profile_that_is_not_all_there_is_told()
        {
            var made = Keeps(Card(Blue), "PDF/X-4", profile: "/N 4 /Filter /FlateDecode"); // these words are no packed ones
            Assert.StartsWith("it is broken, and what a program shows of it differs from one to the next: a part whose data is damaged (1).", All(Look(made)));
        }

        [Fact]
        public void A_standard_asks_where_each_page_is_cut()
        {
            const string lacks = "it doesn't say where it is cut (no TrimBox), which PDF/X-4 asks for";
            Assert.Equal(lacks, All(Look(Keeps(Card(Blue, boxes: ""), "PDF/X-4"))));
            Assert.Equal(lacks + ": page 1; page 2", All(Look(Keeps(Card(Blue, boxes: "", pages: 2), "PDF/X-4"))));
            Assert.Equal("", All(Look(Keeps(Card(Blue, boxes: "/ArtBox [" + Points(3, 3, 93, 53) + "] /BleedBox [" + Points(0, 0, 96, 56) + "]"), "PDF/X-4"))));
            Assert.Equal("", All(Look(Card(Blue, boxes: "")))); // it promises nothing
        }

        [Theory]
        [InlineData("PDF/X-4", "/N 4", "1 0 0 rg", "without a profile, which PDF/X-4 has no room for when it is made for a press that prints cmyk: rgb")]
        [InlineData("PDF/X-3:2002", "/N 4", "/DeviceRGB cs 1 0 0 sc", "without a profile, which PDF/X-3 has no room for when it is made for a press that prints cmyk: rgb")]
        [InlineData("PDF/X-4", "/N 3", "0 1 0 0 k", "without a profile, which PDF/X-4 has no room for when it is made for a press that prints rgb: cmyk")]
        [InlineData("PDF/X-4", "/N 1", "/Eight cs 1 sc", "without a profile, which PDF/X-4 has no room for when it is made for a press that prints gray: rgb")]
        [InlineData("PDF/X-4", "/N 3", "1 0 0 rg", null)]
        [InlineData("PDF/X-4", "/N 4", "0 1 0 0 k", null)]
        [InlineData("PDF/X-4", "/N 4", "0.5 g", null)] // grey is right for any
        [InlineData("PDF/X-4", "/N 4", "/Own3 cs 1 0 0 sc", null)]
        [InlineData("PDF/X-4", "/N 3", "/Own4 cs 0 1 0 0 sc", null)]
        [InlineData("PDF/X-4", "/N 4", "/Cal cs 1 0 0 sc", null)]
        [InlineData("PDF/X-4", "/N 2", "1 0 0 rg", null)] // there is no such press
        [InlineData("PDF/X-1a:2003", "/N 4", "/Own4 cs 0 1 0 0 sc", "with a profile of their own, which PDF/X-1a has no room for: cmyk")]
        [InlineData("PDF/X-1a:2003", "/N 4", "/Own1 cs 0.5 sc", "with a profile of their own, which PDF/X-1a has no room for: gray")]
        [InlineData("PDF/X-1a:2003", "/N 4", "/CalGrey cs 0.5 sc", "with a profile of their own, which PDF/X-1a has no room for: gray")]
        public void Colours_left_to_the_press_are_those_of_the_one_it_is_made_for(string standard, string profile, string colour, string told)
        {
            var made = Card(colour + " 10 10 6 6 re f", "/ColorSpace << /Own1 [/ICCBased 5 0 R] /Own3 [/ICCBased 6 0 R] /Own4 [/ICCBased 7 0 R] " +
                "/Cal [/CalRGB << >>] /CalGrey [/CalGray << >>] /Eight [/Indexed /DeviceRGB 1 <0000ffff0000>] >>");
            foreach (var parts in new[] { 1, 3, 4 }) made.Stream("/N " + parts, "a profile");
            Assert.Equal(told == null ? "" : "colours " + told + " shape of 6 x 6 mm at 13,13", All(Look(Keeps(made, standard, profile: profile))));
        }

        [Fact]
        public void What_stands_for_the_presss_own_colours_in_a_drawing_has_a_profile()
        {
            string Said(string stands, string profile = "/N 3")
            {
                var made = Card("1 0 0 rg 10 10 6 6 re f /DeviceRGB cs 0 1 0 sc 20 10 6 6 re f", "/ColorSpace << /DefaultRGB " + stands + " >>");
                made.Stream(profile, "a profile");
                return All(Look(Keeps(made, "PDF/X-4")));
            }
            const string told = "colours without a profile, which PDF/X-4 has no room for when it is made for a press that prints cmyk: " +
                                "rgb shape of 6 x 6 mm at 13,13; rgb shape of 6 x 6 mm at 23,13";
            Assert.Equal("", Said("[/ICCBased 5 0 R]"));
            Assert.Equal(told, Said("[/ICCBased 5 0 R]", "/N 4")); // it is no such colour
            Assert.Equal(told, Said("[/DeviceRGB]")); // itself
            Assert.Equal(told, Said("/DeviceRGB"));
            Assert.Equal(told, Said("5"));
        }

        [Theory]
        [InlineData("PDF/X-1a:2003", "PDF/X-1a", "/LZWDecode", "LZW")]
        [InlineData("PDF/X-3:2003", "PDF/X-3", "/LZWDecode", "LZW")]
        [InlineData("PDF/X-3:2003", "PDF/X-3", "/JBIG2Decode", "JBIG2")]
        [InlineData("PDF/X-3:2003", "PDF/X-3", "/JPXDecode", "JPEG 2000")]
        [InlineData("PDF/X-4", "", "/JPXDecode", "")]
        [InlineData("PDF/X-3:2003", "", "/RunLengthDecode", "")]
        public void The_older_standards_have_no_room_for_newer_packing(string standard, string says, string way, string called)
        {
            var made = Card("q 20 0 0 10 10 10 cm /Photo Do Q", "/XObject << /Photo 5 0 R >>");
            var data = way == "/JPXDecode" ? "\u00ff\u00d9" : way == "/LZWDecode" ? "\u0080\u000b\u0060\u0050\u0022\u000c\u000c\u0085\u0001" : "\u0009aaaaaaaaaa\u0080";
            made.Stream("/Subtype /Image /Width 1 /Height 1 /BitsPerComponent 8 /ColorSpace /DeviceGray /Filter " + way, data);
            var said = All(Look(Keeps(made, standard)));
            Assert.Equal(called == "" ? "" : "some of it is packed by " + called + ", which " + says + " has no room for", said);
        }

        [Fact]
        public void An_empty_page_is_told()
        {
            Assert.Equal("nothing is drawn on it", All(Look(Card("0 0 0 0 k 0 0 0 0 re n"))));
            Assert.Equal("nothing is drawn on page 1; on page 2", All(Look(Card("", pages: 2))));
            Assert.Equal("nothing is drawn on it", All(Look(Card("/None gs " + Blue, "/ExtGState << /None << /ca 0 >> >>")))); // nobody sees it
        }

        [Fact]
        public void A_page_may_be_left_blank_as_the_drawing_has_it()
        {
            var made = Card(Blue, pages: 3);
            foreach (var number in new[] { 5, 6 }) made.Change(number, "<< /Type /Page /Parent 2 0 R /TrimBox [" + Points(3, 3, 93, 53) + "] /BleedBox [0 0 " + Points(96, 56) + "] >>");
            (string, string) Said(params bool[] filled)
            {
                var said = Look(made, new PdfPlan { Filled = filled.Length == 0 ? null : filled.ToList() });
                return (All(said), All(said, "notes"));
            }
            Assert.Equal(("", "nothing is drawn on page 2; on page 3"), Said());
            Assert.Equal(("", "nothing is drawn on page 2; on page 3"), Said(true, false, false));
            Assert.Equal(("nothing is drawn on page 3, and in the drawing there is something", "nothing is drawn on page 2"), Said(true, false, true));
            Assert.Equal(("", "nothing is drawn on page 2; on page 3"), Said(true)); // how many there should be is told elsewhere
        }

        [Theory]
        [InlineData("/Gone Do", "a picture that isn't in the file (1)")]
        [InlineData("BT /Gone 5 Tf (A) Tj ET", "a font that isn't in the file (1), text without a font (1)")]
        [InlineData("/Gone cs 1 scn 50 10 5 5 re f", "a colour space that isn't in the file (1)")]
        [InlineData("/Gone gs", "a setting that isn't in the file (1)")]
        [InlineData("/Gone sh", "a shade that isn't in the file (1)")]
        [InlineData("/Pattern cs /Gone scn 50 10 5 5 re f", "a pattern that isn't in the file (1)")]
        [InlineData("50 10 5 5 re fill 1 2 wx", "words no program knows (2)")]
        // what stands there is something else
        [InlineData("BT /Font 5 Tf ET", "a font that isn't in the file (1)")]
        [InlineData("/Font Do", "a picture that isn't in the file (1)")]
        [InlineData("/Font gs", "a setting that isn't in the file (1)")]
        // words without what belongs to them
        [InlineData("50 10 5 re f 1 0 0 k 1 w 50 10 m 0 l", "words without what they need (3)")]
        [InlineData("BT Tj 5 TJ 1 Td ET", "words without what they need (3)")]
        [InlineData("BT (A) Tj [(A)] TJ ET", "text without a font (2)")]
        [InlineData("[3 2 zz] 0 d", "a list or a text that isn't whole (1)")]
        [InlineData("/Span << 0 /MCID >> BDC EMC", "a list or a text that isn't whole (1)")]
        [InlineData("/Span << /MCID >> BDC EMC", "a list or a text that isn't whole (1)")]
        [InlineData("/Span << /Lang <4z> >> BDC EMC", "a list or a text that isn't whole (1)")]
        [InlineData("(A Q", "a list or a text that isn't whole (1)")]
        [InlineData("[3 2 0 d", "a list or a text that isn't whole (1)")]
        public void A_broken_file_is_told(string drawing, string what)
        {
            Assert.Equal("it is broken, and what a program shows of it differs from one to the next: " + what +
                         ". Export it anew, with other settings if it comes out so again",
                All(Look(Card(Blue + drawing, "/Font << /Font 5 >> /XObject << /Font << >> >> /ExtGState << /Font [1] >>"))));
        }

        [Theory]
        [InlineData("/F 9 [] R")] // a number was changed: what it names is nothing
        [InlineData("/F 9 0 R /Key")]
        [InlineData("/F 9 0 R /Key (A >>")]
        public void What_isn_t_written_as_it_should_be_is_told(string odd)
        {
            Assert.Contains("a part whose data is damaged (1)", All(Look(Card(Blue, "/Font << " + odd + " >>"))));
        }

        [Fact]
        public void A_part_of_a_page_that_is_missing_is_told()
        {
            var said = Look(Card(Blue, boxes: "/Contents [3 0 R 99 0 R]"));
            Assert.Equal("cmyk 1", Inks(said));
            Assert.Contains(": a drawing that isn't in the file (1). Export", All(said));
        }

        [Fact]
        public void Pages_that_are_missing_are_told()
        {
            var made = new PdfMade();
            made.Add("<< /Type /Catalog /Pages 2 0 R >>");
            made.Add("<< /Type /Pages /Count 3 /Kids [4 0 R 9 0 R 10 0 R] /MediaBox [0 0 100 100] >>");
            made.Stream("", "0 0 0 1 k 10 10 20 20 re f");
            made.Add("<< /Type /Page /Parent 2 0 R /Contents 3 0 R >>");
            var said = Look(made);
            Assert.Equal((1, "2 pages it says it has can't be read: it is damaged. Export it anew"), (said["pages"].Value<int>(), All(said)));
        }

        [Fact]
        public void Layers_that_are_switched_off_print_nothing_and_are_named()
        {
            PdfMade Layered(string drawing, string switches)
            {
                var made = Card(Blue + drawing, "/Properties << /Guides 5 0 R /Art 6 0 R /Both 7 0 R >> /XObject << /Form 8 0 R >>");
                made.Add("<< /Type /OCG /Name (Guides) /Usage << /Print << /PrintState /OFF >> >> >>");
                made.Add("<< /Type /OCG /Name (\u00feÿ\u0005A\u0005B) >>"); // two letters in UTF-16
                made.Add("<< /Type /OCMD /OCGs [5 0 R 6 0 R] /P /AllOn >>");
                made.Stream("/Subtype /Form /OC 5 0 R", "1 0 0 rg 20 20 5 5 re f");
                made.Change(1, "<< /Type /Catalog /Pages 2 0 R /OCProperties << /OCGs [5 0 R 6 0 R] /D << " + switches + " >> >> >>");
                return made;
            }
            const string red = " BDC 1 0 0 rg 10 10 5 5 re f EMC ";
            void Is(string inks, string named, string drawing, string switches)
            {
                var said = Look(Layered(drawing, switches));
                Assert.Equal((inks, named == null ? null : "layers that are switched off, so nothing on them is printed: " + named),
                    (Inks(said), said["notes"] == null ? null : All(said, "notes")));
            }
            Is("cmyk 1, rgb 1", null, "/OC /Guides" + red, "/ON [5 0 R]");
            Is("cmyk 1", "Guides", "/OC /Guides" + red, "/OFF [5 0 R]");
            Is("cmyk 1", "\u0541\u0542", "/OC /Art" + red, "/BaseState /OFF /ON [5 0 R]");
            Is("cmyk 1", "Guides", "/OC /Both" + red, "/OFF [5 0 R]"); // both have to be on
            Is("cmyk 1", "Guides", "/Form Do", "/OFF [5 0 R]");
            Is("cmyk 1", "Guides", "/OC /Guides" + red, "/AS [<< /Event /Print /OCGs [5 0 R] >>]"); // seen, and not printed
            Is("cmyk 1, rgb 1", null, "/OC /Guides BDC EMC" + red.Replace(" BDC", "/X BMC"), "/OFF [5 0 R]"); // nothing on it
            Is("cmyk 1, rgb 1", null, "/OC /Art BDC /OC /Guides BDC EMC" + red.Replace(" BDC", "").Replace("EMC", "") + "EMC", "/OFF [5 0 R]");
        }

        [Fact]
        public void Notes_that_print_are_a_part_of_the_page()
        {
            PdfMade Noted(string note)
            {
                var made = Card(Blue, boxes: "/TrimBox [" + Points(3, 3, 93, 53) + "] /BleedBox [" + Points(0, 0, 96, 56) + "] /Annots [5 0 R]");
                made.Add("<< /Type /Annot /Subtype /Stamp /Rect [" + Points(23, 23, 33, 28) + "] " + note + " >>");
                made.Stream("/Subtype /Form /BBox [0 0 100 50]", "1 0 0 rg 0 0 100 50 re f");
                return made;
            }
            var said = Look(Noted("/F 4 /AP << /N 6 0 R >>"), new PdfPlan { Colors = "cmyk" });
            Assert.Equal(("not everything is cmyk: rgb shape of 10 x 5 mm at 25,23", "1 note, stamp or form field in it that prints too"),
                (All(said).Replace("22.5", "23"), All(said, "notes")));
            foreach (var other in new[]
                     {
                         "/AP << /N 6 0 R >>", "/F 6 /AP << /N 6 0 R >>", "/F 4", "/F 4 /AP << /N << /On 6 0 R >> >> /AS /Off", "/F 4 /AP << /N 6 0 R >> /Subtype /Popup"
                     }) // for the screen alone, hidden, without a look, not in that state, what opens beside another
                Assert.Equal("cmyk 1", Inks(Look(Noted(other))));
            Assert.Equal("cmyk 1, rgb 1", Inks(Look(Noted("/F 4 /AP << /N << /On 6 0 R >> >> /AS /On"))));
        }

        [Fact]
        public void What_only_other_programs_read_is_no_fault()
        {
            Assert.Equal("", All(Look(Card("/OC /Layer BDC /Span << /MCID 0 >> BDC /Artifact BMC /X MP /X /P DP " + Blue +
                                           "EMC EMC EMC [3 2] 0 d 1 J 1 j 4 M 0 i /Perceptual ri BX EX"))));
        }

        [Fact]
        public void A_locked_one_is_a_problem_and_its_size_is_told()
        {
            var made = Card(Blue);
            made.Trailer = "/Encrypt << /Filter /Standard /V 2 >>";
            var said = Look(made);
            Assert.Equal("90 x 50", said["sizeMm"].AsString());
            Assert.Equal("a password locks it: what is on its pages can't be read, and a shop can't use it", All(said));
            // Its pages too, as newer ones have it.
            made = Card(Blue);
            made.Trailer = "/Encrypt << /Filter /Standard /V 5 /StmF /StdCF /CF << /StdCF << /CFM /AESV3 >> >> >> /Root 99 0 R";
            Assert.Equal("a password locks it", Assert.Throws<InvalidDataException>(() => Look(made)).Message);
        }

        // ------------------------------------------------------------ files made to harm

        [Theory]
        [InlineData("")]
        [InlineData("%PDF-1.4")]
        [InlineData("GIF89a")]
        [InlineData("%PDF-1.4\n1 0 obj\n<< /Type /Catalog >>\nendobj\ntrailer\n<< /Root 1 0 R >>")]
        [InlineData("%PDF-1.4\n1 0 obj\n<< /Pages 1 0 R /Kids [1 0 R] >>\nendobj\ntrailer\n<< /Root 1 0 R >>")]
        [InlineData("%PDF-1.4\n1 0 obj\n1 0 R\nendobj\ntrailer\n<< /Root 1 0 R >>")]
        [InlineData("%PDF-1.4\nxref\n0 2000000000\ntrailer\n<< /Root 1 0 R >>\nstartxref\n9\n")]
        [InlineData("%PDF-1.4\n1 0 obj\n<< /Type /XRef /W [8 8 8] /Index [0 2000000000] /Length 3 >>\nstream\nabc\nendstream\nendobj\nstartxref\n9\n")]
        public void What_is_no_pdf_is_refused_with_why(string said)
        {
            var failed = Assert.Throws<InvalidDataException>(() => Look(PdfMade.Latin(said)));
            Assert.Matches("^(it (doesn't begin as one|ends too soon)|no pages can be found in it)$", failed.Message);
        }

        private static string Deep(string open, int times)
        {
            return string.Concat(Enumerable.Repeat(open, times));
        }

        [Fact]
        public void What_is_nested_without_an_end_is_refused()
        {
            Assert.Throws<InvalidDataException>(() => Look(Card(Deep("[", 200000))));
            Assert.Throws<InvalidDataException>(() => Look(Card("", Deep("/A << ", 200000))));
            Assert.Throws<InvalidDataException>(() => Look(Card(Deep("q ", 200000))));

            // One that is drawn in itself, and one that draws the next ten times, twenty deep.
            var made = Card("/Self Do", "/XObject << /Self 5 0 R >>");
            made.Stream("/Subtype /Form", "/Self Do");
            Assert.Throws<InvalidDataException>(() => Look(made));
            made = Card("/Next Do", "/XObject << /Next 5 0 R >>");
            for (var i = 0; i < 20; i++)
                made.Stream("/Subtype /Form /Resources << /XObject << /Next " + (6 + i) + " 0 R >> >>", Deep("/Next Do ", 10));
            made.Stream("/Subtype /Form", "0 0 1 1 re f");
            Assert.Throws<InvalidDataException>(() => Look(made));

            // Pages in pages.
            made = new PdfMade();
            made.Add("<< /Pages 2 0 R >>");
            for (var i = 0; i < 20000; i++) made.Add("<< /Kids [" + (i + 3) + " 0 R] >>");
            made.Add("<< /MediaBox [0 0 9 9] >>");
            Assert.Throws<InvalidDataException>(() => Look(made));
        }

        [Fact]
        public void Much_that_says_little_takes_seconds()
        {
            var watch = Stopwatch.StartNew();
            Assert.Throws<InvalidDataException>(() => Look(Card("BT /F 5 Tf [" + Deep("(A) -9 ", 2000000) + "] TJ ET", "/Font << /F << /Subtype /Type1 >> >>")));

            // Lengths that are each in the next object, a font that says its widths over and over.
            var made = Card(Blue);
            for (var i = 0; i < 30000; i++) made.Add("<< /Length " + (made.Count + 2) + " 0 R >>\nstream\nendstream");
            Assert.Equal("", All(Look(made, new PdfPlan())));
            Assert.Equal("", All(Look(Card(Blue, "/Font << /F << /Subtype /Type0 /DescendantFonts [<< /W [" + Deep("0 65535 9 ", 9000) + "] >>] >> >>"))));
            made = Card(Blue + "BT /F 5 Tf (AA) Tj ET", "/Font << /F 5 0 R >>");
            made.Add("<< /Subtype /Type0 /DescendantFonts [<< /FontDescriptor << /FontFile2 3 0 R >> /W [" + Deep("0 65535 9 ", 90000) + "] >>] >>");
            Assert.Equal("", All(Look(made)));

            // So many contours in one thick line, and in one frame.
            var lines = string.Concat(Enumerable.Range(0, 20000).Select(i => 9 + i % 60 + " " + (9 + i % 31) + " m " + (12 + i % 60) + " " + (9 + i % 31) + " l "));
            Assert.Equal("", All(Look(Card(Blue + "0 0 0 1 K 3 w 1 J 1 j " + lines + "S " + lines + "W n 0 0 90 50 re f"))));
            Assert.InRange(watch.Elapsed.TotalSeconds, 0, 60);
        }

        [Fact]
        public void Frames_in_frames_take_seconds()
        {
            var watch = Stopwatch.StartNew();
            var frame = "9 9 m " + string.Concat(Enumerable.Range(0, 1000).Select(i => i % 90 + " " + (i % 2 == 0 ? -2 : 52) + " l ")) + "W n ";
            Look(Card(Deep(frame, 500) + Deep("-3 -3 96 56 re f ", 1500)));
            Assert.InRange(watch.Elapsed.TotalSeconds, 0, 60);
        }

        [Fact]
        public void Whoever_has_the_drawing_is_asked_where_the_call_runs()
        {
            // Not where the file is looked through: that may be ended from outside at any moment.
            int here = Thread.CurrentThread.ManagedThreadId, asked = 0;
            var said = Look(Card(Blue), new PdfPlan
            {
                Spots = new List<string> { "Gold" },
                DrawnWith = lost =>
                {
                    asked = Thread.CurrentThread.ManagedThreadId;
                    return lost;
                }
            });
            Assert.Equal(here, asked);
            Assert.StartsWith("spot colours the drawing has and the file hasn't", All(said));
        }

        [Fact]
        public void Little_that_unpacks_to_much_is_refused()
        {
            var watch = Stopwatch.StartNew();
            var made = Card("", boxes: "/Contents [" + Deep("5 0 R ", 1000) + "]");
            made.Stream("/Filter /FlateDecode", PdfMade.Deflated(new byte[4 << 20]));
            Assert.Throws<InvalidDataException>(() => Look(made));
            Assert.InRange(watch.Elapsed.TotalSeconds, 0, 60); // a few, and more on a PC that is busy with other things
        }

        [Fact]
        public void Whatever_is_in_it_a_look_ends_in_its_time()
        {
            foreach (var what in new[] { Blue, "[] ", "(a) " }) // the last two say nothing
                Assert.Equal("it takes longer than 0.05 s to be looked through", Assert.Throws<InvalidDataException>(() =>
                    Look(Card(string.Concat(Enumerable.Repeat(what, 3000000 / what.Length))).Bytes(), null, new Looking(TimeSpan.FromSeconds(0.05)))).Message);
        }
    }
}
