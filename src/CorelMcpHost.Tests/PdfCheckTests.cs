using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using CorelMcp.Host;
using CorelMcp.Json;
using Xunit;

namespace CorelMcpHost.Tests
{
    /// <summary>A PDF written object by object, as programs write them: with a table of contents, or packed.</summary>
    internal sealed class PdfMade
    {
        private readonly List<byte[]> _objects = new List<byte[]>();
        public string Trailer = "";

        /// <summary>How many objects there are: the number of the last one.</summary>
        public int Count => _objects.Count;

        public int Add(string said)
        {
            _objects.Add(Latin(said));
            return _objects.Count;
        }

        public int Stream(string dict, string data)
        {
            return Stream(dict, Latin(data));
        }

        public int Stream(string dict, byte[] data, int? length = null)
        {
            _objects.Add(Latin("<< " + dict + " /Length " + (length ?? data.Length) + " >>\nstream\n").Concat(data)
                .Concat(Latin("\nendstream")).ToArray());
            return _objects.Count;
        }

        public static byte[] Latin(string said)
        {
            return Encoding.GetEncoding(28591).GetBytes(said);
        }

        /// <summary>
        /// One after another with the table at the end; <paramref name="off"/>: how wrong the table is;
        /// <paramref name="exchanged"/>: two objects it takes for each other.
        /// </summary>
        public byte[] Bytes(int off = 0, (int one, int other)? exchanged = null)
        {
            var whole = new List<byte>(Latin("%PDF-1.4\n%âãÏÓ\n"));
            var places = new List<int>();
            for (var i = 0; i < _objects.Count; i++)
            {
                places.Add(whole.Count);
                whole.AddRange(Latin(i + 1 + " 0 obj\n").Concat(_objects[i]).Concat(Latin("\nendobj\n")));
            }
            var table = whole.Count;
            if (exchanged is var (one, other))
                (places[one - 1], places[other - 1]) = (places[other - 1], places[one - 1]);
            whole.AddRange(Latin("xref\n0 " + (_objects.Count + 1) + "\n0000000000 65535 f \n" +
                string.Concat(places.Select(place => (place + off).ToString("D10") + " 00000 n \n")) + "trailer\n<< /Size " +
                (_objects.Count + 1) + " /Root 1 0 R " + Trailer + " >>\nstartxref\n" + table + "\n%%EOF\n"));
            return whole.ToArray();
        }

        /// <summary>What is no stream packed into one, and the table packed too, each of its rows told from the one above.</summary>
        public byte[] Packed()
        {
            var whole = new List<byte>(Latin("%PDF-1.5\n"));
            var rows = new Dictionary<int, byte[]> { { 0, new byte[] { 0, 0, 0, 0 } } };
            void Row(int number, int kind, int where, int more) => rows[number] = new[] { (byte)kind, (byte)(where >> 8), (byte)where, (byte)more };
            void Put(int number, byte[] said)
            {
                Row(number, 1, whole.Count, 0);
                whole.AddRange(Latin(number + " 0 obj\n").Concat(said).Concat(Latin("\nendobj\n")));
            }
            bool IsStream(byte[] said) => Encoding.GetEncoding(28591).GetString(said).Contains("\nstream\n");
            var inside = Enumerable.Range(1, _objects.Count).Where(number => !IsStream(_objects[number - 1])).ToList();
            foreach (var number in Enumerable.Range(1, _objects.Count).Except(inside)) Put(number, _objects[number - 1]);
            int pack = _objects.Count + 1, table = pack + 1;
            string head = "", body = "";
            foreach (var number in inside)
            {
                head += number + " " + body.Length + " ";
                body += Encoding.GetEncoding(28591).GetString(_objects[number - 1]) + "\n";
                Row(number, 2, pack, inside.IndexOf(number));
            }
            var data = Deflated(Latin(head + body));
            Put(pack, Latin("<< /Type /ObjStm /N " + inside.Count + " /First " + head.Length + " /Filter /FlateDecode /Length " + data.Length +
                            " >>\nstream\n").Concat(data).Concat(Latin("\nendstream")).ToArray());
            var at = whole.Count;
            Row(table, 1, at, 0);
            var above = new byte[4];
            var written = new List<byte>();
            for (var number = 0; number <= table; number++)
            {
                written.Add(2); // up
                for (var i = 0; i < 4; i++) written.Add((byte)(rows[number][i] - above[i]));
                above = rows[number];
            }
            data = Deflated(written.ToArray());
            whole.AddRange(Latin(table + " 0 obj\n<< /Type /XRef /W [1 2 1] /Size " + (table + 1) + " /Root 1 0 R " + Trailer +
                " /Filter /FlateDecode /DecodeParms << /Predictor 12 /Columns 4 >> /Length " + data.Length + " >>\nstream\n").Concat(data)
                .Concat(Latin("\nendstream\nendobj\nstartxref\n" + at + "\n%%EOF\n")));
            return whole.ToArray();
        }

        public static byte[] Deflated(byte[] data)
        {
            using (var whole = new MemoryStream())
            {
                whole.WriteByte(0x78);
                whole.WriteByte(0x9c);
                using (var stream = new DeflateStream(whole, CompressionMode.Compress, true)) stream.Write(data, 0, data.Length);
                return whole.ToArray();
            }
        }
    }

    /// <summary>What a print shop would call about is told, and nothing else is.</summary>
    public sealed class PdfCheckTests : IDisposable
    {
        private readonly string _path = Path.Combine(Path.GetTempPath(), "CorelMcpTests-" + Guid.NewGuid().ToString("N") + ".pdf");

        /// <summary>A card of 90 x 50 mm with 3 mm of bleed, blue out to the bleed's edge.</summary>
        private const string Blue = "1 0.6 0 0 k -3 -3 96 56 re f ";

        public void Dispose()
        {
            File.Delete(_path);
        }

        private static string Points(params double[] mm)
        {
            return string.Join(" ", mm.Select(one => (one * 72 / 25.4).ToString("0.####", CultureInfo.InvariantCulture)));
        }

        /// <summary>
        /// Pages of a card, each drawn in mm from the corner it is cut at, with what they are drawn with beside them.
        /// </summary>
        private static PdfMade Card(string drawing, string resources = "", double bleed = 3, string boxes = null, int pages = 1)
        {
            var made = new PdfMade();
            made.Add("<< /Type /Catalog /Pages 2 0 R >>");
            made.Add("<< /Type /Pages /Count " + pages + " /Kids [" + string.Join(" ", Enumerable.Range(0, pages).Select(i => 4 + i + " 0 R")) +
                     "] /MediaBox [0 0 " + Points(90 + 2 * bleed, 50 + 2 * bleed) + "] /Resources << " + resources + " >> >>");
            var scale = Points(1);
            made.Stream("", "q " + scale + " 0 0 " + scale + " " + Points(bleed, bleed) + " cm " + drawing + " Q");
            for (var i = 0; i < pages; i++)
                made.Add("<< /Type /Page /Parent 2 0 R /Contents 3 0 R " + (boxes ??
                    "/TrimBox [" + Points(bleed, bleed, 90 + bleed, 50 + bleed) + "] /BleedBox [0 0 " + Points(90 + 2 * bleed, 50 + 2 * bleed) + "]") +
                    " >>");
            return made;
        }

        private JsonObject Look(byte[] bytes, PdfPlan plan = null)
        {
            File.WriteAllBytes(_path, bytes);
            return PdfCheck.Of(_path, plan ?? new PdfPlan());
        }

        private JsonObject Look(PdfMade made, PdfPlan plan = null)
        {
            return Look(made.Bytes(), plan);
        }

        private static string All(JsonObject said, string key = "problems")
        {
            return said[key] == null ? "" : string.Join(" | ", ((JsonArray)said[key]).Select(one => one.AsString()));
        }

        private static string Inks(JsonObject said)
        {
            var inks = (JsonObject)said["colors"];
            return string.Join(", ", inks.Keys.Select(key => key + " " + inks[key].Value<int>()));
        }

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
        }

        [Theory]
        [InlineData("/CropBox")]
        [InlineData("/ArtBox")]
        [InlineData("/CropBox [0 0 200 100] /TrimBox")]
        public void A_page_is_as_large_as_the_box_it_is_cut_to_whatever_corner_that_begins_at(string box)
        {
            foreach (var mm in new[] { new double[] { 3, 3, 93, 53 }, new double[] { 93, 53, 3, 3 }, new double[] { 3, 53, 93, 3 } })
                Assert.Equal("90 x 50", Look(Card(Blue, boxes: box + " [" + Points(mm) + "]"))["sizeMm"].AsString());
        }

        [Fact]
        public void A_bleed_that_is_not_the_one_asked_for_is_told()
        {
            Assert.Equal("its bleed is 1 mm, not 3", // where there is least of it
                All(Look(Card(Blue, boxes: "/TrimBox [" + Points(3, 3, 93, 53) + "] /BleedBox [" + Points(2, 0, 96, 56) + "]"),
                    new PdfPlan { Bleed = 3 })));
            Assert.Equal("it has no bleed: asked for 3 mm", All(Look(Card(Blue, bleed: 0), new PdfPlan { Bleed = 3 })));
            Assert.Equal("its bleed is 2 mm, not 3", All(Look(Card(Blue, bleed: 2), new PdfPlan { Bleed = 3 })));
            Assert.Equal("its bleed is 3 mm, not 0", All(Look(Card(Blue), new PdfPlan { Bleed = 0 })));
            Assert.Equal("", All(Look(Card(Blue, bleed: 0), new PdfPlan { Bleed = 0 })));
        }

        [Fact]
        public void Room_for_marks_round_a_page_is_no_bleed()
        {
            // The frame for the marks alone, and a background that ends where the page does, as it was drawn.
            var said = Look(Card("1 0 0 0 k 0 0 90 50 re f", boxes: "/TrimBox [" + Points(3, 3, 93, 53) + "]"));
            Assert.Null(said["bleedMm"]);
            Assert.True(said["clean"].Value<bool>());
        }

        [Fact]
        public void A_page_with_its_bleed_that_does_not_say_where_it_is_cut_is_taken_as_planned()
        {
            var card = Card(Blue, boxes: "");
            Assert.Equal("96 x 56", Look(card)["sizeMm"].AsString());
            var said = Look(card, new PdfPlan { Size = (50, 90), Bleed = 3 });
            Assert.Equal(("90 x 50", 3.0, ""), (said["sizeMm"].AsString(), said["bleedMm"].Value<double>(), All(said)));
            Assert.Contains("doesn't say where it is cut", All(said, "notes"));
            Assert.Equal("it measures 96 x 56 mm, not 80 x 50 | it has no bleed: asked for 3 mm",
                All(Look(card, new PdfPlan { Size = (80, 50), Bleed = 3 })));
        }

        // ------------------------------------------------------------ the cut line

        [Theory]
        [InlineData("0 0 90 50 re f", "left from 0 to 50 mm; right from 0 to 50 mm; bottom from 0 to 90 mm; top from 0 to 90 mm")]
        [InlineData("-3 -3 96 53 re f", "top from 0 to 90 mm")]
        [InlineData("-0.3 10 20 20 re f", "left from 10 to 30 mm")]
        [InlineData("0 0 90 50 re f -3 -3 96 20 re f", "left from 17 to 50 mm; right from 17 to 50 mm; top from 0 to 90 mm")]
        [InlineData("q 0 0 90 50 re W n -3 -3 96 56 re f Q", "left from 0 to 50 mm; right from 0 to 50 mm; bottom from 0 to 90 mm; top from 0 to 90 mm")]
        [InlineData("0 10 20 10 re f 0.02 20.01 20 10 re f", "left from 10 to 30 mm")] // side by side, as well as rounded numbers have it
        public void What_ends_at_the_cut_line_is_told_with_where(string drawing, string where)
        {
            var said = Look(Card("1 0 0 0 k " + drawing));
            Assert.False(said["clean"].Value<bool>());
            Assert.Equal("what reaches the cut line ends there, and a cut a hair off leaves a white edge: draw it on into the bleed: " +
                         where, All(said));
        }

        [Fact]
        public void What_covers_the_bleed_covers_for_all_that_ends_under_it()
        {
            Assert.Equal("", All(Look(Card(Blue + "0 0 0 1 k 0 0 90 50 re f 20 0 10 50 re f"))));
            Assert.Equal("", All(Look(Card("1 0 0 0 k 10 10 20 20 re f")))); // nothing reaches it
            Assert.Equal("", All(Look(Card("0 0 0 0 k 0 0 90 50 re f")))); // white on white
        }

        [Fact]
        public void What_goes_only_some_way_into_the_bleed_is_noted()
        {
            var said = Look(Card("1 0 0 0 k -1 10 20 20 re f"));
            Assert.Equal("", All(said));
            Assert.Equal("some of it goes past the cut line, but not to the bleed's edge: 1 mm left from 10 to 30 mm", All(said, "notes"));
            // What goes farthest is what a cut that is off meets, whatever ends before it.
            said = Look(Card("1 0 0 0 k -2 10 20 20 re f 0 15 10 5 re f"));
            Assert.Equal("", All(said));
            Assert.EndsWith(": 2 mm left from 10 to 30 mm", All(said, "notes"));
        }

        [Theory]
        [InlineData("0 0 0 1 k 40 1 10 6 re f", "1 mm from the bottom edge, shape of 10 x 6 mm at 45,4")]
        [InlineData("0 0 0 0 k 40 1.5 10 5 re f", "1.5 mm from the bottom edge, shape of 10 x 5 mm at 45,4")] // white on the blue
        [InlineData("0 0 0 1 K 1 w 88 20 m 88 30 l S", "1.5 mm from the right edge, line at 88,25")]
        public void What_matters_near_the_cut_line_is_noted(string drawing, string where)
        {
            Assert.Equal("nearest to the cut line inside it: " + where, All(Look(Card(Blue + drawing), new PdfPlan { Bleed = 3 }), "notes"));
        }

        [Fact]
        public void White_on_bare_paper_is_nothing_that_could_be_cut_into()
        {
            Assert.Equal(20, Look(Card("1 0 0 0 k 20 20 10 10 re f 0 0 0 0 k 40 1.5 10 5 re f"))["nearestToCutMm"].Value<double>());
        }

        [Fact]
        public void Marks_beside_the_page_are_told_and_not_judged()
        {
            var said = Look(Card(Blue + "/All cs 1 scn /All CS 1 SCN 0.05 w -2.5 0 m -0.5 0 l S 0 -2.5 m 0 -0.5 l S " +
                                 "0 0 0 1 K -2.5 25 m -0.5 25 l S 90.5 25 m 92.5 25 l S 45 -2.5 m 45 -0.5 l S 45 50.5 m 45 52.5 l S",
                "/ColorSpace << /All [/Separation /All /DeviceCMYK 9 0 R] >>"));
            Assert.True(said["cropMarks"].Value<bool>());
            Assert.Equal(("cmyk 1", ""), (Inks(said), All(said)));
            Assert.Null(said["thinnestLineMm"]);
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
        [InlineData("rgb", "gray 1, cmyk 1")]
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

        [Fact]
        public void Too_much_ink_is_noted_white_that_prints_nothing_and_the_colour_of_marks_are_problems()
        {
            Assert.Equal("as much as 340 % ink in one place, more than most papers take (300): shape of 20 x 20 mm at 40,30",
                All(Look(Card("1 1 0.4 1 k 30 20 20 20 re f")), "notes"));
            var over = "/ExtGState << /Over << /OP true /OPM 1 >> /Not << /op false >> >>";
            Assert.Equal("white set to overprint, which prints nothing: shape of 6 x 6 mm at 13,13",
                All(Look(Card(Blue + "/Over gs 0 0 0 0 k 10 10 6 6 re f /Not gs 20 10 5 5 re f", over))));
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

        // ------------------------------------------------------------ letters

        private const string Fonts = "/Font << /In << /Type /Font /Subtype /TrueType /BaseFont /ABCDEF+Sylfaen /FirstChar 64 /Widths [2000 600 1200] " +
            "/FontDescriptor << /CapHeight 700 /Descent -200 /FontFile2 5 0 R >> >> /Out << /Type /Font /Subtype /Type1 /BaseFont /Helvetica >> " +
            "/Wide << /Type /Font /Subtype /Type0 /BaseFont /GHEAGrapalat /DescendantFonts [<< /W [1 [250 750] 5 7 2000] /DW 1000 " +
            "/FontDescriptor << /FontFile3 5 0 R >> >>] >> /Hand << /Type /Font /Subtype /Type3 /Name /Drawn /FontMatrix [0.01 0 0 0.01 0 0] " +
            "/FirstChar 65 /Widths [50] >> >>";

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
        [InlineData("/In 5 Tf 1 Tc 80 10 Td (AA) Tj", 2)]
        [InlineData("/In 5 Tf 2 Tw 78 10 Td (A A) Tj", 1.5)] // the blank is 2.5 wide and 2 more
        [InlineData("/In 5 Tf 0 2 -2 0 85 10 Tm (AA) Tj", 3)] // upright, twice as large: 2 mm of its foot past where it stands
        [InlineData("/Wide 5 Tf 80 10 Td <000100020003> Tj", 0)] // 1.25 + 3.75 + 5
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
            var said = Look(Written(Blue + "0 0 0 1 k BT " + text + " ET"));
            if (left == 0) Assert.Contains("right from 9 to 14 mm", All(Look(Written("0 0 0 1 k BT " + text + " ET"))));
            else Assert.Equal(left, said["nearestToCutMm"].Value<double>(), 1);
        }

        // ------------------------------------------------------------ pictures and lines

        private static PdfMade Pictured(string drawing, string picture, string plan = "")
        {
            var made = Card(Blue + drawing, "/XObject << /Photo 5 0 R /Form 6 0 R >> " + plan);
            made.Stream("/Type /XObject /Subtype /Image " + picture, "dots");
            made.Stream("/Type /XObject /Subtype /Form /Matrix [2 0 0 2 5 5] /BBox [0 0 10 10] /Resources << /XObject << /Own 5 0 R >> >>",
                "q 10 0 0 10 0 0 cm /Own Do Q 1 0 0 rg 8 8 100 100 re f");
            return made;
        }

        [Fact]
        public void A_picture_has_the_dots_it_has_at_its_printed_size()
        {
            const string photo = "/Width 600 /Height 400 /BitsPerComponent 8 /ColorSpace /DeviceCMYK /Filter /DCTDecode";
            var said = Look(Pictured("q 50.8 0 0 25.4 10 10 cm /Photo Do Q", photo), new PdfPlan { Dpi = 300 });
            Assert.Equal((1, 300.0, ""), (said["pictures"].Value<int>(), said["lowestDpi"].Value<double>(), All(said)));
            // Turned by a quarter and pulled long: what counts is where it is coarsest.
            said = Look(Pictured("q 0 50.8 -25.4 0 50 -3 cm /Photo Do Q", photo.Replace("400", "200")), new PdfPlan { Dpi = 300 });
            Assert.Equal("pictures of less than 300 dots an inch as large as they are printed: 200, picture of 25 x 51 mm at 37,24", All(said));
            Assert.Equal("the coarsest picture has 60 dots an inch as large as it is printed: picture of 83 x 45 mm at 50,29",
                All(Look(Pictured("q 254 0 0 127 10 8 cm /Photo Do Q", photo)), "notes"));
            said = Look(Pictured("q 50.8 0 0 25.4 10 25 cm /Photo Do Q q 25.4 0 0 12.7 10 10 cm /Photo Do Q q 25.4 0 0 25.4 40 10 cm /Photo Do Q",
                photo), new PdfPlan { Dpi = 800 });
            Assert.StartsWith("pictures of less than 800 dots an inch as large as they are printed: 300, picture of 51 x 25 mm at 35,37; 400, ",
                All(said)); // the coarsest first; the one of 600 last
            said = Look(Pictured("q 40 20 0.5 20 re W n 254 0 0 127 10 8 cm /Photo Do Q", photo)); // a crumb of it
            Assert.Equal(1, said["pictures"].Value<int>());
            Assert.Null(said["lowestDpi"]);
        }

        [Fact]
        public void A_picture_with_a_mask_of_its_own_is_transparent()
        {
            const string photo = "/Width 600 /Height 400 /ColorSpace /DeviceCMYK";
            var plan = new PdfPlan { Standard = "x1a" };
            Assert.Contains("something in it is transparent", All(Look(Pictured("q 50 0 0 25 10 10 cm /Photo Do Q", photo + " /SMask 6 0 R"), plan)));
            Assert.DoesNotContain("transparent", All(Look(Pictured("q 50 0 0 25 10 10 cm /Photo Do Q", photo), plan)));
        }

        [Theory]
        [InlineData("/Width 1 /Height 1 /ColorSpace /DeviceGray")]
        [InlineData("/Width 0 /Height 0 /ColorSpace /DeviceGray")]
        public void A_picture_of_one_dot_is_not_coarse(string picture)
        {
            Assert.Null(Look(Pictured("q 50 0 0 25 10 10 cm /Photo Do Q", picture))["lowestDpi"]);
        }

        [Fact]
        public void A_picture_in_a_drawing_in_the_drawing_is_measured_where_it_ends_up()
        {
            // 10 mm twice as large; the frame of the inner one leaves 2 of the red square's 100
            var said = Look(Pictured("/Form Do", "/Width 100 /Height 100 /ColorSpace [/Indexed [/ICCBased << /N 3 >>] 1 (ab)]"));
            Assert.Equal((127.0, "rgb 2, cmyk 1"), (said["lowestDpi"].Value<double>(), Inks(said)));
            Assert.Contains("rgb shape of 4.0 x 4.0 mm at 23,23".Replace(".0", ""),
                All(Look(Pictured("/Form Do", "/Width 100 /Height 100 /ColorSpace /DeviceCMYK"), new PdfPlan { Colors = "cmyk" })));
        }

        [Fact]
        public void A_stencil_is_in_the_colour_it_is_pressed_in_and_a_small_picture_among_the_strokes_counts()
        {
            Assert.Equal("cmyk 1, rgb 1", Inks(Look(Pictured("1 0 0 rg q 10 0 0 10 10 10 cm /Photo Do Q", "/Width 99 /Height 99 /ImageMask true"))));
            var said = Look(Card("q 25.4 0 0 25.4 10 10 cm BI /W 72 /H 72 /CS /RGB /BPC 8 ID EI\u0001 \u0090 EI Q 0 1 0 0 k 50 10 5 5 re f"));
            Assert.Equal(("rgb 1, cmyk 1", 72.0), (Inks(said), said["lowestDpi"].Value<double>()));
            said = Look(Card("q 25.4 0 0 25.4 10 10 cm BI /W 72 /H 72 /CS /RGB /BPC 8 ID ab EI \u0090\u0091zz EI Q 0 1 0 0 k 50 10 5 5 re f"));
            Assert.Equal(("rgb 1, cmyk 1", ""), (Inks(said), All(said))); // an EI among its dots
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
            Assert.Null(Look(Card("/Pink CS 1 SCN 0.01 w 10 10 m 20 10 l S", Spaces))["thinnestLineMm"]); // a plotter's line
            var set = Look(Card("0 0 0 1 K /Thick gs 10 10 m 20 10 l S", "/ExtGState << /Thick << /LW 0.7 >> >>"));
            Assert.Equal(0.7, set["thinnestLineMm"].Value<double>());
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
            var made = Card(Blue);
            made.Trailer = "/Info << /GTS_PDFXVersion (PDF/X-1:2001) /GTS_PDFXConformance (PDF/X-1a:2001) >>";
            Assert.Equal("PDF/X-1a:2001", Look(made, new PdfPlan { Standard = "x1a" })["standard"].AsString());
            Assert.Equal("it isn't PDF/X-4: it says PDF/X-1a:2001", All(Look(made, new PdfPlan { Standard = "x4" })));
            Assert.Equal("it isn't PDF/X-3: it says nothing of a standard", All(Look(Card(Blue), new PdfPlan { Standard = "x3" })));

            made = new PdfMade();
            made.Add("<< /Type /Catalog /Pages 2 0 R /Metadata 4 0 R >>");
            made.Add("<< /Kids [3 0 R] >>");
            made.Add("<< /MediaBox [0 0 100 100] /Contents 5 0 R /Resources << /ExtGState << /Half << /ca 0.5 >> >> >> >>");
            made.Stream("/Type /Metadata", "<rdf><pdfxid:GTS_PDFXVersion>PDF/X-4</pdfxid:GTS_PDFXVersion></rdf>");
            made.Stream("", "/Half gs 0 0 0 1 k 10 10 20 20 re f");
            Assert.Equal(("PDF/X-4", ""), (Look(made)["standard"].AsString(), All(Look(made, new PdfPlan { Standard = "x4" }))));
            Assert.Contains("something in it is transparent, which PDF/X-1a has no room for", All(Look(made, new PdfPlan { Standard = "x1a" })));
        }

        [Fact]
        public void An_empty_page_is_told()
        {
            Assert.Equal("nothing is drawn on it", All(Look(Card("0 0 0 0 k 0 0 0 0 re n"))));
            Assert.Equal("nothing is drawn on page 1, on page 2", All(Look(Card("", pages: 2))));
        }

        [Theory]
        [InlineData("/Gone Do", "a picture that isn't in the file (1)")]
        [InlineData("BT /Gone 5 Tf (A) Tj ET", "a font that isn't in the file (1)")]
        [InlineData("/Gone cs 1 scn 50 10 5 5 re f", "a colour space that isn't in the file (1)")]
        [InlineData("50 10 5 5 re fill 1 2 wx", "words no program knows (2)")]
        public void A_broken_file_is_told(string drawing, string what)
        {
            Assert.Equal("it is broken, and what a program shows of it differs from one to the next: " + what +
                         ". Export it anew, with other settings if it comes out so again", All(Look(Card(Blue + drawing))));
        }

        [Fact]
        public void A_part_of_a_page_that_is_missing_is_told()
        {
            var said = Look(Card(Blue, boxes: "/Contents [3 0 R 99 0 R]"));
            Assert.Equal("cmyk 1", Inks(said));
            Assert.Contains(": a drawing that isn't in the file (1). Export", All(said));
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
        }

        // ------------------------------------------------------------ however it is packed

        [Fact]
        public void Packed_it_says_the_same()
        {
            var made = Card(Blue + "0 0 0 1 K 0.25 w 10 10 m 80 10 l S", pages: 3);
            Assert.Equal(Look(made).ToString(), Look(made.Packed()).ToString());
        }

        [Theory]
        [InlineData(7)] // every place in its table is beside the object
        [InlineData(100000)]
        public void A_wrong_table_of_contents_is_done_without(int off)
        {
            var made = Card(Blue, pages: 2);
            Assert.Equal(Look(made).ToString(), Look(made.Bytes(off)).ToString());
        }

        [Fact]
        public void Another_object_than_the_one_looked_for_is_not_taken_for_it()
        {
            var made = Card("/Sign Do /Sign Do", "/XObject << /Sign 5 0 R >>");
            made.Stream("/Subtype /Form", "1 0 0 rg 10 10 5 5 re f");
            Assert.Equal("rgb 2", Inks(Look(made.Bytes(exchanged: (3, 5)))));
        }

        [Fact]
        public void One_cut_off_before_its_table_is_read_as_far_as_it_goes()
        {
            foreach (var bytes in new[] { Card(Blue).Bytes(), Card(Blue).Packed() })
            {
                var text = Encoding.GetEncoding(28591).GetString(bytes);
                Assert.Equal("90 x 50", Look(bytes.Take(text.LastIndexOf("startxref", StringComparison.Ordinal)).ToArray())["sizeMm"].AsString());
            }
        }

        [Fact]
        public void What_was_changed_later_holds()
        {
            var first = Card(Blue).Bytes();
            var text = Encoding.GetEncoding(28591).GetString(first);
            var table = text.LastIndexOf("startxref", StringComparison.Ordinal);
            var before = text.Substring(table + 10).Split('\n')[0];
            const string page = "4 0 obj\n<< /Type /Page /Parent 2 0 R /Contents 3 0 R /TrimBox [0 0 72 72] >>\nendobj\n";
            const string left = "3 0 obj\n<< /Length 0 >>\nstream\n\nendstream\nendobj\n"; // no table has it: it was given up
            var more = page + left + "xref\n4 1\n" + first.Length.ToString("D10") + " 00000 n \ntrailer\n<< /Size 5 /Root 1 0 R /Prev " + before +
                       " >>\nstartxref\n" + (first.Length + page.Length + left.Length) + "\n%%EOF\n";
            var said = Look(first.Concat(PdfMade.Latin(more)).ToArray());
            Assert.Equal(("25.4 x 25.4", "cmyk 1"), (said["sizeMm"].AsString(), Inks(said)));
        }

        /// <summary>Fifty things in two colours: more than a table of nine bits holds, in rows of every kind.</summary>
        private static readonly string Fifty = string.Concat(Enumerable.Range(0, 50).Select(i =>
            (i % 2 == 0 ? "0.1 0.22 0 0." + i + " k " : "0.33 1 0.5 rg ") + (5 + i) + " " + (89 - i * 7 % 66) + ".25 9 8.5 re f "));

        /// <summary>A page of 100 x 100 points with a drawing that is packed so.</summary>
        private static PdfMade Drawn(string how, byte[] data, int? length = null)
        {
            var made = new PdfMade();
            made.Add("<< /Pages 2 0 R >>");
            made.Add("<< /Kids [3 0 R] >>");
            made.Add("<< /MediaBox [0 0 100 100] /Contents [4 0 R] >>");
            made.Stream(how, data, length);
            return made;
        }

        public static IEnumerable<object[]> Packings()
        {
            var drawing = PdfMade.Latin(Fifty);
            byte[] Text(string said) => PdfMade.Latin(said);
            object[] So(string filter, byte[] data) => new object[] { "/Filter " + filter, data };
            yield return So("/FlateDecode", PdfMade.Deflated(drawing));
            yield return So("[/ASCIIHexDecode /FlateDecode]", Text(string.Concat(PdfMade.Deflated(drawing).Select(one => one.ToString("x2"))) + ">"));
            yield return So("/ASCIIHexDecode", Text(string.Concat(drawing.Select(one => one.ToString("X2"))) + ">"));
            yield return So("/ASCII85Decode", Text(Eighty(drawing) + "~>"));
            yield return So("/LZWDecode", Lzw(drawing, true));
            yield return So("/LZWDecode /DecodeParms << /EarlyChange 0 >>", Lzw(drawing, false));
            yield return So("/RunLengthDecode", Runs(drawing));
            // Two noughts drawn as they are, which is four in a row: a letter of its own stands for these.
            yield return So("[/ASCII85Decode /RunLengthDecode]", Text(Eighty(new byte[4].Concat(Runs(drawing)).ToArray()) + "~>"));
            yield return So("/FlateDecode /DecodeParms << /Predictor 15 /Columns 7 >>", PdfMade.Deflated(Rows(drawing, 7, 1)));
            yield return So("/FlateDecode /DecodeParms << /Predictor 15 /Columns 5 /Colors 3 >>", PdfMade.Deflated(Rows(drawing, 15, 3)));
            yield return So("/LZWDecode /DecodeParms << /Predictor 2 /Columns 8 /Colors 4 >>", Lzw(Differences(drawing, 32, 4), true));
        }

        [Theory]
        [MemberData(nameof(Packings))]
        public void Whatever_a_page_is_packed_with_it_is_read(string how, byte[] data)
        {
            var said = Look(Drawn(how, data));
            Assert.Equal(("cmyk 25, rgb 25", ""), (Inks(said), All(said)));
            Assert.Equal(Look(Drawn("", PdfMade.Latin(Fifty))).ToString(), said.ToString());
        }

        [Theory]
        [InlineData(9999)]
        [InlineData(20)]
        [InlineData(0)]
        public void A_length_that_is_wrong_is_not_believed(int length)
        {
            Assert.Equal("cmyk 25, rgb 25", Inks(Look(Drawn("", PdfMade.Latin(Fifty), length))));
        }

        [Fact]
        public void A_drawing_that_breaks_off_is_read_as_far_as_it_goes_and_told()
        {
            // The shape stands at its beginning; what comes after it unpacks to more than is unpacked at once.
            var drawing = PdfMade.Latin("1 0 0 0 k 10 10 20 20 re f " + string.Concat(Enumerable.Range(0, 9000).Select(i => i + " 0 m ")));
            byte[] flate = PdfMade.Deflated(drawing), lzw = Lzw(drawing, true), wrong = Enumerable.Repeat((byte)0xff, 200).ToArray();
            var asItIs = new byte[] { 0x78, 0x01, 0, 100, 0, 155, 255 }.Concat(drawing.Take(100)); // a hundred bytes, not packed at all
            foreach (var (filter, data) in new[]
                     {
                         ("/FlateDecode", flate.Take(9000).ToArray()), ("/FlateDecode", flate.Take(9000).Concat(wrong).ToArray()),
                         ("/FlateDecode", flate.Take(600).Concat(wrong).ToArray()), ("/FlateDecode", asItIs.Concat(wrong).ToArray()),
                         ("/LZWDecode", lzw.Take(600).Concat(wrong).ToArray())
                     })
            {
                var said = Look(Drawn("/Filter " + filter, data));
                Assert.Equal("cmyk 1", Inks(said));
                Assert.Contains("a part that breaks off (1)", All(said));
            }
            Assert.Equal("", All(Look(Drawn("/Filter /FlateDecode", flate))));
            Assert.Contains("a part that breaks off (1)", // rows of nothing
                All(Look(Drawn("/Filter /FlateDecode /DecodeParms << /Predictor 12 /Columns 0 >>", flate))));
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
            Assert.StartsWith("it ", failed.Message);
        }

        [Fact]
        public void Nothing_in_a_file_holds_the_server_up_or_ends_it()
        {
            var watch = Stopwatch.StartNew();
            string Deep(string open, int times) => string.Concat(Enumerable.Repeat(open, times));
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

            // Lengths that are each in the next object, pages in pages, a font that says its widths over and over.
            made = Card(Blue);
            for (var i = 0; i < 30000; i++) made.Add("<< /Length " + (made.Count + 2) + " 0 R >>\nstream\nendstream");
            Assert.Equal("", All(Look(made, new PdfPlan())));
            Assert.Equal("", All(Look(Card(Blue, "/Font << /F << /Subtype /Type0 /DescendantFonts [<< /W [" + Deep("0 65535 9 ", 9000) + "] >>] >> >>"))));
            made = Card(Blue + "BT /F 5 Tf (AA) Tj ET", "/Font << /F 5 0 R >>");
            made.Add("<< /Subtype /Type0 /DescendantFonts [<< /FontDescriptor << /FontFile2 3 0 R >> /W [" + Deep("0 65535 9 ", 90000) + "] >>] >>");
            Assert.Equal("", All(Look(made)));
            made = new PdfMade();
            made.Add("<< /Pages 2 0 R >>");
            for (var i = 0; i < 20000; i++) made.Add("<< /Kids [" + (i + 3) + " 0 R] >>");
            made.Add("<< /MediaBox [0 0 9 9] >>");
            Assert.Throws<InvalidDataException>(() => Look(made));

            // A hundred thousand things that all reach the cut line, and end there.
            Assert.Equal(1, Look(Card("1 0 0 0 k " + Deep("0 0 45 50 re f 1 1 89 1 re f ", 100000)))["problems"].Count);

            // Little that unpacks to much, again and again.
            made = Card("", boxes: "/Contents [" + Deep("5 0 R ", 1000) + "]");
            made.Stream("/Filter /FlateDecode", PdfMade.Deflated(new byte[4 << 20]));
            Assert.Throws<InvalidDataException>(() => Look(made));
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(40), "it took " + watch.Elapsed);
        }

        private static string Eighty(byte[] data)
        {
            var said = "";
            for (var i = 0; i < data.Length; i += 4)
            {
                var part = data.Skip(i).Take(4).ToArray();
                var value = part.Concat(new byte[4]).Take(4).Aggregate(0u, (sum, one) => sum << 8 | one);
                if (value == 0 && part.Length == 4)
                {
                    said += "z";
                    continue;
                }
                var five = "";
                for (var j = 0; j < 5; j++, value /= 85) five = (char)('!' + value % 85) + five;
                said += five.Substring(0, part.Length + 1);
            }
            return said;
        }

        /// <summary>Every byte that comes again said as a repeat of it, any other by itself.</summary>
        private static byte[] Runs(byte[] data)
        {
            var said = new List<byte>();
            for (int i = 0, many; i < data.Length; i += many)
            {
                many = data.Skip(i).Take(128).TakeWhile(one => one == data[i]).Count();
                said.Add((byte)(many == 1 ? 0 : 257 - many));
                said.Add(data[i]);
            }
            said.Add(128);
            return said.ToArray();
        }

        /// <summary>
        /// As the standard has it: a string that has come before by its code, codes of nine bits at first and of one more
        /// each time the table outgrows them, one code sooner when it is early.
        /// </summary>
        private static byte[] Lzw(byte[] data, bool early)
        {
            var said = new List<byte>();
            var table = new Dictionary<string, int>();
            int bits = 9, held = 0, count = 0;
            void Code(int code)
            {
                held = held << bits | code;
                for (count += bits; count >= 8; count -= 8) said.Add((byte)(held >> (count - 8)));
                held &= (1 << count) - 1;
            }
            void Clear()
            {
                Code(256);
                table.Clear();
                for (var i = 0; i < 256; i++) table[((char)i).ToString()] = i;
                bits = 9;
            }
            Clear();
            var here = "";
            foreach (var one in data)
            {
                var longer = here + (char)one;
                if (table.ContainsKey(longer))
                {
                    here = longer;
                    continue;
                }
                Code(table[here]);
                here = ((char)one).ToString();
                var next = table.Count + 2; // 256 and 257 have a meaning of their own
                if (next == 4094)
                {
                    Clear();
                    continue;
                }
                table[longer] = next;
                if (next + (early ? 1 : 0) == 1 << bits) bits++;
            }
            if (here.Length > 0) Code(table[here]);
            Code(257);
            if (count > 0) said.Add((byte)(held << (8 - count)));
            return said.ToArray();
        }

        /// <summary>Rows of PNG's five kinds by turns, each byte told from those before it as its row's kind has it.</summary>
        private static byte[] Rows(byte[] data, int row, int dot)
        {
            var said = new List<byte>();
            data = data.Concat(Enumerable.Repeat((byte)' ', (row - data.Length % row) % row)).ToArray();
            for (var i = 0; i < data.Length; i++)
            {
                int line = i / row, kind = line % 5, at = i % row;
                if (at == 0) said.Add((byte)kind);
                int left = at >= dot ? data[i - dot] : 0, above = line > 0 ? data[i - row] : 0, corner = at >= dot && line > 0 ? data[i - row - dot] : 0;
                var guess = left + above - corner;
                var nearest = new[] { left, above, corner }.OrderBy(one => Math.Abs(guess - one)).First(); // the first of equals
                said.Add((byte)(data[i] - new[] { 0, left, above, (left + above) / 2, nearest }[kind]));
            }
            return said.ToArray();
        }

        /// <summary>Each byte of a row told from the one a dot before it.</summary>
        private static byte[] Differences(byte[] data, int row, int dot)
        {
            return data.Select((one, i) => (byte)(i % row >= dot ? one - data[i - dot] : one)).ToArray();
        }
    }
}
