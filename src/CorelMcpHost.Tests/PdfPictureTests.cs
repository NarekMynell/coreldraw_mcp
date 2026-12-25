using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using CorelMcp.Host;
using CorelMcp.Json;
using Xunit;

namespace CorelMcpHost.Tests
{
    /// <summary>How sharp pictures are, what they look like, and whether all of them is there.</summary>
    public sealed class PdfPictureTests : PdfTests
    {
        /// <summary>64 by 32 dots, the left half red, the right one white with a blue square: as it is written most often.</summary>
        private const string Photo = "/9j/4AAQSkZJRgABAQAAAQABAAD/2wBDAA0JCgsKCA0LCgsODg0PEyAVExISEyccHhcgLikxMC4pLSwzOko+MzZGNywtQFdBRkxOUlNSMj5aYV" +
            "pQYEpRUk//2wBDAQ4ODhMREyYVFSZPNS01T09PT09PT09PT09PT09PT09PT09PT09PT09PT09PT09PT09PT09PT09PT09PT09PT0//wAARCAAg" +
            "AEADAREAAhEBAxEB/8QAFwABAQEBAAAAAAAAAAAAAAAAAAcIBv/EABQQAQAAAAAAAAAAAAAAAAAAAAD/xAAXAQEBAQEAAAAAAAAAAAAAAAAABw" +
            "UE/8QAFBEBAAAAAAAAAAAAAAAAAAAAAP/aAAwDAQACEQMRAD8A59jKSAAAtzZTYAABEWMpIAAC3NlNgAAERYykgAALc2U2AAARFjKSAAAtzZTZ" +
            "nRSXG0WmzsAf/9k=";

        /// <summary>The same written in steps, each of which sharpens it, two of its three parts at half the size.</summary>
        private const string InSteps = "/9j/4AAQSkZJRgABAQAAAQABAAD/2wBDAA0JCgsKCA0LCgsODg0PEyAVExISEyccHhcgLikxMC4pLSwzOko+MzZGNywtQFdBRkxOUlNSMj5aYV" +
            "pQYEpRUk//2wBDAQ4ODhMREyYVFSZPNS01T09PT09PT09PT09PT09PT09PT09PT09PT09PT09PT09PT09PT09PT09PT09PT09PT0//wgARCAAg" +
            "AEADASIAAhEBAxEB/8QAFwABAQEBAAAAAAAAAAAAAAAAAAYHBf/EABgBAAMBAQAAAAAAAAAAAAAAAAAEBgIF/9oADAMBAAIQAxAAAAHnhKkALc" +
            "OzYBEBKkALcznrTOjBbX//xAAUEAEAAAAAAAAAAAAAAAAAAABQ/9oACAEBAAEFAgP/xAAXEQEAAwAAAAAAAAAAAAAAAAABEBEg/9oACAEDAQE/" +
            "AdLUf//EABkRAAEFAAAAAAAAAAAAAAAAAAQQERMgIf/aAAgBAgEBPwGw48z6n//EABQQAQAAAAAAAAAAAAAAAAAAAFD/2gAIAQEABj8CA//EAB" +
            "QQAQAAAAAAAAAAAAAAAAAAAFD/2gAIAQEAAT8hA//aAAwDAQACAAMAAAAQDDAADDFA/8QAFBEBAAAAAAAAAAAAAAAAAAAAMP/aAAgBAwEBPxAN" +
            "/8QAGxEAAQQDAAAAAAAAAAAAAAAAEQEQIFExQWH/2gAIAQIBAT8QlQANHJ6lN//EABQQAQAAAAAAAAAAAAAAAAAAAFD/2gAIAQEAAT8QA//Z";

        /// <summary>The same with places where the count begins anew.</summary>
        private const string InParts = "/9j/4AAQSkZJRgABAQAAAQABAAD/2wBDAA0JCgsKCA0LCgsODg0PEyAVExISEyccHhcgLikxMC4pLSwzOko+MzZGNywtQFdBRkxOUlNSMj5aYV" +
            "pQYEpRUk//2wBDAQ4ODhMREyYVFSZPNS01T09PT09PT09PT09PT09PT09PT09PT09PT09PT09PT09PT09PT09PT09PT09PT09PT0//wAARCAAg" +
            "AEADASIAAhEBAxEB/8QAFwABAAMAAAAAAAAAAAAAAAAAAAYHCP/EABQQAQAAAAAAAAAAAAAAAAAAAAD/xAAXAQEBAQEAAAAAAAAAAAAAAAAABQ" +
            "IH/8QAHxEBAAEDBAMAAAAAAAAAAAAAABECBRIBFCIxQVFh/90ABAAC/9oADAMBAAIRAxEAPwCPgIzpIAD/0LOAAAB//9GPgIzpIAD/0rOBnRSt" +
            "9v3mXKIjxPc/dPTFdeLRYCa2/9k=";

        /// <summary>32 by 16 dots in the four inks, all of them full in the left half and none in the right one, written the other way round.</summary>
        private const string InInks = "/9j/7gAOQWRvYmUAZAAAAAAA/9sAQwANCQoLCggNCwoLDg4NDxMgFRMSEhMnHB4XIC4pMTAuKS0sMzpKPjM2RjcsLUBXQUZMTlJTUjI+WmFaUG" +
            "BKUVJP/8AAFAgAEAAgBEMRAE0RAFkRAEsRAP/EABYAAQEBAAAAAAAAAAAAAAAAAAAIB//EABQQAQAAAAAAAAAAAAAAAAAAAAD/2gAOBEMATQBZ" +
            "AEsAAD8AzBmDMGYACnVOqdU6AJiTEmJMQAp1TqnVOgD/2Q==";

        /// <summary>24 by 16 dots: black, a middle gray, white.</summary>
        private const string InGray = "/9j/4AAQSkZJRgABAQAAAQABAAD/2wBDAA0JCgsKCA0LCgsODg0PEyAVExISEyccHhcgLikxMC4pLSwzOko+MzZGNywtQFdBRkxOUlNSMj5aYV" +
            "pQYEpRUk//wAALCAAQABgBAREA/8QAFQABAQAAAAAAAAAAAAAAAAAABwj/xAAUEAEAAAAAAAAAAAAAAAAAAAAA/9oACAEBAAA/ADAnk5MRPJz/" +
            "2Q==";

        private static byte[] Said(string text)
        {
            return Convert.FromBase64String(text);
        }

        private static PdfMade Pictured(string drawing, string picture, byte[] dots)
        {
            var made = Card(drawing, "/XObject << /Photo 5 0 R /Form 6 0 R >> /ExtGState << /Dark << /BM /Multiply >> /Light << /BM /Screen >> >>");
            made.Stream("/Type /XObject /Subtype /Image " + picture, dots);
            made.Stream("/Type /XObject /Subtype /Form /Matrix [2 0 0 2 5 5] /BBox [0 0 10 10] /Resources << /XObject << /Own 5 0 R >> >>",
                "q 10 0 0 10 0 0 cm /Own Do Q 1 0 0 rg 8 8 100 100 re f");
            return made;
        }

        /// <summary>One whose dots are packed by Flate: as large as you like, and small.</summary>
        private static PdfMade Pictured(string drawing, int wide, int high, string space = "/DeviceCMYK", int parts = 4, string more = "")
        {
            return Pictured(Blue + drawing, "/Width " + wide + " /Height " + high + " /BitsPerComponent 8 /ColorSpace " + space + " /Filter /FlateDecode " + more,
                PdfMade.Deflated(new byte[wide * high * parts]));
        }

        [Fact]
        public void A_picture_has_the_dots_it_has_at_its_printed_size()
        {
            var said = Look(Pictured("q 50.8 0 0 25.4 10 10 cm /Photo Do Q", 600, 400), new PdfPlan { Dpi = 300 });
            Assert.Equal((1, 300.0, ""), (said["pictures"].Value<int>(), said["lowestDpi"].Value<double>(), All(said)));
            // Turned by a quarter and pulled long: what counts is where it is coarsest.
            said = Look(Pictured("q 0 50.8 -25.4 0 50 -3 cm /Photo Do Q", 600, 200), new PdfPlan { Dpi = 300 });
            Assert.Equal("pictures of less than 300 dots an inch as large as they are printed: 200, picture of 25 x 51 mm at 37,24", All(said));
            Assert.Equal("the coarsest picture has 60 dots an inch as large as it is printed: picture of 83 x 45 mm at 50,29",
                All(Look(Pictured("q 254 0 0 127 10 8 cm /Photo Do Q", 600, 400)), "notes"));
            said = Look(Pictured("q 50.8 0 0 25.4 10 23.6 cm /Photo Do Q q 25.4 0 0 12.7 10 10 cm /Photo Do Q q 25.4 0 0 25.4 40 10 cm /Photo Do Q",
                600, 400), new PdfPlan { Dpi = 800 });
            Assert.StartsWith("pictures of less than 800 dots an inch as large as they are printed: 300, picture of 51 x 25 mm at 35,36; 400, ",
                All(said)); // the coarsest first; the one of 600 last
            said = Look(Pictured("q 40 20 0.5 20 re W n 254 0 0 127 10 8 cm /Photo Do Q", 600, 400)); // a crumb of it
            Assert.Equal(1, said["pictures"].Value<int>());
            Assert.Null(said["lowestDpi"]);
        }

        [Fact]
        public void A_picture_with_a_mask_of_its_own_is_transparent()
        {
            var plan = new PdfPlan { Standard = "x3" };
            Assert.Contains("something in it is transparent", All(Look(Pictured("q 50 0 0 25 10 10 cm /Photo Do Q", 60, 40, more: "/SMask 6 0 R"), plan)));
            Assert.DoesNotContain("transparent", All(Look(Pictured("q 50 0 0 25 10 10 cm /Photo Do Q", 60, 40), plan)));
        }

        [Theory]
        [InlineData(1, 1)]
        [InlineData(0, 0)]
        public void A_picture_of_one_dot_is_not_coarse(int wide, int high)
        {
            var said = Look(Pictured("q 50 0 0 25 10 10 cm /Photo Do Q", wide, high));
            Assert.Null(said["lowestDpi"]);
            Assert.Null(said["problems"]);
        }

        [Fact]
        public void A_picture_in_a_drawing_in_the_drawing_is_measured_where_it_ends_up()
        {
            // 10 mm twice as large; the frame of the inner one leaves 2 of the red square's 100
            var said = Look(Pictured("/Form Do", 100, 100, "[/Indexed [/ICCBased << /N 3 >>] 1 (abcdef)]", 1));
            Assert.Equal((127.0, "rgb 2, cmyk 1", ""), (said["lowestDpi"].Value<double>(), Inks(said), All(said)));
            Assert.Contains("rgb shape of 4 x 4 mm at 23,23", All(Look(Pictured("/Form Do", 100, 100), new PdfPlan { Colors = "cmyk" })));
        }

        [Fact]
        public void A_stencil_is_in_the_colour_it_is_pressed_in()
        {
            var said = Look(Pictured(Blue + "1 0 0 rg q 10 0 0 10 10 10 cm /Photo Do Q", "/Width 99 /Height 99 /ImageMask true", new byte[13 * 99]));
            Assert.Equal(("cmyk 1, rgb 1", ""), (Inks(said), All(said)));
        }

        [Theory]
        [InlineData("/Pattern cs /Tile scn", "/PaintType 1", "1 0 0 rg 0 0 1 1 re f 0 0 0 1 k 2 2 1 1 re f", "rgb 1, cmyk 1")]
        [InlineData("/Bare cs 0 1 0 0 /Tile scn", "/PaintType 2", "0 0 1 1 re f", "cmyk 1")]
        public void One_printed_in_a_pattern_has_the_pattern_s_colours(string colour, string kind, string tile, string inks)
        {
            var made = Card(colour + " q 10 0 0 10 10 10 cm /Photo Do Q", "/XObject << /Photo 5 0 R >> /Pattern << /Tile 6 0 R >> " +
                "/ColorSpace << /Bare [/Pattern /DeviceCMYK] >>");
            made.Stream("/Type /XObject /Subtype /Image /Width 40 /Height 40 /ImageMask true", new byte[5 * 40]);
            made.Stream("/Type /Pattern /PatternType 1 " + kind + " /BBox [0 0 5 5] /XStep 5 /YStep 5 /Resources << >>", tile);
            var said = Look(made, new PdfPlan { Colors = "cmyk" });
            Assert.Equal((inks, 1, 102.0), (Inks(said), said["pictures"].Value<int>(), said["lowestDpi"].Value<double>()));
            Assert.Equal(inks.StartsWith("rgb") ? "not everything is cmyk: rgb shape of 10 x 10 mm at 15,15" : "", All(said));
        }

        // ------------------------------------------------------------ small ones among the strokes

        /// <summary>A small picture, and a shape after it that is lost when its end isn't found.</summary>
        private JsonObject Among(string picture)
        {
            return Look(Card("q 25.4 0 0 25.4 10 10 cm BI " + picture + " EI Q 0 1 0 0 k 50 10 5 5 re f"));
        }

        [Fact]
        public void A_small_picture_among_the_strokes_counts_and_ends_where_it_ends()
        {
            string Dots(int count, string with) => string.Concat(Enumerable.Repeat(with, count / with.Length + 1)).Substring(0, count);
            foreach (var picture in new[]
                     {
                         "/W 72 /H 72 /CS /RGB /BPC 8 ID " + Dots(72 * 72 * 3, "ab EI cd EI "), // its dots spell its end over and over
                         "/Width 72 /Height 72 /ColorSpace /DeviceRGB /BitsPerComponent 8 ID " + Dots(72 * 72 * 3, "\u0090\u0091"),
                         "/W 72 /H 72 /CS /RGB /BPC 8 /F [/AHx] ID " + Dots(72 * 72 * 6, "e1") + ">",
                         "/W 72 /H 72 /CS /RGB /BPC 8 /F /RL ID " + Dots(72 * 72 * 3 / 128 * 2, "\u0081E") + "\u00bfI\u0080",
                         "/W 72 /H 72 /CS /RGB /BPC 8 /F /RL ID " + Dots(72 * 72 * 3 / 128 * 129, "\u007f" + Dots(128, "\u0090 EI \u0091")) + "\u00bfI\u0080", // so do its bytes
                         "/W 72 /H 72 /CS /RGB /BPC 8 /F /A85 ID" + Dots(72 * 72 * 3 / 4 * 7, " EI abc") + "~>",
                         "/W 72 /H 72 /CS /RGB /BPC 8 /F /ASCII85Decode ID" + Dots(72 * 72 * 3 / 4 * 7, " EI abc") + "~>",
                         "/W 72 /H 72 /CS [/I /RGB 1 <FF00FF00FF00>] /BPC 1 ID " + Dots(9 * 72, "EI ")
                     })
            {
                var said = Among(picture);
                Assert.Equal(("rgb 1, cmyk 1", 72.0, ""), (Inks(said), said["lowestDpi"].Value<double>(), All(said)));
            }
            // Said both ways, a part is as its brief word has it.
            var both = Among("/Height 99 /W 72 /Width 9 /H 72 /CS /RGB /ColorSpace /DeviceGray /BPC 8 /F [/AHx] ID " + Dots(72 * 72 * 6, "e1") + ">");
            Assert.Equal(("rgb 1, cmyk 1", 72.0, ""), (Inks(both), both["lowestDpi"].Value<double>(), All(both)));
            // A stencil's dots are a bit each, whatever else is said of it.
            Assert.Equal(("gray 1, cmyk 1", ""), (Inks(Among("/W 72 /H 72 /IM true /BPC 8 ID " + Dots(9 * 72, "EI "))), All(Among("/W 72 /H 72 /IM true ID " + Dots(9 * 72, "EI ")))));
            // Straight from the last dot to the end, without a blank.
            var last = Look(Card("q 25.4 0 0 25.4 10 10 cm BI /W 8 /H 2 /CS /G /BPC 1 ID abEI Q 0 1 0 0 k 50 10 5 5 re f"));
            Assert.Equal(("gray 1, cmyk 1", ""), (Inks(last), All(last)));
        }

        [Fact]
        public void A_small_picture_without_its_end_is_told()
        {
            var said = Look(Card(Blue + "q 24 0 0 24 10 10 cm BI /W 72 /H 72 /CS /RGB /BPC 8 ID abc Q 0 1 0 0 k 50 10 5 5 re f"));
            Assert.Contains("a small picture without an end (1)", All(said));
            Assert.Contains(", which breaks off", All(said));
            // Cut short, and what comes after it is there.
            foreach (var picture in new[] { "/CS /RGB /BPC 8 ID abc", "/CS /RGB /BPC 8 /F /AHx ID 61 62", "/CS /G /BPC 1 /F /RL ID \u0005abc" })
            {
                said = Among("/W 72 /H 72 " + picture);
                Assert.Equal(Harmed + "picture of 25 x 25 mm at 23,23, which breaks off", All(said));
                Assert.EndsWith("cmyk 1", Inks(said));
            }
        }

        // ------------------------------------------------------------ whether all of it is there

        private const string Harmed = "the data of a picture is damaged, and a part of it isn't printed or not as it was: ";

        private JsonObject Shown(string picture, byte[] dots)
        {
            return Look(Pictured(Blue + "q 20 0 0 10 10 10 cm /Photo Do Q", picture, dots));
        }

        [Fact]
        public void A_picture_whose_data_breaks_off_is_told_with_its_place()
        {
            const string gray = "/Width 30 /Height 20 /ColorSpace /DeviceGray /BitsPerComponent 8 ";
            var dots = Enumerable.Range(0, 600).Select(i => (byte)(i * 7)).ToArray();
            Assert.Null(Shown(gray, dots)["problems"]);
            Assert.Null(Shown(gray, dots.Concat(new byte[9]).ToArray())["problems"]); // more than it needs
            Assert.Equal(Harmed + "picture of 20 x 10 mm at 20,15, which breaks off", All(Shown(gray, dots.Take(599).ToArray())));
            var flate = PdfMade.Deflated(dots);
            Assert.Null(Shown(gray + "/Filter /FlateDecode", flate)["problems"]);
            Assert.Contains("breaks off", All(Shown(gray + "/Filter /FlateDecode", flate.Take(flate.Length / 2).ToArray())));
            Assert.Contains("is damaged", All(Shown(gray.Replace("8", "5"), dots))); // no picture has dots of 5 bits
            // All of its dots are there, and still it isn't whole.
            var more = PdfMade.Deflated(dots.Concat(Enumerable.Reverse(dots)).ToArray());
            Assert.Null(Shown(gray + "/Filter /FlateDecode", more)["problems"]);
            Assert.Contains("breaks off", All(Shown(gray + "/Filter /FlateDecode", more.Take(more.Length - 9).ToArray())));
            byte[] Letters(byte[] data, string between) => PdfMade.Latin(string.Concat(data.Select((one, i) => (i == 9 ? between : "") + one.ToString("x2"))) + ">");
            foreach (var (how, data) in new[] { ("/AHx", dots), ("[/AHx /Fl]", flate) })
            {
                Assert.Null(Shown(gray + "/Filter " + how, Letters(data, " "))["problems"]);
                Assert.Contains("breaks off", All(Shown(gray + "/Filter " + how, Letters(data, "x"))));
            }
            // How much there should be nobody knows: one of colours of a kind of its own.
            const string own = "/Width 30 /Height 20 /ColorSpace [/ICCBased << /N 7 >>] /BitsPerComponent 8 /Filter ";
            Assert.Null(Shown(own + "/FlateDecode", flate)["problems"]);
            Assert.Null(Shown(own + "/AHx", Letters(dots, ""))["problems"]);
            Assert.Contains("breaks off", All(Shown(own + "/FlateDecode", flate.Take(flate.Length / 2).ToArray())));
            Assert.Contains("breaks off", All(Shown(own + "/FlateDecode /DecodeParms << /Predictor 12 /Columns 0 >>", flate)));
            Assert.Contains("breaks off", All(Shown(own + "/AHx", Letters(dots, "x"))));
            Assert.Contains("breaks off", All(Shown(own + "/LZWDecode", new byte[] { 0x80, 0x0b, 0x60 })));
        }

        [Fact]
        public void A_photo_is_read_from_its_first_bit_to_its_last()
        {
            foreach (var (text, space) in new[] { (Photo, "/DeviceRGB"), (InSteps, "/DeviceRGB"), (InParts, "/DeviceRGB"), (InInks, "/DeviceCMYK"), (InGray, "/DeviceGray") })
            {
                var data = Said(text);
                var how = "/Width 64 /Height 32 /BitsPerComponent 8 /Filter /DCTDecode /ColorSpace " + space;
                Assert.Null(Shown(how, data)["problems"]);
                Assert.Null(Shown(how, data.Take(data.Length - 2).ToArray())[text == InSteps ? "none" : "problems"]); // some leave out the word that it has ended
                for (var part = 1; part < 20; part++)
                    Assert.StartsWith(Harmed, All(Shown(how, data.Take(data.Length * part / 20).ToArray())));
                Assert.Contains(space == "/DeviceGray" ? "which has other colours than the file says" : "",
                    All(Shown(how.Replace(space, space == "/DeviceGray" ? "/DeviceRGB" : space), data)));
            }
            Assert.StartsWith(Harmed, All(Shown("/Width 64 /Height 32 /BitsPerComponent 8 /ColorSpace /DeviceRGB /Filter /DCTDecode", PdfMade.Latin("no photo at all"))));
        }

        [Fact]
        public void What_stands_before_and_after_a_photo_is_no_part_of_it()
        {
            string Fault(IEnumerable<byte> data) => new Jpeg(data.ToArray(), 0, data.Count(), new Looking()).Fault;
            var photo = Said(Photo);
            var open = photo.Take(photo.Length - 2).ToArray();
            var camera = PdfMade.Latin("\0\0\0\0\u00e0\u0008\u0012\0\0\0Panorama_Shot_Info, and more of it");
            Assert.Null(Fault(PdfMade.Latin("\r\n").Concat(photo)));
            Assert.Null(Fault(open.Concat(camera)));
            Assert.Null(Fault(photo.Concat(camera)));
            Assert.Equal("is damaged", Fault(open.Concat(camera).Concat(photo.Skip(photo.Length - 2)))); // read wrong: it goes on
            Assert.Equal("is damaged", Fault(open.Concat(new byte[99]))); // a file that was never written to its end
            open[open.Length - 1] ^= 1; // its last byte is filled up with ones
            Assert.Equal("is damaged", Fault(open.Concat(camera)));
        }

        [Fact]
        public void A_photo_is_as_light_as_it_looks()
        {
            // How light, how blue, how red each square of 8 dots is: red, white, and blue at the foot of the white.
            foreach (var text in new[] { Photo, InSteps, InParts })
            {
                var jpeg = new Jpeg(Said(text), 0, Said(text).Length, new Looking());
                Assert.Equal((64, 32, 3, (string)null), (jpeg.Wide, jpeg.High, jpeg.Planes.Length, jpeg.Fault));
                var light = jpeg.Planes[0];
                Assert.Equal((8, 4), (light.Wide, light.High));
                Assert.InRange(light.Light[0], 73, 79);
                Assert.InRange(light.Light[7], 252, 258);
                Assert.InRange(light.Light[3 * 8 + 5], 26, 32);
                Assert.InRange(jpeg.Planes[2].Light[0], 252, 258);
                Assert.InRange(jpeg.Planes[2].Light[jpeg.Planes[2].Wide - 1], 125, 131);
            }
            var inks = new Jpeg(Said(InInks), 0, Said(InInks).Length, new Looking());
            Assert.Equal((4, 0), (inks.Planes.Length, inks.Way));
        }

        [Fact]
        public void Pictures_that_are_not_opened_are_named()
        {
            const string size = "/Width 640 /Height 320 /BitsPerComponent 8 /ColorSpace /DeviceGray ";
            const string note = "pictures packed in a way that isn't opened here ({0}): whether they are whole isn't known";
            foreach (var (filter, name) in new[] { ("/CCITTFaxDecode", "fax"), ("/JBIG2Decode", "JBIG2") })
            {
                var said = Shown(size + "/Filter " + filter, new byte[9]);
                Assert.Equal(("", string.Format(note, name)), (All(said), All(said, "notes")));
            }
            var brief = Look(Card("q 25.4 0 0 25.4 10 10 cm BI /W 72 /H 72 /IM true /F /CCF ID ab EI Q"));
            Assert.Equal("", All(brief));
            Assert.Contains(string.Format(note, "fax"), All(brief, "notes"));
            brief = Look(Card("q 25.4 0 0 25.4 10 10 cm BI /W 64 /H 32 /CS /RGB /BPC 8 /F /DCT ID " + Encoding.GetEncoding(28591).GetString(Said(Photo).Take(300).ToArray()) + " EI Q"));
            Assert.Equal(Harmed + "picture of 25 x 25 mm at 23,23, which breaks off", All(brief));
            foreach (var far in new[] { "/Width 1000001 /Height 1", "/Width 1 /Height 1000001" })
                Assert.Contains(string.Format(note, "more dots than are counted"), All(Shown(far + " /BitsPerComponent 1 /ColorSpace /DeviceGray", new byte[1 << 17]), "notes"));
            // A JPEG of 12 bits a dot; a file that says itself that it isn't there to the end.
            var rare = Said(Photo);
            rare[Array.IndexOf(rare, (byte)0xc0) + 3] = 12;
            Assert.Equal(string.Format(note, "a rare kind of JPEG"), All(Shown(size + "/Filter /DCTDecode", rare), "notes"));
        }

        [Fact]
        public void A_jpeg_2000_says_itself_what_colours_it_has()
        {
            byte[] Boxed(params byte[] colours) => PdfMade.Latin("\0\0\0\u000cjP  \r\n\u0087\n\0\0\0").Concat(new[] { (byte)(8 + 8 + 3 + 4) })
                .Concat(PdfMade.Latin("jp2h\0\0\0\u000fcolr")).Concat(colours).Concat(PdfMade.Latin("\0\0\0\0jp2c")).Concat(new byte[] { 0xff, 0x4f, 0xff, 0xd9 }).ToArray();
            const string size = "/Width 64 /Height 32 /Filter /JPXDecode";
            foreach (var (number, kind) in new[] { (16, "rgb"), (17, "gray"), (12, "cmyk"), (14, "lab") })
                Assert.Equal((1, ""), (((JsonObject)Shown(size, Boxed(1, 0, 0, 0, 0, 0, (byte)number))["colors"])[kind].Value<int>() - (kind == "cmyk" ? 1 : 0), ""));
            // By the profile it holds, or, without all that, by how many parts it is written in.
            foreach (var (called, kind) in new[] { ("RGB ", "rgb"), ("GRAY", "gray"), ("CMYK", "cmyk"), ("Lab ", "lab"), ("XYZ ", "unknown") })
            {
                var profile = new byte[] { 2, 0, 0 }.Concat(new byte[16]).Concat(PdfMade.Latin(called)).Concat(new byte[4]).ToArray();
                var boxed = Boxed(profile);
                (boxed[15], boxed[23]) = ((byte)(16 + profile.Length), (byte)(8 + profile.Length));
                Assert.Equal(kind == "cmyk" ? "cmyk 2" : "cmyk 1, " + kind + " 1", Inks(Shown(size, boxed)));
            }
            foreach (var (parts, kind) in new[] { (1, "gray"), (2, "gray"), (3, "rgb"), (4, "cmyk"), (5, "unknown") })
                Assert.Equal(kind == "cmyk" ? "cmyk 2" : "cmyk 1, " + kind + " 1",
                    Inks(Shown(size, new byte[] { 0xff, 0x4f }.Concat(new byte[38]).Concat(new byte[] { 0, (byte)parts, 0xff, 0xd9 }).ToArray())));
            var screen = Shown(size, Boxed(1, 0, 0, 0, 0, 0, 16));
            Assert.Null(screen["problems"]);
            Assert.Contains("JPEG 2000", All(screen, "notes"));
            Assert.Contains("which breaks off", All(Shown(size, Boxed(1, 0, 0, 0, 0, 0, 16).Take(40).ToArray())));
            Assert.Contains("which breaks off", All(Shown(size, new byte[1])));
            // What the file says of its colours stands above that, and a part longer than there is says nothing.
            Assert.Equal("cmyk 1, gray 1", Inks(Shown(size + " /ColorSpace /DeviceGray", Boxed(1, 0, 0, 0, 0, 0, 16))));
            foreach (var length in new[] { 7, 99 })
            {
                var odd = Boxed(1, 0, 0, 0, 0, 0, 16);
                odd[3] = (byte)length;
                Assert.Equal("cmyk 1, unknown 1", Inks(Shown(size, odd)));
            }
            // A part that another program put before the colours is passed over; some leave a few bytes after the last word.
            var led = PdfMade.Latin("\0\0\0\u000cjunk\0\0\0\0").Concat(Boxed(1, 0, 0, 0, 0, 0, 16)).Concat(new byte[] { 0, 0 }).ToArray();
            Assert.Equal(("cmyk 1, rgb 1", ""), (Inks(Shown(size, led)), All(Shown(size, led))));
            Assert.Contains("which breaks off", All(Shown(size, led.Concat(new byte[3]).ToArray())));
        }

        // ------------------------------------------------------------ what it looks like

        private static string Dots(int wide, int high, string how)
        {
            return "/Width " + wide + " /Height " + high + " /BitsPerComponent 8 " + how;
        }

        /// <summary>A picture of 96 by 56 dots as large as the card with its bleed, a dot a mm, each as dark as that place is.</summary>
        private static PdfMade Full(Func<int, int, byte> light, string drawing = "q 96 0 0 56 -3 -3 cm /Photo Do Q")
        {
            var dots = Enumerable.Range(0, 56).SelectMany(row => Enumerable.Range(0, 96).Select(column => light(column - 3, 52 - row))).ToArray();
            return Pictured(drawing, Dots(96, 56, "/ColorSpace /DeviceGray"), dots);
        }

        [Fact]
        public void A_photo_that_fills_the_bleed_is_fine_and_one_that_ends_at_the_line_is_told()
        {
            byte Wavy(int x, int y) => (byte)(128 + 100 * Math.Sin(x / 5.0) * Math.Cos(y / 7.0));
            Assert.Equal("", All(Look(Full(Wavy))));
            Assert.Equal(Ends + "left from 0 to 50 mm; right from 0 to 50 mm; bottom from 0 to 90 mm; top from 0 to 90 mm",
                All(Look(Full(Wavy, "q 90 0 0 50 0 0 cm /Photo Do Q"))));
        }

        [Fact]
        public void The_white_of_a_photo_is_paper()
        {
            // White at the left, as things for a shop are photographed: nothing of it reaches the line there.
            Assert.Equal(Ends + "right from 0 to 50 mm; bottom from 37 to 90 mm; top from 37 to 90 mm",
                All(Look(Full((x, y) => (byte)(x < 37 ? 255 : 90), "q 96 0 0 56 -3 -3 cm q 0.03125 0.0535 0.9375 0.893 re W n /Photo Do Q Q"))));
        }

        [Fact]
        public void A_photo_mirrored_into_the_bleed_goes_on()
        {
            // The card's photo, and a strip of it turned over at the left; then a strip of something else.
            byte Wavy(int x, int y) => (byte)(128 + 100 * Math.Sin(x / 9.0) * Math.Cos(y / 7.0));
            const string photo = "q 0 -3 93 56 re W n 96 0 0 56 -3 -3 cm /Photo Do Q ";
            Assert.Equal("", All(Look(Full(Wavy, photo + "q -3 -3 3 56 re W n -96 0 0 56 3 -3 cm /Photo Do Q"))));
            Assert.StartsWith(Changes + "left from ", All(Look(Full((x, y) => (byte)(20 + 2 * x),
                photo + "q -3 -3 3 56 re W n -96 0 0 56 93 -3 cm /Photo Do Q"))));
        }

        /// <summary>The card with a picture up to the cut line and one past it, both gray and so many dots a mm, by how light they are at a place.</summary>
        private static PdfMade Two(int each, int wide, Func<double, int> inside, Func<double, int> past, string side = "left", string over = "")
        {
            // Both are written from their left, so that the squares of the left one that end at the line are not whole ones.
            byte[] Dots(int from, int count, Func<double, int> light) =>
                Enumerable.Range(0, count * each * 8).Select(i => (byte)light((i % (count * each) + 0.5) / each + from)).ToArray();
            var isLeft = side == "left";
            var made = Card((isLeft ? "q 40 0 0 20 0 10 cm /One Do Q q " + wide + " 0 0 20 " + -wide + " 10 cm /Other Do Q "
                : "q 40 0 0 20 50 10 cm /One Do Q q " + wide + " 0 0 20 90 10 cm /Other Do Q ") + over,
                "/XObject << /One 5 0 R /Other 6 0 R >> /ExtGState << /Half << /ca 0.5 >> >>");
            made.Stream("/Subtype /Image /ColorSpace /DeviceGray " + PdfPictureTests.Dots(40 * each, 8, ""), Dots(isLeft ? 0 : -40, 40, inside));
            made.Stream("/Subtype /Image /ColorSpace /DeviceGray " + PdfPictureTests.Dots(wide * each, 8, ""), Dots(isLeft ? -wide : 0, wide, past));
            return made;
        }

        [Fact]
        public void The_strip_of_a_photo_goes_on_wherever_its_squares_begin()
        {
            // It is dark at its edge and light a mm from there. What of that a square of 8 dots has in it depends on where it begins.
            int Edge(double x) => (int)(20 + 220 * Math.Min(1, Math.Abs(x)));
            foreach (var (each, wide) in new[] { (8, 3), (12, 3), (10, 3), (4, 3), (4, 5) })
            {
                Assert.Equal("", Cut(Two(each, wide, Edge, Edge)));
                // One that is dark all over is another, and so is one from where the photo is light.
                Assert.Equal("changes", Cut(Two(each, wide, Edge, x => 10)));
                Assert.Equal("changes", Cut(Two(each, wide, Edge, x => 240)));
            }
            // An even one goes on in what is as even, and no farther from it than two colours may be.
            Assert.Equal("", Cut(Two(8, 3, x => 128, x => 142)));
            Assert.Equal("changes", Cut(Two(8, 3, x => 128, x => 150)));
            // A white square beside one that has a dot of the dark next to it is no paper; but an even white strip is.
            int Light(double x) => Math.Abs(x) < 2.1 ? 255 : 0;
            Assert.Equal("", Cut(Two(8, 3, Light, x => Light(x - 0.25))));
            Assert.Equal("ends", Cut(Two(8, 3, x => x < 1.1 ? 230 : 60, x => 255)));
        }

        [Fact]
        public void What_lies_over_a_photo_ends_where_it_does_however_rough_that_is()
        {
            int Rough(double x) => Math.Floor(Math.Abs(x)) % 2 == 0 ? 230 : 5;
            const string half = "/Half gs 0 g ", past = " -3 12 3 16 re f ", inside = " 0 12 20 16 re f ";
            // The very picture on both sides, darkened by half on one of them.
            PdfMade One(string over) => Pictured("q 40 0 0 20 -3 10 cm /Photo Do Q " + over, Dots(320, 160, "/ColorSpace /DeviceGray"),
                Enumerable.Range(0, 320 * 160).Select(i => (byte)((i % 320 / 8 + i / 320 / 8) % 2 == 0 ? 230 : 150)).ToArray());
            Assert.Equal("", Cut(One("")));
            Assert.Equal("", Cut(One("/Dark gs 0.5 g" + inside + past)));
            Assert.Equal("changes left from 12 to 28 mm", Cut(One("/Dark gs 0.5 g" + inside)));
            // A photo and its strip: what lies over both of them goes on, what lies over the photo alone ends there.
            Assert.Equal("", Cut(Two(8, 3, Rough, Rough, "left", half + inside + past)));
            Assert.Equal("changes left from 12 to 28 mm", Cut(Two(8, 3, x => 250 - (int)(20 * (x % 2)), x => 250 - (int)(20 * (-x % 2)), "left", half + inside)));
        }

        [Fact]
        public void The_same_laid_over_a_photo_in_another_way_is_something_else()
        {
            PdfMade Over(string inside, string past) => Pictured("q 40 0 0 20 -3 10 cm /Photo Do Q 0.5 g " + inside + " gs 0 10 20 20 re f " + past + " gs -3 10 3 20 re f",
                Dots(320, 160, "/ColorSpace /DeviceGray"), Enumerable.Range(0, 320 * 160).Select(i => (byte)(100 + i % 50)).ToArray());
            Assert.Equal("", Cut(Over("/Dark", "/Dark")));
            Assert.Equal("changes", Cut(Over("/Dark", "/Light")));
        }

        [Fact]
        public void A_square_of_an_uneven_photo_may_be_another_by_chance()
        {
            // A photo of squares of a mm, and one past the cut, so many of whose squares from 15 mm up on are dark.
            PdfMade Bands(int dark)
            {
                byte[] Squares(int wide, bool isOuter) => Enumerable.Range(0, wide * 8 * 160).Select(i =>
                {
                    int up = 19 - i / (wide * 8) / 8, right = i % (wide * 8) / 8;
                    return (byte)(isOuter && up >= 5 && up < 5 + dark ? 20 : 180 + (up + right) % 2 * 20);
                }).ToArray();
                var made = Card("q 40 0 0 20 0 10 cm /One Do Q q 3 0 0 20 -3 10 cm /Other Do Q", "/XObject << /One 5 0 R /Other 6 0 R >>");
                made.Stream("/Subtype /Image /ColorSpace /DeviceGray " + Dots(320, 160, ""), Squares(40, false));
                made.Stream("/Subtype /Image /ColorSpace /DeviceGray " + Dots(24, 160, ""), Squares(3, true));
                return made;
            }
            Assert.Equal("", Cut(Bands(0)));
            Assert.Equal("", Cut(Bands(3)));
            Assert.Equal("changes left from 15 to 20 mm", Cut(Bands(5)));
            // Of two that are even all over none is.
            var even = Card("0.706 g -3 10 3 20 re f q 40 0 0 20 0 10 cm /One Do Q q 3 0 0 2 -3 15 cm /Other Do Q", "/XObject << /One 5 0 R /Other 6 0 R >>");
            even.Stream("/Subtype /Image /ColorSpace /DeviceGray " + Dots(320, 160, ""), Enumerable.Repeat((byte)180, 320 * 160).ToArray());
            even.Stream("/Subtype /Image /ColorSpace /DeviceGray " + Dots(24, 16, ""), Enumerable.Repeat((byte)20, 24 * 16).ToArray());
            Assert.Equal("changes left from 15 to 17 mm", Cut(even));
        }

        [Fact]
        public void Where_two_photos_meet_nothing_thin_lies_between()
        {
            // Squares of 0.4 mm. The last one before the line is light; the photo looks like the other one half a mm before it.
            int Light(double x) => x > -0.4 ? 210 : 125;
            Assert.Equal("changes right from 10 to 30 mm", Cut(Two(20, 3, Light, x => 100, "right")));
            // But a thin strip of its own does, between white and white, or between two that are the same.
            Assert.Equal("line right from 10 to 30 mm", Cut(Two(20, 3, x => x > -0.4 ? 0 : 255, x => 255, "right")));
            Assert.Equal("line right from 10 to 30 mm", Cut(Two(20, 3, x => x > -0.4 ? 210 : 100, x => 100, "right")));
        }

        /// <summary>
        /// A page made one picture with its bleed, 8 dots a mm, each as light as that place of it is, or only its left part, so
        /// many mm of it; perhaps stored lying on its side and turned back by the page.
        /// </summary>
        private static PdfMade Flat(Func<double, double, int> light, string over = "", bool turned = false, int part = 16, int from = -3, string frame = "", string more = "")
        {
            const int each = 8;
            int wide = (turned ? 56 : part) * each, high = (turned ? part : 56) * each;
            var dots = new byte[wide * high];
            for (var i = 0; i < dots.Length; i++)
            {
                double across = (i % wide + 0.5) / each - 3, down = (i / wide + 0.5) / each - 3;
                dots[i] = (byte)(turned ? light(down, across) : light(across, 50 - down));
            }
            var place = turned ? "0 56 -" + part + " 0 " + (part + from) + " -3" : part + " 0 0 56 " + from + " -3";
            return Pictured("q " + frame + place + " cm /Photo Do Q " + over, Dots(wide, high, "/ColorSpace /DeviceGray" + more), dots);
        }

        [Fact]
        public void The_ground_of_a_page_that_is_one_picture_ends_where_it_does()
        {
            // How light it is right of that line, 10 to 30 mm up; all the rest is white.
            Func<double, double, int> Ground(double from, int light = 90, double low = 10, double high = 30) => (x, y) => x > from && y > low && y < high ? light : 255;
            foreach (var turned in new[] { false, true })
                foreach (var (from, told) in new[]
                         {
                             (0, "ends"), (0.375, "ends, 0.4 mm before it"), (-0.375, "ends, 0.4 mm past it"),
                             (-0.75, "short 0.8 mm"), (-1.5, "short 1.5 mm"), (-1.875, "short 1.9 mm"), (-9, ""), (0.625, ""), (5, ""),
                             (-2.5, "") // less than 8 dots of white, by whose means it is looked at
                         })
                    Assert.Equal((from, told), (from, Cut(Flat(Ground(from), turned: turned))));
            // Where a frame cuts it off its own end isn't seen; it is in one that goes on farther.
            Assert.Equal("ends", Cut(Flat(Ground(-1.5), frame: "0 0 90 50 re W n ")));
            Assert.Equal("short 1 mm", Cut(Flat(Ground(-1.5), frame: "-1 0 60 50 re W n ")));
            Assert.Equal("short 2 mm", Cut(Flat(Ground(-1.5), frame: "-2 0 60 50 re W n "))); // through dots that are half of it still
            Assert.Equal("short 1.5 mm", Cut(Flat(Ground(-1.5), frame: "-2.6 0 60 50 re W n ")));
            // On the other sides, and in one that doesn't reach the bleed's edge itself.
            Assert.Equal("ends right from 10 to 30 mm", Cut(Flat((x, y) => x < 10 && y > 10 && y < 30 ? 90 : 255, from: 77)));
            Assert.Equal("ends bottom from 1 to 12 mm", Cut(Flat((x, y) => x > 1 && x < 12 && y > 0 ? 90 : 255)));
            Assert.Equal("ends top from 1 to 12 mm", Cut(Flat((x, y) => x > 1 && x < 12 && y < 50 ? 90 : 255)));
            Assert.Equal("ends", Cut(Flat((x, y) => x > -2 && y > 10 && y < 30 ? 90 : 255, from: -1)));
            // Short, it may be anything in a photo; and light, or fading away, it is missed by nobody.
            Assert.Equal("", Cut(Flat(Ground(0, high: 19))));
            Assert.Equal("ends left from 10 to 21 mm", Cut(Flat(Ground(0, high: 21))));
            Assert.Equal("ends", Cut(Flat(Ground(0, 236))));
            Assert.Equal("", Cut(Flat(Ground(0, 246))));
            Assert.Equal("", Cut(Flat((x, y) => x > 0 && y > 10 && y < 30 ? 255 - (int)Math.Min(160, 40 * x) : 255)));
            Assert.Equal("", Cut(Flat((x, y) => x > -1 && y > 10 && y < 30 ? 255 - (int)Math.Min(160, 40 * x + 40) : 255)));
            Assert.Equal("ends", Cut(Flat((x, y) => x > 0 && y > 10 && y < 30 ? 155 - (int)Math.Min(150, 10 * x) : 255))); // darker farther in
            // Where the dots are so small that a hair of white is seen: one at the bleed's edge is nothing.
            foreach (var (from, told) in new[] { (-2.875, ""), (-2.625, "short 2.6 mm") })
                Assert.Equal((from, told), (from, Cut(Pictured("q 4 0 0 20 -3 10 cm /Photo Do Q", Dots(256, 1280, "/ColorSpace /DeviceGray"),
                    Enumerable.Range(0, 256 * 1280).Select(i => (byte)(i % 256 / 64.0 - 3 > from ? 90 : 255)).ToArray()))));
        }

        [Fact]
        public void The_ground_of_a_picture_may_be_in_any_colour()
        {
            // A light yellow is as light as white is to an eye; what is printed of it ends all the same. The dots are 8 a mm.
            string Ending(string colour) => Cut(Pictured("q 96 0 0 56 -3 -3 cm /Photo Do Q", Dots(768, 448, "/ColorSpace [/Indexed /DeviceRGB 1 <ffffff" + colour + ">]"),
                Enumerable.Range(0, 768 * 448).Select(i => (byte)(i % 768 < 24 ? 0 : 1)).ToArray()));
            Assert.Equal("ends left from 0 to 50 mm", Ending("ffffa0"));
            Assert.Equal("ends left from 0 to 50 mm", Ending("f0f0ff"));
            Assert.Equal("", Ending("fffff8"));
        }

        [Fact]
        public void What_a_photo_shows_may_end_anywhere()
        {
            Func<double, double, int> Shown(Func<double, double> from) => (x, y) => x > from(y) && y > 10 && y < 30 ? 90 : 255;
            // Now nearer to the cut, now farther; a little aslant; with a gap, and with many.
            Assert.Equal("", Cut(Flat(Shown(y => (int)y % 2 == 0 ? 0 : -1))));
            Assert.Equal("", Cut(Flat(Shown(y => (int)y % 2 == 0 ? -0.75 : -1.5))));
            Assert.Equal("ends, up to 0.2 mm past it", Cut(Flat(Shown(y => (10 - y) / 80))));
            Assert.Equal("ends", Cut(Flat(Shown(y => (int)y == 20 ? 90 : 0))));
            Assert.Equal("ends, 0.4 mm before it", Cut(Flat(Shown(y => (int)y == 20 ? 0.625 : 0.375)))); // there farther than anybody cuts
            Assert.Equal("", Cut(Flat(Shown(y => (int)y % 5 == 0 ? 90 : 0))));
            Assert.Equal("ends left from 17 to 30 mm", Cut(Flat(Shown(y => y > 13 && y < 17 ? 90 : 0)))); // 3 mm, and 13 by themselves
            // White on both sides of the line, or a colour at the bleed's edge: it isn't the paper's white that it ends in.
            Assert.Equal("", Cut(Flat((x, y) => x > -2 && x < 0.625 ? 255 : 90)));
            // Seen through nothing else: covered it is nothing, and where something else fills the bleed that is told.
            var ground = Shown(y => 0);
            Assert.Equal("", Cut(Flat(ground, "1 0 0 0 k -3 9 40 22 re f")));
            Assert.Equal("", Cut(Flat(ground, "0 0 0 0 k -3 9 40 22 re f")));
            Assert.Equal("ends left from 20 to 30 mm", Cut(Flat(Shown(y => y < 18 ? 90 : 0), "1 0 0 0 k -3 9 40 11 re f")));
            Assert.Equal("changes left from 9 to 31 mm", Cut(Flat(ground, "1 0 0 0 k -3 9 3 22 re f")));
            // Something as dark that ends there too, over it or under what only darkens, is one with it; what is lighter covers it.
            Assert.Equal("ends", Cut(Flat(ground, "0 g 0 15 5 5 re f")));
            Assert.Equal("ends", Cut(Flat((x, y) => x > 0 && y > 10 && y < 30 ? 0 : 255, frame: "1 0 0 0 k 0 20 40 10 re f /Dark gs ")));
            Assert.Equal("ends left from 5 to 16 mm", Cut(Flat((x, y) => x > 0 && y > 10 && y < 16 ? 0 : 255, frame: "1 0 0 0 k 0 5 40 11 re f /Dark gs ")));
            Assert.Equal("ends left from 10 to 22 mm", Cut(Flat(ground, "0.95 g -3 22 50 10 re f")));
            // It does so too where that ends in the bleed itself.
            Assert.Equal("ends left from 10 to 22 mm, changes left from 22 to 30 mm, stops 2 mm left from 22 to 30 mm",
                         Cut(Flat(ground, "1 0 0 0 k -2 22 2 8 re f")));
            Assert.Equal("changes left from 22 to 32 mm, short 1 mm left from 10 to 22 mm; 2.5 mm left from 22 to 32 mm",
                         Cut(Flat(Shown(y => -1), "1 0 0 0 k -2.5 22 2.6 10 re f")));
            // Where its own mask hides it nothing of it ends, whatever else is seen there.
            var hidden = Flat(Shown(y => -1.5), frame: "0 g 0.3 25 20 10 re f ", more: " /SMask 7 0 R");
            hidden.Stream("/Subtype /Image /ColorSpace /DeviceGray " + Dots(8, 16, ""), Enumerable.Range(0, 128).Select(i => (byte)(i < 64 ? 0 : 255)).ToArray());
            Assert.Equal("ends left from 25 to 35 mm, 0.3 mm before it, short 1.5 mm left from 10 to 25 mm", Cut(hidden));
        }

        [Theory]
        // from there on another colour, all the way up; 10 to 30 mm up; 8 mm of it; the same the other way round
        [InlineData(0, -9, 99, 60, 180, "changes left from 0 to 50 mm")]
        [InlineData(0.375, -9, 99, 60, 180, "changes left from 0 to 50 mm")]
        [InlineData(-0.375, -9, 99, 60, 180, "changes left from 0 to 50 mm")]
        [InlineData(1.5, -9, 99, 60, 180, "")]
        [InlineData(-1.5, -9, 99, 60, 180, "")]
        [InlineData(0, 10, 30, 60, 180, "changes")]
        [InlineData(0, 10, 18, 60, 180, "")]
        [InlineData(0, -9, 99, 180, 60, "changes left from 0 to 50 mm")]
        [InlineData(0, -9, 99, 60, 70, "")] // nobody sees that
        public void Where_a_picture_turns_into_another_colour_by_the_cut_is_told(double at, double low, double high, int past, int inside, string told)
        {
            foreach (var turned in new[] { false, true })
                Assert.Equal(told, Cut(Flat((x, y) => x < at && y > low && y < high ? past : inside, turned: turned)));
        }

        [Theory]
        [InlineData(0.48, "changes left from 0 to 50 mm")]
        [InlineData(0.52, "")]
        [InlineData(-0.48, "changes left from 0 to 50 mm")]
        [InlineData(-0.52, "")]
        [InlineData(-0.58, "")]
        public void It_is_by_the_cut_as_far_as_half_a_mm_whatever_the_size_of_its_squares(double at, string told)
        {
            // 8 of its dots are 2.1 mm, as in a page of 96 dots an inch, and two of these squares are in the other colour.
            var dots = Enumerable.Range(0, 128 * 216).Select(i => (byte)(i % 128 < 16 ? 60 : 180)).ToArray();
            var place = FormattableString.Invariant($"q 33.6 0 0 56.7 {at - 4.2:0.##} -3 cm /Photo Do Q");
            Assert.Equal(told, Cut(Pictured(place, Dots(128, 216, "/ColorSpace /DeviceGray"), dots)));
        }

        [Fact]
        public void One_dot_drawn_out_has_no_dots_an_inch()
        {
            // How programs keep a gradient: one dot wide, 256 high. One that is two wide is a picture, and a coarse one.
            var said = Look(Pictured("q 96 0 0 56 -3 -3 cm /Photo Do Q", 1, 256), new PdfPlan { Dpi = 300 });
            Assert.Equal((1, "", null), (said["pictures"].Value<int>(), All(said), said["lowestDpi"]));
            Assert.Equal(1, Look(Pictured("q 96 0 0 56 -3 -3 cm /Photo Do Q", 2, 256))["lowestDpi"].Value<int>());
        }

        [Fact]
        public void What_ends_in_the_dark_just_before_a_photo_turns_white_ends_with_it()
        {
            // 8 mm of a photo, too little to be told of by itself, that only darkens what lies under it.
            string Under(string field, double from) => Cut(Flat((x, y) => x > from && y > 20 && y < 28 ? 0 : 255, frame: "1 0 0 0 k " + field + " f /Dark gs "));
            string Circle(double from) => "q " + FormattableString.Invariant($"1 0 0 1 {from + 40} 24 cm ") + Round(40) + "Q";
            Assert.Equal("", Under("9 9 1 1 re", 0));
            Assert.Equal("ends left from 22 to 27 mm", Under("0.02 22 20 5 re", 0));
            Assert.Equal("", Under("0.2 22 20 5 re", 0)); // that is gone well before it
            Assert.Equal("stops 2 mm left from 22 to 27 mm", Under("-1.75 22 20 5 re", -2));
            Assert.Equal("", Under("-1.5 22 20 5 re", -2));
            // Where it is a bend that comes so near it only touches the line.
            Assert.Equal("touches left from 0 to 50 mm", Under(Circle(-0.02), 0));
            Assert.Equal("", Under(Circle(0.02), 0)); // on the photo's own edge nobody can tell
        }

        /// <summary>32 by 16 dots, the first 8 of each row white, the others red, the colour written for two dots each way together.</summary>
        private const string Coarsely = "/9j/4AAQSkZJRgABAQAAAQABAAD/2wBDAAMCAgMCAgMDAwMEAwMEBQgFBQQEBQoHBwYIDAoMDAsKCwsNDhIQDQ4RDgsLEBYQERMUFRUVDA8XGB" +
            "YUGBIUFRT/2wBDAQMEBAUEBQkFBQkUDQsNFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBT/wAARCAAQACADASIAAhEBAxEB" +
            "/8QAFQABAQAAAAAAAAAAAAAAAAAAAAn/xAAUEAEAAAAAAAAAAAAAAAAAAAAA/8QAFQEBAQAAAAAAAAAAAAAAAAAABgj/xAAcEQABAwUAAAAAAAAAAAAAAAAABgdD" +
            "RYKDwcP/2gAMAwEAAhEDEQA/AKpoHr4IHhajhu0Uyy9QxdAAFlNH/9k=";

        [Fact]
        public void White_beside_a_colour_is_white_though_the_colour_is_written_coarser()
        {
            const string how = "/Width 32 /Height 16 /BitsPerComponent 8 /Filter /DCTDecode /ColorSpace /DeviceRGB";
            Assert.Equal("", Cut(Pictured("q 40 0 0 20 0 10 cm /Photo Do Q", how, Said(Coarsely)))); // white lies at the line
            Assert.Equal("ends", Cut(Pictured("q -40 0 0 20 40 10 cm /Photo Do Q", how, Said(Coarsely)))); // turned over, red does
        }

        [Theory]
        // 200, 40, 90 as red, green and blue; the same as light and two differences; four inks, and those mixed
        [InlineData(0, "", "200 40 90", "0.784 0.157 0.353 rg", true)]
        [InlineData(1, "", "93 126 204", "0.784 0.157 0.353 rg", true)]
        [InlineData(1, "", "200 40 90", "0.784 0.157 0.353 rg", false)]
        [InlineData(null, "", "93 126 204", "0.784 0.157 0.353 rg", true)] // as a rule it is so
        [InlineData(null, "/DecodeParms << /ColorTransform 0 >>", "200 40 90", "0.784 0.157 0.353 rg", true)]
        [InlineData(1, "/DecodeParms << /ColorTransform 0 >>", "93 126 204", "0.784 0.157 0.353 rg", true)] // what it says itself counts
        [InlineData(0, "", "55 215 165 0", "0.216 0.843 0.647 0 k", true)]
        [InlineData(2, "", "93 126 204 0", "0.216 0.843 0.647 0 k", true)] // what is left of each light is ink
        [InlineData(2, "", "93 126 204 255", "0.216 0.843 0.647 1 k", true)]
        [InlineData(null, "", "55 215 165 0", "0.216 0.843 0.647 0 k", true)] // four as a rule aren't mixed
        [InlineData(null, "/DecodeParms << /ColorTransform 1 >>", "93 126 204 0", "0.216 0.843 0.647 0 k", true)]
        [InlineData(null, "/Decode [1 0 1 0 1 0 1 0]", "200 40 90 255", "0.216 0.843 0.647 0 k", true)]
        [InlineData(null, "", "90", "0.353 g", true)]
        [InlineData(null, "/Decode [1 0]", "165", "0.353 g", true)]
        public void A_photo_has_the_colours_it_was_mixed_from(int? way, string how, string square, string colour, bool same)
        {
            var parts = square.Split(' ').Select(byte.Parse).ToArray();
            var space = parts.Length == 1 ? "/DeviceGray" : parts.Length == 3 ? "/DeviceRGB" : "/DeviceCMYK";
            Assert.Equal(same ? "" : "changes", Cut(Pictured("q 40 0 0 20 0 10 cm /Photo Do Q " + colour + " -3 10 3 20 re f",
                Dots(16, 8, "/Filter /DCTDecode /ColorSpace " + space + " " + how), JpegMade.Flat(2, 1, way, parts, parts))));
        }

        [Theory]
        // a black one that ends at the cut line
        [InlineData(0, "/Photo", "ends")]
        [InlineData(0, "/Half gs /Photo", "ends")]
        [InlineData(0, Blue + "/Half gs /Photo", "changes")]
        [InlineData(0, "0.5 g -3 10 3 20 re f /Half gs /Photo", "")] // half of a black is a gray
        [InlineData(0, Blue + "/Dark gs /Photo", "changes")]
        // the mean of a part of a picture is held to a field, or to the paper, less closely than two fields are
        [InlineData(128, "0.6 g -3 10 3 20 re f /Photo", "")]
        [InlineData(128, "0.65 g -3 10 3 20 re f /Photo", "changes")]
        [InlineData(128, "0.6 g -3 10 3 20 re f 0.5 g 0 10 40 20 re f /None gs /Photo", "changes")]
        [InlineData(243, "/Photo", "")]
        [InlineData(230, "/Photo", "ends")]
        // a white one, which hides what is under it unless it only darkens
        [InlineData(255, Blue + "/Photo", "changes")]
        [InlineData(255, Blue + "/None gs /Photo", "")]
        [InlineData(255, Blue + "/Half gs /Photo", "changes")]
        [InlineData(255, Blue + "/Dark gs /Photo", "")]
        // put together by itself, where nothing is under it, it isn't darkened by anything
        [InlineData(255, Blue + "/Dark gs /Photo", "changes", "/I true")]
        [InlineData(255, Blue + "/Dark gs /Photo", "", "/I false")]
        [InlineData(255, Blue + "/Dark gs /Photo", "", "/K true")]
        [InlineData(255, Blue + "/Dark gs /Photo", "changes", "/K true /I true")]
        [InlineData(0, Blue + "0 g -3 10 3 20 re f /Dark gs /Photo", "", "/I true")]
        // dots that are pressed in the colour at hand, all of them or every other one
        [InlineData(255, "1 0 0 0 k /Full", "ends")]
        [InlineData(255, Blue + "0 g /Full", "changes")]
        [InlineData(255, Blue + "1 0.6 0 0 k /Full", "")]
        [InlineData(255, "0 g /Every", "ends")]
        [InlineData(255, "0.5 g -3 10 3 20 re f 0 g /Every", "")]
        [InlineData(255, "0 g -3 10 3 20 re f 0 g /Every", "changes")]
        public void A_picture_is_laid_as_anything_else(int light, string drawing, string told, string how = null)
        {
            foreach (var place in new[] { "40 0 0 20 0 10", "0 20 -40 0 40 10", "0 -20 40 0 0 30", "-40 0 0 -20 40 30" }) // turned to every side
            {
                var shown = System.Text.RegularExpressions.Regex.Replace(drawing, "/(Photo|Full|Every)$", "q " + place + " cm $0 Do Q");
                var made = Card(how == null ? shown : shown.StartsWith(Blue) ? Blue + "/Group Do" : "/Group Do",
                    "/ExtGState << /Half << /ca 0.5 >> /Dark << /BM /Multiply >> /None << /ca 0 >> >> /XObject << /Photo 5 0 R /Full 6 0 R /Every 7 0 R /Group 8 0 R >>");
                made.Stream("/Subtype /Image /ColorSpace /DeviceGray " + Dots(8, 8, ""), Enumerable.Repeat((byte)light, 64).ToArray());
                foreach (var dots in new byte[] { 0, 0x55 }) made.Stream("/Subtype /Image /ImageMask true /Width 16 /Height 16", Enumerable.Repeat(dots, 32).ToArray());
                made.Stream("/Subtype /Form /BBox [-9 -9 99 59] /Group << /S /Transparency " + how + " >>", shown.Replace(Blue, ""));
                Assert.Equal((place, told), (place, Cut(made)));
            }
        }

        [Fact]
        public void A_picture_that_lies_aslant_ends_where_it_is_cut_off()
        {
            // A corner of it lies far out of the page; what is seen of it ends at the cut line, or in the bleed.
            const string aslant = " re W n 40 40 -40 40 20 -20 cm /Photo Do Q";
            Assert.Equal("ends", Cut(Pictured("q 0 10 40 20" + aslant, Dots(8, 8, "/ColorSpace /DeviceGray"), new byte[64])));
            Assert.Equal("short 1 mm", Cut(Pictured("q -1 10 40 20" + aslant, Dots(8, 8, "/ColorSpace /DeviceGray"), new byte[64])));
            Assert.Equal("", Cut(Pictured("q -3 10 40 20" + aslant, Dots(8, 8, "/ColorSpace /DeviceGray"), new byte[64])));
            // White in the half that lies past its middle, which runs aslant from 0, 20.
            var half = Enumerable.Range(0, 64).Select(i => (byte)(i / 8 < 4 ? 255 : 0)).ToArray();
            Assert.Equal("ends left from 10 to 20 mm", Cut(Pictured("q 0 10 40 20 re W n 40 40 -40 40 20 -40 cm /Photo Do Q", Dots(8, 8, "/ColorSpace /DeviceGray"), half)));
        }

        [Fact]
        public void A_picture_stands_as_it_is_written_from_its_top()
        {
            byte[] black = { 0 }, white = { 255 };
            const string how = "/ColorSpace /DeviceGray ", drawn = "q 40 0 0 30 0 10 cm /Photo Do Q";
            Assert.Equal("ends left from 25 to 40 mm", Cut(Pictured(drawn, Dots(8, 16, how + "/Filter /DCTDecode"), JpegMade.Flat(1, 2, null, black, white))));
            Assert.Equal("ends left from 10 to 25 mm", Cut(Pictured(drawn, Dots(8, 16, how + "/Filter /DCTDecode"), JpegMade.Flat(1, 2, null, white, black))));
            Assert.Equal("ends left from 25 to 40 mm", Cut(Pictured(drawn, Dots(1, 16, how),
                Enumerable.Repeat((byte)0, 8).Concat(Enumerable.Repeat((byte)255, 8)).ToArray())));
        }

        [Fact]
        public void Dots_of_half_a_byte_are_each_by_itself()
        {
            // Every other column black, or places in a table by turns: half as much ink wherever one looks.
            PdfMade Striped(string how, byte both) => Pictured("q 40 0 0 20 0 10 cm /Photo Do Q 0.5 g -3 10 3 20 re f",
                "/Width 16 /Height 8 /BitsPerComponent 4 /ColorSpace " + how, Enumerable.Repeat(both, 64).ToArray());
            foreach (var both in new byte[] { 0x0f, 0xf0 }) Assert.Equal("", Cut(Striped("/DeviceGray", both)));
            foreach (var both in new byte[] { 0x12, 0x21 }) Assert.Equal("", Cut(Striped("[/Indexed /DeviceGray 2 <8000FF>]", both)));
            Assert.Equal("changes", Cut(Striped("[/Indexed /DeviceGray 2 <8000FF>]", 0x11)));
            // In colours, a number of a dot in the one byte and the next in the other: 5, 10, 15 of 15 again and again.
            Assert.Equal("", Cut(Pictured("q 40 0 0 20 0 10 cm /Photo Do Q 0.333 0.667 1 rg -3 10 3 20 re f",
                "/Width 16 /Height 8 /BitsPerComponent 4 /ColorSpace /DeviceRGB",
                Enumerable.Range(0, 8 * 24).Select(i => new byte[] { 0x5a, 0xf5, 0xaf }[i % 3]).ToArray())));
        }

        [Fact]
        public void Where_it_covers_may_be_said_in_a_way_that_is_not_followed()
        {
            // Some of its colours left out: whether anything of it lies at the cut line nobody can tell.
            const string drawn = "q 40 0 0 20 0 10 cm /Photo Do Q", how = "/ColorSpace /DeviceGray ", beside = " 0 g -3 10 3 20 re f";
            Assert.Equal("ends", Cut(Pictured(drawn, Dots(8, 8, how), new byte[64])));
            Assert.Equal("", Cut(Pictured(drawn + beside, Dots(8, 8, how), new byte[64])));
            Assert.Equal("may change", Cut(Pictured(drawn, Dots(8, 8, how + "/Mask [0 0]"), new byte[64])));
            Assert.Equal("", Cut(Pictured("q 43 0 0 20 -3 10 cm /Photo Do Q", Dots(8, 8, how + "/Mask [0 0]"), new byte[64])));
            Assert.Equal("may change", Cut(Pictured(drawn + beside, Dots(8, 8, how + "/Mask [0 0]"), new byte[64])));
            // Half of the ground shows through a mask of half light; one packed in a way that isn't opened may let all of it.
            PdfMade Masked(string filter, byte light, string ground = "0 g 0 10 40 20 re f ", byte own = 255)
            {
                var made = Card(ground + drawn + beside, "/XObject << /Photo 5 0 R >>");
                made.Stream("/Subtype /Image /SMask 6 0 R " + Dots(8, 8, how), Enumerable.Repeat(own, 64).ToArray());
                made.Stream("/Subtype /Image " + filter + Dots(8, 8, how), Enumerable.Repeat(light, 64).ToArray());
                return made;
            }
            Assert.Equal("changes", Cut(Masked("", 255)));
            Assert.Equal("changes", Cut(Masked("", 128)));
            Assert.Equal("", Cut(Masked("", 4))); // so little that nobody sees it
            Assert.Equal("", Cut(Masked("/Filter /JBIG2Decode ", 255)));
            Assert.Equal("may change", Cut(Masked("/Filter /JBIG2Decode ", 255, "")));
            Assert.Equal("changes", Cut(Masked("", 128, "", 0))); // half of a black is a gray
            Assert.Equal("", Cut(Masked("", 255, "", 0)));
        }

        [Fact]
        public void A_picture_on_what_nobody_knows_goes_on_with_it()
        {
            // White inside the cut and gray past it, darkening a shade that goes on: the same things lie there on both sides.
            PdfMade Shaded(string how, string place, byte[] dots, byte mask = 255)
            {
                var made = Card("q -3 10 40 20 re W n /Fade sh Q " + how + " q " + place + " cm /Photo Do Q",
                    "/ExtGState << /Dark << /BM /Multiply >> >> /Shading << /Fade << /ColorSpace /DeviceRGB >> >> /XObject << /Photo 5 0 R >>");
                made.Stream("/Subtype /Image /ColorSpace /DeviceGray " + Dots(8 * dots.Length, 1, mask < 255 ? "/SMask 6 0 R" : ""),
                    dots.SelectMany(dot => Enumerable.Repeat(dot, 8)).ToArray());
                made.Stream("/Subtype /Image /ColorSpace /DeviceGray " + Dots(1, 1, ""), new[] { mask });
                return made;
            }
            Assert.Equal("", Cut(Shaded("/Dark gs", "-6 0 0 20 3 10", new byte[] { 255, 128 })));
            Assert.Equal("may change", Cut(Shaded("/Dark gs", "-3 0 0 20 3 10", new byte[] { 128 }))); // it ends there
            // Behind a mask that lets through next to nothing it isn't there.
            Assert.Equal("may change", Cut(Shaded("", "40 0 0 20 0 10", new byte[] { 0 }, 128)));
            Assert.Equal("", Cut(Shaded("", "40 0 0 20 0 10", new byte[] { 0 }, 5)));
        }

        [Fact]
        public void What_is_wrong_with_a_picture_s_mask_is_told_too()
        {
            var made = Card(Blue + "q 20 0 0 10 10 10 cm /Photo Do Q", "/XObject << /Photo 5 0 R >>");
            made.Stream("/Subtype /Image /ColorSpace /DeviceGray /SMask 6 0 R " + Dots(8, 8, ""), new byte[64]);
            made.Stream("/Subtype /Image /ColorSpace /DeviceGray " + Dots(8, 8, ""), new byte[60]);
            Assert.Equal(Harmed + "picture of 20 x 10 mm at 20,15, which breaks off", All(Look(made)));
        }

        [Fact]
        public void A_picture_covers_what_its_mask_lets_it()
        {
            // A black picture as large as the page, clear at its left half: what is under it goes on there.
            PdfMade Masked(string mask, byte left, byte right)
            {
                var made = Card(Blue + "q 90 0 0 50 0 0 cm /Photo Do Q", "/XObject << /Photo 5 0 R >>");
                made.Stream("/Subtype /Image /ColorSpace /DeviceGray " + mask + " " + Dots(2, 1, ""), new byte[2]);
                made.Stream("/Subtype /Image " + (mask.Contains("SMask") ? "/ColorSpace /DeviceGray" : "/ImageMask true").Replace("/ImageMask true", "/ImageMask true /BitsPerComponent 1") +
                            " /Width 16 /Height 1 " + (mask.Contains("SMask") ? "/BitsPerComponent 8" : ""),
                    mask.Contains("SMask") ? Enumerable.Repeat(left, 8).Concat(Enumerable.Repeat(right, 8)).ToArray() : new[] { left, right });
                return made;
            }
            const string half = "right from 0 to 50 mm; bottom from 45 to 90 mm; top from 45 to 90 mm";
            Assert.Equal(Changes + half, All(Look(Masked("/SMask 6 0 R", 0, 255))));
            Assert.Equal(Changes + half, All(Look(Masked("/Mask 6 0 R", 255, 0)))); // there a one is what is left out
            Assert.Equal("", All(Look(Masked("/SMask 6 0 R", 0, 0))));
        }

        [Fact]
        public void Most_ink_is_looked_for_in_pictures_too_and_where_it_is()
        {
            // Every ink full in its left half, whichever way round it is written.
            const string inks = "/Width 32 /Height 16 /BitsPerComponent 8 /ColorSpace /DeviceCMYK /Filter /DCTDecode /Decode [1 0 1 0 1 0 1 0]";
            Assert.Equal("as much as 400 % ink in one place, more than most papers take (300): picture at 12,17",
                All(Shown(inks, Said(InInks)), "notes").Split(new[] { " | " }, StringSplitOptions.None).Last());
            Assert.DoesNotContain("ink", All(Look(Pictured(Blue + "q 20 10 9 10 re W n 20 0 0 10 10 10 cm /Photo Do Q", inks, Said(InInks))), "notes"));
            // In a table of colours.
            Assert.Contains("as much as 360 % ink", All(Shown(Dots(8, 8, "/ColorSpace [/Indexed /DeviceCMYK 1 <00000000 FFFFFF99>]"), Enumerable.Repeat((byte)1, 64).ToArray()), "notes"));
            // One that a pattern is made of is somewhere in what the pattern fills.
            var made = Card("/Pattern cs /Tile scn 20 10 40 20 re f", "/Pattern << /Tile 5 0 R >>");
            made.Stream("/Type /Pattern /PatternType 1 /PaintType 1 /BBox [0 0 9 9] /XStep 9 /YStep 9 /Resources << /XObject << /Photo 6 0 R >> >>", "q 9 0 0 9 0 0 cm /Photo Do Q");
            made.Stream("/Subtype /Image " + Dots(8, 8, "/ColorSpace /DeviceCMYK"), Enumerable.Repeat(new byte[] { 255, 255, 255, 153 }, 64).SelectMany(one => one).ToArray());
            Assert.Contains("as much as 360 % ink in one place, more than most papers take (300): picture at 40,20", All(Look(made), "notes"));
        }

        [Fact]
        public void Dots_of_any_size_and_order_look_the_same()
        {
            // Gray at the left of the card, white at the right: in 1, 2, 4, 8 and 16 bits, in a table, the other way round.
            string Told(string how, byte[] row) => All(Look(Pictured("q 90 0 0 50 0 0 cm /Photo Do Q", "/Width 16 /Height 2 " + how, row.Concat(row).ToArray())));
            byte[] Row(int bytes, byte left, byte right) => Enumerable.Repeat(left, bytes / 2).Concat(Enumerable.Repeat(right, bytes / 2)).ToArray();
            const string half = Ends + "left from 0 to 50 mm; bottom from 0 to 45 mm; top from 0 to 45 mm";
            foreach (var (how, row) in new[]
                     {
                         ("/ColorSpace /DeviceGray /BitsPerComponent 1", Row(2, 0x55, 0xff)), ("/ColorSpace /DeviceGray /BitsPerComponent 2", Row(4, 0x55, 0xff)),
                         ("/ColorSpace /DeviceGray /BitsPerComponent 4", Row(8, 0x77, 0xff)), ("/ColorSpace /DeviceGray /BitsPerComponent 8", Row(16, 0x77, 0xff)),
                         ("/ColorSpace /DeviceGray /BitsPerComponent 16", Row(32, 0x77, 0xff)), ("/ColorSpace /DeviceGray /BitsPerComponent 8 /Decode [1 0]", Row(16, 0x77, 0)),
                         ("/ColorSpace /DeviceRGB /BitsPerComponent 8", Row(48, 0x77, 0xff)), ("/ColorSpace /DeviceCMYK /BitsPerComponent 8", Row(64, 0x77, 0)),
                         ("/ColorSpace [/Indexed /DeviceRGB 2 <000000 FFFFFF 123456>] /BitsPerComponent 4", Row(8, 0x22, 0x11)),
                         ("/ColorSpace [/Indexed /DeviceGray 1 <22FF>] /BitsPerComponent 1", Row(2, 0, 0xff))
                     })
                Assert.Equal(half, Told(how, row));
        }
    }
}
