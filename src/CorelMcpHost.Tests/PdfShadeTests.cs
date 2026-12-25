using System.Collections.Generic;
using System.Linq;
using CorelMcp.Host;
using Xunit;

namespace CorelMcpHost.Tests
{
    /// <summary>Gradients: where they end by themselves, what they look like, how much ink there is in them.</summary>
    public sealed class PdfShadeTests : PdfTests
    {
        private const string Rgb = "/ColorSpace /DeviceRGB ", Colours = "/ColorSpace << /Pink [/Separation /Pink /DeviceCMYK 9 0 R] >> ";

        /// <summary>A field at the left, 10 to 30 mm up, that goes on into the bleed, filled with a gradient.</summary>
        private const string On = "q -3 10 40 20 re W n /Fade sh Q ", Filled = "/Pattern cs /Fade scn -3 10 40 20 re f ";

        /// <summary>From blue, that of the card, to black; and to white.</summary>
        private const string ToBlack = "/Function << /FunctionType 2 /Domain [0 1] /C0 [0 0.4 1] /C1 [0 0 0] /N 1 >> ",
            ToWhite = "/Function << /FunctionType 2 /Domain [0 1] /C0 [0 0.4 1] /C1 [1 1 1] /N 1 >> ";

        /// <summary>A card with a gradient, by itself and as what a shape is filled with; that one in the card's mm too.</summary>
        private static PdfMade Shaded(string drawing, string shade, string more = "")
        {
            var way = "/PatternType 2 /Matrix [" + Points(1) + " 0 0 " + Points(1) + " " + Points(3, 3) + "] /Shading ";
            return Card(drawing, Colours + "/Shading << /Fade " + shade + " >> /Pattern << /Fade << " + way + shade + " >> >> " +
                                 "/ExtGState << /Half << /ca 0.5 >> /Plain << /ca 1 >> >> /XObject << /F5 5 0 R >> " + more);
        }

        private string Cut(string drawing, string shade)
        {
            return Cut(Shaded(drawing, "<< " + shade + " >>"));
        }

        // ------------------------------------------------------------ where they end

        [Theory]
        [InlineData("/Coords [0 0 40 0]", "ends")]
        [InlineData("/Coords [40 0 0 0]", "ends")]
        [InlineData("/Coords [0 0 40 0] /Extend [true true]", "")]
        [InlineData("/Coords [0 0 40 0] /Extend [true false]", "")]
        [InlineData("/Coords [0 0 40 0] /Extend [false true]", "ends")]
        [InlineData("/Coords [40 0 0 0] /Extend [false true]", "")]
        [InlineData("/Coords [-3 0 40 0]", "")]
        [InlineData("/Coords [-1 0 40 0]", "short 1 mm")]
        [InlineData("/Coords [5 0 40 0]", "")] // it ends well inside
        [InlineData("/Coords [0 0 0 50]", "")] // from below to above
        [InlineData("/Coords [0 10 0 20]", "")]
        [InlineData("/Coords [0 0 40 0] /Extend [true true] /BBox [0 0 40 50]", "ends")]
        [InlineData("/Coords [0 0 40 0] /Extend [true true] /BBox [40 50 -3 0]", "")]
        [InlineData("/Coords [7 7 7 7] /Extend [true true]", "nothing is drawn on it")] // it has no length
        [InlineData("/Coords [7 7 7 7]", "nothing is drawn on it")]
        [InlineData("", "")] // nobody knows where it goes: it is taken to be all over
        public void A_gradient_ends_where_it_says(string where, string told)
        {
            Assert.Equal(told, Cut(On, "/ShadingType 2 " + Rgb + ToBlack + where));
            Assert.Equal(told, Cut(Filled, "/ShadingType 2 " + Rgb + ToBlack + where));
            Assert.Equal(told, Cut(On, "/ShadingType 2 " + Rgb + where)); // whatever its colours are
        }

        [Theory]
        [InlineData("/Coords [20 20 0 20 20 8]", "")] // a round inside
        [InlineData("/Coords [10 20 0 10 20 10]", "")] // it only touches the line
        [InlineData("/Coords [20 20 0 20 20 8] /Extend [false true]", "")]
        [InlineData("/Coords [20 20 8 20 20 0] /Extend [true false]", "")]
        [InlineData("/Coords [20 20 0 20 20 8] /Extend [false true] /BBox [0 0 40 50]", "ends")]
        [InlineData("/Coords [5000 20 0 5000 20 5000]", "ends left from 1 to 50 mm")] // as good as straight
        [InlineData("/Coords [5000 20 5000 5000 20 0]", "ends left from 1 to 50 mm")]
        [InlineData("/Coords [5000 20 0 5000 20 5003]", "")]
        // one beside the other: a band and a cone, that go on
        [InlineData("/Coords [20 10 20 20 30 20] /Extend [true true]", "ends")]
        [InlineData("/Coords [17 10 20 17 30 20] /Extend [true true]", "")]
        [InlineData("/Coords [19 10 20 19 30 20] /Extend [true true]", "short 1 mm")]
        [InlineData("/Coords [20 20 20 30 20 20] /Extend [false true]", "")] // round where it begins, it only touches the line
        [InlineData("/Coords [30 20 20 20 20 20] /Extend [true false]", "")]
        [InlineData("/Coords [5000 20 5000 5100 20 5000] /Extend [false true]", "ends left from 1 to 50 mm")]
        [InlineData("/Coords [5100 20 5000 5000 20 5000] /Extend [true false]", "ends left from 1 to 50 mm")]
        [InlineData("/Coords [30 20 0 20 20 5]", "")]
        [InlineData("/Coords [30 20 0 20 20 5] /Extend [false true]", "")]
        [InlineData("/Coords [20 20 5 30 20 0] /Extend [true false]", "")]
        [InlineData("/Coords [30 20 0 20 20 9.99] /Extend [false true]", "")]
        [InlineData("/Coords [30 20 0 20 20 3] /Extend [false true]", "")] // aslant
        [InlineData("/Coords [30 20 5 20 20 5] /Extend [false true] /BBox [0 0 40 50]", "ends left from 15 to 25 mm")]
        public void A_round_one_too(string where, string told)
        {
            Assert.Equal(told, Cut(where.StartsWith("/Coords [5") ? "q -3 -3 43 56 re W n /Fade sh Q" : On, "/ShadingType 3 " + Rgb + ToBlack + where));
        }

        [Theory]
        [InlineData("/Coords [0 20 5 0 20 10]", "ends left from 15 to 25 mm")] // a ring
        [InlineData("/Coords [0 20 10 0 20 5]", "ends left from 15 to 25 mm")]
        [InlineData("/Coords [0 20 5 0 20 10] /Extend [true false]", "")]
        [InlineData("/Coords [0 20 10 0 20 5] /Extend [false true]", "")]
        [InlineData("/Coords [0 20 5 0 20 7] /Extend [false true]", "ends left from 15 to 25 mm")]
        [InlineData("/Coords [0 20 5 0 20 7]", "ends left from 10 to 13 mm; left from 15 to 25 mm; left from 27 to 30 mm")]
        // one beside the other: a band, as far as it goes
        [InlineData("/Coords [30 20 5 10 20 5]", "ends")]
        [InlineData("/Coords [30 20 5 10 20 5] /Extend [false true]", "ends left from 10 to 15 mm; left from 25 to 30 mm")]
        [InlineData("/Coords [30 20 5 10 20 5] /Extend [true false]", "ends")]
        [InlineData("/Coords [30 20 5 -20 20 5]", "ends left from 10 to 15 mm; left from 25 to 30 mm")]
        [InlineData("/Coords [30 20 0 -30 20 14]", "ends left from 10 to 13 mm; left from 27 to 30 mm")] // a cone
        public void What_a_round_one_leaves_bare_is_as_it_was(string where, string told)
        {
            Assert.Equal(told, Cut("0 0.4 1 rg 0 10 40 20 re f " + On, "/ShadingType 3 " + Rgb + ToBlack + where));
        }

        [Theory]
        [InlineData("[40 0 0 20 0 10]", "ends")]
        [InlineData("[43 0 0 20 -3 10]", "")]
        [InlineData("[0 20 40 0 0 10]", "ends")]
        [InlineData("[41 0 0 20 -1 10]", "short 1 mm")]
        public void One_by_a_rule_for_each_place_covers_its_own_room(string matrix, string told)
        {
            Assert.Equal(told, Cut(On, "/ShadingType 1 " + Rgb + "/Matrix " + matrix));
        }

        [Fact]
        public void What_a_shape_has_where_its_gradient_is_bare()
        {
            string shade = "/ShadingType 2 " + Rgb + ToBlack + "/Coords [0 0 40 0] /Background ";
            Assert.Equal("", Cut(Filled, shade + "[0 0.4 1]"));
            Assert.Equal("changes", Cut(Filled, shade + "[1 0 0]"));
            Assert.Equal("ends", Cut(Filled, shade + "[1 1 1]"));
            Assert.Equal("ends", Cut(On, shade + "[0 0.4 1]")); // laid by itself it has none
            Assert.Equal("", Cut("0 0.4 1 rg 0 10 40 20 re f 0 g -3 10 3 20 re f /Half gs " + Filled, "/ShadingType 2 " + Rgb + "/Coords [0 0 40 0] /Background [0 0 0]" +
                "/Function << /FunctionType 2 /Domain [0 1] /C0 [0 0 0] /C1 [0 0 0] /N 1 >>").Replace("changes", "")); // one film, not two
            // Two films would let a quarter of the white through, one lets half.
            Assert.Equal("", Cut("/Half gs " + Filled + "/Plain gs 0.5 0.7 1 rg -3 10 3 20 re f", shade + "[0 0.4 1]"));
        }

        [Fact]
        public void A_gradient_lies_as_the_drawing_it_is_in_does()
        {
            // The drawing is twice as large, what is drawn in it half: only the first counts for the gradient.
            string Told(string coords)
            {
                var made = Card("q 2 0 0 2 0 0 cm /F5 Do Q", "/XObject << /F5 5 0 R >>");
                made.Stream("/Subtype /Form /BBox [-9 -9 99 59] /Resources << /Pattern << /Fade << /Shading << /ShadingType 2 " + Rgb + ToBlack + coords + " >> >> >> >>",
                    "0.5 0 0 0.5 0 0 cm " + Filled);
                return Cut(made);
            }
            Assert.Equal("", Told("/Coords [-1.5 0 20 0]"));
            Assert.Equal("ends", Told("/Coords [0 0 20 0]"));
            Assert.Equal("short 1 mm", Told("/Coords [-0.5 0 20 0]"));
        }

        [Theory]
        [InlineData(4, 0, "ends")]
        [InlineData(4, -3, "")]
        [InlineData(5, 0, "ends")]
        [InlineData(5, -3, "")]
        [InlineData(6, 0, "ends")]
        [InlineData(6, -3, "")]
        [InlineData(7, 0, "ends")]
        [InlineData(7, -3, "")]
        [InlineData(7, -1, "short 1 mm")]
        public void A_mesh_ends_where_its_pieces_do(int kind, int left, string told)
        {
            var data = new List<byte>();
            // Five steps a mm, from 3 mm left of the card and its lower edge on.
            void Spot(double x, double y) => data.AddRange(new[] { (byte)(5 * (x + 3)), (byte)(5 * y) });
            void Colour() => data.AddRange(new byte[] { 0, 100, 200 });
            void Side(double x0, double y0, double x1, double y1, bool whole = true)
            {
                Spot((2 * x0 + x1) / 3, (2 * y0 + y1) / 3);
                Spot((x0 + 2 * x1) / 3, (y0 + 2 * y1) / 3);
                if (whole) Spot(x1, y1);
            }
            void Corner(int flag, double x, double y)
            {
                if (kind == 4) data.Add((byte)flag);
                Spot(x, y);
                Colour();
            }
            if (kind < 6)
            {
                // Two triangles with a side in common, or two rows of two corners.
                Corner(0, left, 10);
                Corner(0, 40, 10);
                Corner(0, left, 30);
                Corner(1, 40, 30);
            }
            else
                for (var i = 0; i < 2; i++)
                {
                    // One from 10 to 20 mm up, and one that goes on from its upper side.
                    data.Add((byte)(i == 0 ? 0 : 2));
                    if (i == 0) Spot(left, 10);
                    if (i == 0) Side(left, 10, 40, 10);
                    double from = i == 0 ? 40 : left, to = i == 0 ? left : 40, low = i == 0 ? 10 : 20;
                    Side(from, low, from, low + 10);
                    Side(from, low + 10, to, low + 10);
                    Side(to, low + 10, to, low, false);
                    for (var one = 0; one < (kind == 7 ? 4 : 0); one++) Spot(20, 25); // those inside don't matter
                    for (var one = 0; one < (i == 0 ? 4 : 2); one++) Colour();
                }
            var made = Card(On, "/Shading << /Fade 5 0 R >>");
            made.Stream("/ShadingType " + kind + " " + Rgb + "/BitsPerCoordinate 8 /BitsPerComponent 8 /BitsPerFlag 8 /VerticesPerRow 2 " +
                        "/Decode [-3 48 0 51 0 1 0 1 0 1]", data.ToArray());
            Assert.Equal(told, Cut(made));
        }

        // ------------------------------------------------------------ what they look like

        private const string Sideways = "/ShadingType 2 /Extend [true true] /Coords [0 0 40 0] ", Upwards = "/ShadingType 2 /Extend [true true] /Coords [0 10 0 30] ",
            Higher = "/ShadingType 2 /Extend [true true] /Coords [0 10 0 34] ";

        /// <summary>One gradient that ends at the cut line, on what lies there.</summary>
        private const string Here = "q 0 10 40 20 re W n /Fade sh Q ";

        [Theory]
        [InlineData(Blue + Here, Sideways + Rgb + ToBlack, "")] // where it ends it is as blue as what follows
        [InlineData(Here, Sideways + Rgb + ToBlack, "ends")]
        [InlineData(Blue + Here, Sideways + Rgb + "/Function << /FunctionType 2 /Domain [0 1] /C0 [1 0.4 0] /C1 [0 0 0] /N 1 >>", "changes")]
        [InlineData(Blue + Here, Upwards + Rgb + ToBlack, "changes left from 13 to 30 mm")]
        [InlineData(Blue + Here, Higher + Rgb + ToWhite, "changes left from 13 to 30 mm")]
        [InlineData(Here, "/ShadingType 2 /Extend [true true] /Coords [0 10 0 20.4] " + Rgb + ToWhite, "ends left from 10 to 20 mm")]
        [InlineData(Here, "/ShadingType 2 /Coords [20 0 0 0] " + Rgb + ToWhite, "")] // it fades away
        [InlineData(Blue + Here, Upwards + Rgb + "/Function << /FunctionType 3 /Domain [0 1] /Bounds [0.5] /Encode [0 0 1 1] /Functions [" +
            "<< /FunctionType 2 /Domain [0 1] /C0 [0 0.4 1] /C1 [0 0 0] /N 1 >> << /FunctionType 2 /Domain [0 1] /C0 [0 0.4 1] /C1 [0 0 0] /N 1 >>] >>",
            "changes left from 20 to 30 mm")]
        [InlineData(Blue + Here, Higher + "/ColorSpace /DeviceCMYK /Function << /FunctionType 2 /Domain [0 1] /C0 [1 0.6 0 0] /C1 [0 0 0 0] /N 1 >>",
            "changes left from 13 to 30 mm")]
        [InlineData("/Pink cs 0.5 scn -3 10 40 20 re f " + Here, Upwards + "/ColorSpace /Pink /Function << /FunctionType 2 /Domain [0 1] /C0 [0.5] /C1 [1] /N 1 >>",
            "changes left from 18 to 30 mm")]
        [InlineData(Here, Upwards + "/ColorSpace /Pink /Function << /FunctionType 2 /Domain [0 1] /C0 [1] /C1 [0] /N 1 >>", "ends")]
        [InlineData(Here, Sideways + "/ColorSpace /Pink /Function << /FunctionType 2 /Domain [0 1] /C0 [0.01] /C1 [1] /N 1 >>", "")]
        [InlineData(Blue + Here, Sideways + Rgb, "may change")] // nobody can tell
        [InlineData(Blue + Here, Sideways + Rgb + "/Function << /FunctionType 4 /Domain [0 1] /Range [0 1 0 1 0 1] >>", "may change")]
        [InlineData(Blue + Here, "/ShadingType 3 /Coords [0 20 0 0 20 14] /Extend [false true] " + Rgb + ToBlack, "changes left from 10 to 18 mm; left from 22 to 30 mm")]
        public void The_colours_of_one_are_known(string drawing, string shade, string told)
        {
            Assert.Equal(told, Cut(drawing, shade));
        }

        [Fact]
        public void The_most_ink_of_one_is_found_where_it_is_seen()
        {
            string Told(string field, string shade) => All(Look(Shaded("q " + field + " re W n /Fade sh Q", "<< /ColorSpace /DeviceCMYK " + shade + " >>")), "notes");
            const string most = "as much as 350 % ink in one place, more than most papers take (300): shape at ",
                function = "/Function << /FunctionType 2 /Domain [0 1] /C0 [0 0 0 0] /C1 [1 1 1 0.5] /N 1 >> ";
            Assert.Equal(most + "50,25", Told("10 20 40 10", "/ShadingType 2 /Coords [10 0 50 0] " + function));
            Assert.Equal("", Told("10 20 30 10", "/ShadingType 2 /Coords [10 0 50 0] " + function)); // up to 263 %
            Assert.Equal(most + "30,25", Told("10 20 40 10", "/ShadingType 3 /Coords [30 25 0 30 25 20] /Function << /FunctionType 2 /Domain [0 1] /C0 [1 1 1 0.5] /C1 [0 0 0 0] /N 1 >>"));
            // It lies between two of the places that are looked at.
            const string peak = "/Function << /FunctionType 3 /Domain [0 1] /Bounds [0.49 0.51] /Encode [0 0 0 1 0 0] /Functions [" +
                "<< /FunctionType 2 /Domain [0 1] /C0 [0 0 0 0] /C1 [0 0 0 0] /N 1 >> << /FunctionType 2 /Domain [0 1] /C0 [1 1 1 0.5] /C1 [1 1 1 0.5] /N 1 >> " +
                "<< /FunctionType 2 /Domain [0 1] /C0 [0 0 0 0] /C1 [0 0 0 0] /N 1 >>] >>";
            Assert.Equal(most + "45,25", Told("10 20 70 10", "/ShadingType 2 /Coords [0 0 90 0] " + peak));
            Assert.Equal("", Told("10 20 30 10", "/ShadingType 2 /Coords [0 0 90 0] " + peak));
            Assert.Equal("", Told("10 20 40 10", "/ShadingType 2 /Coords [10 0 50 0]")); // nobody can tell
        }

        // ------------------------------------------------------------ in its own space

        private PdfShade Of(string shade, byte[] table = null)
        {
            var made = new PdfMade();
            made.Add("<< >>");
            var number = made.Add(shade);
            if (table != null) made.Stream("/FunctionType 0 /Domain [0 1 0 1] /Range [0 1 0 1 0 1] /Size [2 2] /BitsPerSample 8", table);
            var file = new PdfFile(Written(made), new Looking());
            return new PdfShade(file, file.Get(new PdfRef(number)), PdfInk.Rgb, new Dictionary<object, PdfFunction>(), new Looking());
        }

        /// <summary>How red it is in each of those places; "-": it is bare there, "?": nobody can tell.</summary>
        private static string Reds(PdfShade shade, params (double x, double y)[] places)
        {
            return string.Join(" ", places.Select(place => !(shade.At(new Spot(place.x, place.y)) is PdfLook look) ? "-" : float.IsNaN(look.R) ? "?" : look.R.ToString("0.0")));
        }

        private const string ToRed = "/Function << /FunctionType 2 /Domain [0 1] /C0 [0 0 0] /C1 [1 0 0] /N 1 >> ";

        [Fact]
        public void One_that_goes_along_a_way_has_the_same_colour_all_across_it()
        {
            var shade = Of("<< /ShadingType 2 /Coords [0 0 10 10] " + ToRed + ">>");
            Assert.Equal("0.0 0.5 0.5 0.5 1.0 0.0 1.0", Reds(shade, (0, 0), (5, 5), (10, 0), (0, 10), (10, 10), (-3, -3), (20, 20)));
            Assert.Equal("0.2 0.6", Reds(Of("<< /ShadingType 2 /Coords [0 0 10 0] /Domain [0.2 0.6] " + ToRed + ">>"), (0, 0), (10, 5)));
            Assert.Equal("? ?", Reds(Of("<< /ShadingType 2 /Coords [0 0 10 0] >>"), (0, 0), (10, 5)));
        }

        [Fact]
        public void Of_the_circles_through_a_place_the_last_is_seen()
        {
            // A cone that opens to the right, and lies open on the left.
            var cone = Of("<< /ShadingType 3 /Coords [0 0 1 10 0 5] /Extend [false true] " + ToRed + ">>");
            Assert.Equal("1.0 1.0 0.5 - - -", Reds(cone, (15, 0), (30, 9), (2, 0), (5, 9), (-2, 0), (-9, 0)));
            // Two as large that lie half on each other: out of what both have, and only there.
            var pair = Of("<< /ShadingType 3 /Coords [0 0 5 4 0 5] " + ToRed + ">>");
            Assert.Equal("- - 1.0 0.5 0.0 -", Reds(pair, (0, 0), (2, 0), (9, 0), (7, 0), (-1, 4.89), (9.1, 0)));
            // One in the other: each place once, and as if it went on.
            var ring = Of("<< /ShadingType 3 /Coords [0 0 2 0 0 10] " + ToRed + ">>");
            Assert.Equal("0.0 0.0 0.5 1.0 1.0", Reds(ring, (0, 0), (2, 0), (0, 6), (10, 0), (0, 30)));
            // The last one is a dot: there is nothing past it.
            Assert.Equal("0.8 - -", Reds(Of("<< /ShadingType 3 /Coords [0 0 4 10 0 0] /Extend [false true] " + ToRed + ">>"), (7, 0), (12, 0), (5, 3)));
        }

        [Fact]
        public void One_by_a_rule_for_each_place_has_a_space_of_its_own()
        {
            var shade = Of("<< /ShadingType 1 /Matrix [10 0 0 20 5 5] /Function 3 0 R >>", new byte[] { 0, 0, 0, 255, 0, 0, 0, 0, 0, 51, 0, 0 });
            Assert.Equal("0.0 1.0 0.0 0.2 0.5 0.3", Reds(shade, (5, 5), (15, 5), (5, 25), (15, 25), (10, 5), (10, 15)));
        }

        // ------------------------------------------------------------ functions

        private string Made(string said, byte[] data, int takes, params double[] of)
        {
            var made = new PdfMade();
            made.Add("<< >>");
            if (data == null) made.Add(said);
            else made.Stream(said, data);
            var function = PdfFunction.Of(new PdfFile(Written(made), new Looking()), new PdfRef(2), takes, new Dictionary<object, PdfFunction>());
            return function == null ? "none" : string.Join(" ", Enumerable.Range(0, of.Length / takes)
                .Select(i => string.Join(",", function.At(of.Skip(i * takes).Take(takes).ToArray()).Select(one => one.ToString("0.##")))));
        }

        [Theory]
        [InlineData("<< /FunctionType 2 /Domain [0 1] /C0 [0 1] /C1 [1 0.5] /N 1 >>", "0,1 0.5,0.75 1,0.5 0,1 1,0.5")]
        [InlineData("<< /FunctionType 2 /Domain [0 1] /C0 [0] /C1 [1] /N 2 >>", "0 0.25 1 0 1")]
        [InlineData("<< /FunctionType 2 /Domain [0 1] >>", "0 0.5 1 0 1")]
        [InlineData("<< /FunctionType 2 /Domain [0.25 0.5] /N 1 >>", "0.25 0.5 0.5 0.25 0.5")]
        [InlineData("<< /FunctionType 2 /Domain [-1 2] /Range [0 0.7] /N 1 >>", "0 0.5 0.7 0 0.7")]
        [InlineData("[<< /FunctionType 2 /Domain [0 1] >> << /FunctionType 2 /Domain [0 1] /C0 [1] /C1 [0] >>]", "0,1 0.5,0.5 1,0 0,1 1,0")]
        // one after another; the second runs back
        [InlineData("<< /FunctionType 3 /Domain [0 1] /Bounds [0.5] /Encode [0 1 1 0] /Functions [<< /FunctionType 2 /Domain [0 1] >> << /FunctionType 2 /Domain [0 1] >>] >>",
            "0 1 0 0 0")]
        [InlineData("<< /FunctionType 3 /Domain [0 1] /Bounds [] /Encode [0 0.5] /Functions [<< /FunctionType 2 /Domain [0 1] >>] >>", "0 0.25 0.5 0 0.5")]
        // what isn't one, or isn't told
        [InlineData("<< /FunctionType 4 /Domain [0 1] /Range [0 1] >>", "none")]
        [InlineData("<< /FunctionType 2 >>", "none")]
        [InlineData("<< /FunctionType 2 /Domain [0 1] /C0 [0 0] /C1 [1] >>", "none")]
        [InlineData("<< /FunctionType 3 /Domain [0 1] /Bounds [0.5] /Encode [0 1] /Functions [<< /FunctionType 2 /Domain [0 1] >> << /FunctionType 2 /Domain [0 1] >>] >>", "none")]
        [InlineData("<< /FunctionType 3 /Domain [0 1] /Bounds [] /Encode [0 1] /Functions [2 0 R] >>", "none")]
        [InlineData("[2 0 R]", "none")]
        [InlineData("[]", "none")]
        [InlineData("(nothing)", "none")]
        public void What_a_function_makes(string said, string made)
        {
            Assert.Equal(made, Made(said, null, 1, 0, 0.5, 1, -3, 3));
        }

        [Fact]
        public void A_function_in_a_table()
        {
            const string one = "/FunctionType 0 /Domain [0 1] ";
            Assert.Equal("0 0.5 1 0.6 0.2", Made(one + "/Range [0 1] /Size [3] /BitsPerSample 8", new byte[] { 0, 255, 51 }, 1, 0, 0.25, 0.5, 0.75, 1));
            Assert.Equal("0,1 0.5,0.5 1,0", Made(one + "/Range [0 1 0 1] /Size [2] /BitsPerSample 8", new byte[] { 0, 255, 255, 0 }, 1, 0, 0.5, 1));
            Assert.Equal("0 1 0", Made(one + "/Range [0 1] /Size [3] /BitsPerSample 1", new byte[] { 0x5f }, 1, 0, 0.5, 1));
            Assert.Equal("0.2 0.6 1", Made(one + "/Range [0 1] /Size [2] /BitsPerSample 4", new byte[] { 0x3f }, 1, 0, 0.5, 1));
            Assert.Equal("1 0.5 0", Made(one + "/Range [0 1] /Size [2] /BitsPerSample 12", new byte[] { 0xff, 0xf0, 0x00 }, 1, 0, 0.5, 1));
            Assert.Equal("1 0.5 0", Made(one + "/Range [0 1] /Size [2] /BitsPerSample 32", new byte[] { 255, 255, 255, 255, 0, 0, 0, 0 }, 1, 0, 0.5, 1));
            Assert.Equal("-1 0 1", Made(one + "/Range [-1 1] /Size [2] /BitsPerSample 8", new byte[] { 0, 255 }, 1, 0, 0.5, 1)); // to the range as a whole
            Assert.Equal("0 0.25 0.5", Made(one + "/Range [0 1] /Decode [0 0.5] /Size [2] /BitsPerSample 8", new byte[] { 0, 255 }, 1, 0, 0.5, 1));
            Assert.Equal("1 0.5 0", Made(one + "/Range [0 1] /Encode [1 0] /Size [2] /BitsPerSample 8", new byte[] { 0, 255 }, 1, 0, 0.5, 1));
            Assert.Equal("1 0.5 0", Made(one + "/Range [0 1] /Size [2] /BitsPerSample 8", new byte[] { 255 }, 1, 0, 0.5, 1)); // what is missing is nothing
            Assert.Equal("0.4 0.4", Made(one + "/Range [0 1] /Size [1] /BitsPerSample 8", new byte[] { 102 }, 1, 0, 1));
            // Of two numbers: the first goes along a row.
            const string two = "/FunctionType 0 /Domain [0 1 0 1] /Range [0 1] /Size [2 2] /BitsPerSample 8";
            Assert.Equal("0 1 0.2 0.4 0.5 0.4", Made(two, new byte[] { 0, 255, 51, 102 }, 2, 0, 0, 1, 0, 0, 1, 1, 1, 0.5, 0, 0.5, 0.5));
            foreach (var lacks in new[] { "/Size [2] /BitsPerSample 8", "/Range [0 1] /BitsPerSample 8", "/Range [0 1] /Size [2]", "/Range [0 1] /Size [2] /BitsPerSample 64" })
                Assert.Equal("none", Made(one + lacks, new byte[] { 0, 255 }, 1));
        }
    }
}
