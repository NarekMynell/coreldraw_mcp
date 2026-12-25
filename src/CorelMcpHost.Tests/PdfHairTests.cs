using System;
using System.Globalization;
using System.Linq;
using CorelMcp.Host;
using CorelMcp.Json;
using Xunit;

namespace CorelMcpHost.Tests
{
    /// <summary>Lines that are drawn as shapes: they may not print either, when they are as thin.</summary>
    public sealed class PdfHairTests : PdfTests
    {
        private const string Thinner = "lines thinner than 0.09 mm (a quarter point) may not print: ";

        /// <summary>What is told of the thin lines of a card on which that is drawn, mm.</summary>
        private string Hairs(string drawing, string resources = "")
        {
            var said = Look(Card(drawing, resources));
            var note = All(said, "notes").Split('|').Select(one => one.Trim()).FirstOrDefault(one => one.StartsWith(Thinner)) ?? "";
            Assert.Equal(note.Length > 0, said["thinnestLineMm"] != null && said["thinnestLineMm"].Value<double>() < 0.088);
            return note.Length == 0 ? "" : note.Substring(Thinner.Length);
        }

        /// <summary>A contour through these places round 40, 25, turned by so much.</summary>
        private static string Round(double turned, params double[] places)
        {
            var said = "";
            for (var i = 0; i < places.Length; i += 2)
            {
                double x = places[i] * Math.Cos(turned) - places[i + 1] * Math.Sin(turned), y = places[i] * Math.Sin(turned) + places[i + 1] * Math.Cos(turned);
                said += string.Format(CultureInfo.InvariantCulture, "{0:0.#####} {1:0.#####} {2} ", 40 + x, 25 + y, i == 0 ? "m" : "l");
            }
            return said + "h ";
        }

        private static string Ring(double radius)
        {
            var handle = radius * 0.5522847;
            return string.Format(CultureInfo.InvariantCulture, "{0} 25 m {0} {3} {4} {1} 40 {1} c {5} {1} {2} {3} {2} 25 c {2} {6} {5} {7} 40 {7} c {4} {7} {0} {6} {0} 25 c h ",
                40 + radius, 25 + radius, 40 - radius, 25 + handle, 40 + handle, 40 - handle, 25 - handle, 25 - radius);
        }

        [Theory]
        [InlineData("20 25 40 0.05 re f", "0.05 mm at 40,25")]
        [InlineData("20 5 0.05 40 re f", "0.05 mm at 20,25")]
        [InlineData("20 25 40 0.08 re f", "0.08 mm at 40,25")]
        [InlineData("20 25 40 0.1 re f", "")]
        [InlineData("20 25 1.1 0.05 re f", "0.05 mm at 21,25")]
        [InlineData("20 25 0.8 0.05 re f", "")] // a crumb
        [InlineData("20 25 m 20 25.7 l 20.7 25.7 l 20.7 25 l 20.1 25 l 20.1 25.1 l 20.65 25.1 l 20.65 25.65 l 20.05 25.65 l 20.05 25 l h f", "")] // a rugged one
        [InlineData("20 25 40 0 re f", "0 mm at 40,25")] // as thin as the machine can draw it
        [InlineData("20 25 m 60 25 l f", "0 mm at 40,25")]
        [InlineData("20 25 m 60 25 l h f", "0 mm at 40,25")]
        [InlineData("20 25 m 60 25 l 60 25.001 l 20 25.001 l h f", "0.001 mm at 40,25")]
        [InlineData("20 25 m 20 25 l 60 30 l h f", "")] // what is left of a drawing, and is no line
        [InlineData("20 25 m 30 25 l 40 25 l 50 25 l 60 25 l 50 25 l 40 25 l h f", "")]
        [InlineData("20 25 m 60 25 l 20 25 l 20 25.001 l h f", "")]
        [InlineData("20 25 40 0.05 re 20 30 40 0.03 re 20 40 40 5 re f", "0.03 mm at 40,30; 0.05 mm at 40,25")]
        [InlineData("20 25 m 40 25.05 l 60 25 l 40 45 l h f", "")] // a wedge
        [InlineData("20 25 m 60 25.1 l 60 25 l h f", "")] // what grows thicker isn't as thin all along
        public void What_is_as_thin_all_along_is_a_line(string drawing, string told)
        {
            Assert.Equal(told, Hairs(drawing));
        }

        [Theory]
        [InlineData(0.3)]
        [InlineData(0.8)]
        [InlineData(2)]
        [InlineData(3.1)]
        public void Whichever_way_it_runs(double turned)
        {
            Assert.Equal("0.05 mm at 40,25", Hairs(Round(turned, -10, 0, 10, 0, 10, 0.05, -10, 0.05) + "f"));
            // With a corner; and a frame, whose middle is empty.
            Assert.Equal("0.05 mm at", Hairs(Round(turned, 0, 0, 12, 0, 12, 12, 11.95, 12, 11.95, 0.05, 0, 0.05) + "f").Substring(0, 10));
            Assert.Equal("0.05 mm at 40,25", Hairs(Round(turned, -10, -6, 10, -6, 10, 6, -10, 6) + Round(turned, -9.95, -5.95, 9.95, -5.95, 9.95, 5.95, -9.95, 5.95) + "f*"));
        }

        [Theory]
        [InlineData(3)]
        [InlineData(10)]
        [InlineData(20)]
        public void A_round_one_too(double radius)
        {
            Assert.Equal("0.05 mm at 40,25", Hairs(Ring(radius) + Ring(radius - 0.05) + "f*"));
            Assert.Equal("", Hairs(Ring(radius) + Ring(radius - 0.12) + "f*"));
            Assert.Equal("", Hairs(Ring(radius) + "f"));
        }

        [Fact]
        public void What_lies_between_two_contours_is_painted_as_the_drawing_says()
        {
            const string outer = "20 10 40 30 re ", inner = "20.05 10.05 39.9 29.9 re ", back = "20.05 10.05 m 20.05 39.95 l 59.95 39.95 l 59.95 10.05 l h ";
            Assert.Equal("0.05 mm at 40,25", Hairs(outer + inner + "f*"));
            Assert.Equal("0.05 mm at 40,25", Hairs(inner + outer + "f*"));
            Assert.Equal("0.05 mm at 40,25", Hairs(outer + back + "f")); // the other way round: an opening
            Assert.Equal("", Hairs(outer + inner + "f")); // the same way round: nothing is left out
            Assert.Equal("", Hairs(outer + outer + "f*")); // nothing at all
            Assert.Equal("", Hairs(outer + "20.05 10.05 39.9 20 re f*")); // thin on three sides only
            // A frame with two openings, and one with an island in it.
            Assert.Equal("0.05 mm at 40,25", Hairs(outer + "20.05 10.05 19.9 29.9 re 40 10.05 19.95 29.9 re f*"));
            Assert.Equal("", Hairs(outer + "20.05 10.05 19.9 29.9 re 40 10.05 19.95 29.9 re 45 20 10 10 re f*"));
        }

        [Fact]
        public void A_strip_of_something_wider_is_no_line()
        {
            string Strips(int count, double wide, double step, string way, Func<int, string> colour) => string.Concat(Enumerable.Range(0, count).Select(i =>
                string.Format(CultureInfo.InvariantCulture, way == "up" ? "{0} {1:0.####} 10 {2:0.####} 30 re f " : "{0} 10 {1:0.####} 40 {2:0.####} re f ", colour(i), 20 + i * step, wide)));
            string Grey(int i) => (0.9 - i * 0.02).ToString("0.##", CultureInfo.InvariantCulture) + " g";
            // A gradient of steps, as programs draw it: side by side, over each other by a hair, or a hair apart.
            Assert.Equal("", Hairs(Strips(40, 0.05, 0.05, "up", Grey)));
            Assert.Equal("", Hairs(Strips(40, 0.05, 0.05, "along", Grey)));
            Assert.Equal("", Hairs(Strips(40, 0.06, 0.05, "up", Grey)));
            Assert.Equal("", Hairs(Strips(40, 0.05, 0.055, "up", Grey)));
            // Two of them are still thin together; a black one beside a light one is a line; and so are those that don't touch.
            Assert.Equal("0.02 mm at 20,25; 0.02 mm at 20,25", Hairs(Strips(2, 0.02, 0.02, "up", Grey)));
            Assert.Equal("0.05 mm at 20,25; 0.05 mm at 20,25", Hairs(Strips(2, 0.05, 0.05, "up", i => i == 0 ? "0 g" : "0.5 g")));
            Assert.Equal("0.05 mm at 20,25; 0.05 mm at 20,25; 0.05 mm at 21,25", Hairs(Strips(3, 0.05, 0.3, "up", Grey)));
            // The last strip beside what goes on in its colour, and a line on a field, or along its edge in another colour.
            Assert.Equal("", Hairs("0.5 g 20 10 0.05 30 re f 0.55 g 20.05 10 20 30 re f"));
            Assert.Equal("", Hairs("0.55 g 20.05 10 20 30 re f 0.5 g 20 10 0.05 30 re f"));
            Assert.Equal("0.05 mm at 30,25", Hairs("0.55 g 20 10 20 30 re f 0.5 g 30 10 0.05 30 re f"));
            Assert.Equal("0.05 mm at 20,25", Hairs("0.9 g 20.05 10 20 30 re f 0 g 20 10 0.05 30 re f"));
            // In one shape as well.
            Assert.Equal("", Hairs("20 10 0.05 30 re 20.05 10 0.05 30 re 20.1 10 0.05 30 re f"));
            Assert.Equal("", Hairs("20 10 5 30 re 25 10 0.05 30 re f"));
            Assert.Equal("", Hairs("25 10 0.05 30 re 20 10 5 30 re f"));
            Assert.Equal("0.05 mm at 26,25", Hairs("20 10 5 30 re 26 10 0.05 30 re 30 10 5 30 re f"));
        }

        [Fact]
        public void One_with_a_line_round_it_is_as_much_thicker()
        {
            const string thin = "20 10 0.05 30 re ";
            Assert.Equal("", Hairs(thin + "0.2 w B"));
            Assert.Equal("", Hairs(thin + "f 0.2 w " + thin + "S"));
            Assert.Equal("", Hairs("0.2 w " + thin + "S " + thin + "f"));
            Assert.Equal("0.05 mm at 20,25", Hairs(thin + "f 0.2 w 40 10 0.05 30 re S"));
            Assert.Equal("0.01 mm at 20,25; 0.05 mm at 20,25", Hairs(thin + "f 0.01 w " + thin + "S")); // both are too thin
            // CorelDRAW fills a straight line too, and may draw its outline as a shape over that.
            const string white = "0 0 1 rg 10 5 40 40 re f 1 g 20 10 m 20 40 l h f ";
            Assert.Equal("white 0 mm at 20,25", Hairs(white));
            Assert.Equal("", Hairs(white + "0.5 g 19.94 9.94 0.12 30.12 re f"));
            Assert.Equal("white 0 mm at 20,25", Hairs(white + "0.5 g 19.94 9.94 0.12 20 re f")); // not over all of it
            Assert.Equal("white 0 mm at 20,25", Hairs(white + "0.5 g 19 9 2 32 re 19.5 9.5 1 31 re f*")); // round it
            Assert.Equal("white 0 mm at 20,25", Hairs(white + "/Half gs 0.5 g 19.94 9.94 0.12 30.12 re f", "/ExtGState << /Half << /ca 0.5 >> >>")); // seen through it
        }

        [Fact]
        public void Only_what_is_seen_counts()
        {
            Assert.Equal("", Hairs("1 g 20 10 0.05 30 re f")); // white on the paper
            Assert.Equal("white 0.05 mm at 30,25", Hairs("0 0 1 rg 20 5 20 40 re f 1 g 30 10 0.05 30 re f"));
            Assert.Equal("white 0.05 mm at 30,25", Hairs("0 0 1 rg 20 5 20 40 re f 1 g 30 10 0.05 30 re 60 10 0.05 30 re f"));
            Assert.Equal("0.05 mm at 20,20", Hairs("20 10 0.05 20 re 95 10 0.05 20 re f")); // the other one lies beside the page
            Assert.Equal("0.05 mm at 20,15", Hairs("10 10 20 10 re W n 20 5 0.05 30 re 40 5 0.05 30 re f")); // as far as it is let through
            // A cutter goes by where a line runs, not by how thick it is.
            Assert.Equal("", Hairs("/Cut cs 1 scn 20 10 0.05 30 re f", "/ColorSpace << /Cut [/Separation /CutContour /DeviceCMYK << /FunctionType 2 /Domain [0 1] /C0 [0 0 0 0] /C1 [0 1 0 0] /N 1 >>] >>"));
        }

        [Fact]
        public void A_pattern_may_be_made_of_such_lines()
        {
            var made = Card("/Pattern cs /Tile scn 20 10 30 20 re f", "/Pattern << /Tile 5 0 R >>");
            made.Stream("/Type /Pattern /PatternType 1 /PaintType 1 /TilingType 1 /BBox [0 0 10 10] /XStep 10 /YStep 10 /Resources << >>", "5 0 0.1 10 re f");
            Assert.Contains("lines thinner than 0.09 mm (a quarter point) may not print: 0.035 mm at 35,20", All(Look(made), "notes"));
        }
    }
}
