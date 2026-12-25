using System;
using System.Linq;
using System.Text.RegularExpressions;
using CorelMcp.Host;
using CorelMcp.Json;
using Xunit;

namespace CorelMcpHost.Tests
{
    /// <summary>How much ink comes together where things are printed over one another.</summary>
    public sealed class PdfSumTests : PdfTests
    {
        /// <summary>Cyan, magenta and yellow all over the card, 80 or 90 % of each; and a place on it, with its middle at 40,25.</summary>
        private const string Field = "0.8 0.8 0.8 0 k -3 -3 96 56 re f ", More = "0.9 0.9 0.9 0 k -3 -3 96 56 re f ", There = " 20 10 40 30 re f ";
        private const string Black = "0 0 0 1 k" + There;

        private const string Settings = "/Over << /op true /OPM 1 >> /Old << /op true >> /Lines << /OP true /op false /OPM 1 >> " +
                                        "/Half << /BM /Multiply /ca 0.5 >> /Dark << /BM /Multiply >> /Light << /BM /Screen >> ";

        /// <summary>A profile of four inks, a colour that goes by it, inks by their names, and what makes a colour of these.</summary>
        private const string Spaces = "/ColorSpace << /Own [/ICCBased 5 0 R] /K [/Separation /Black /DeviceCMYK 6 0 R] /Red [/Separation /Red /DeviceCMYK 6 0 R] " +
                                      "/Two [/DeviceN [/Yellow /Red] /DeviceCMYK 7 0 R] /All [/Separation /All /DeviceCMYK 6 0 R] >> ";

        /// <summary>How much ink is told of, %, and where; nothing: no more than most papers take. The streams that follow it begin with 8.</summary>
        private string Ink(string drawing, string settings = "", string resources = "", params (string dict, string data)[] streams)
        {
            var made = Card(drawing, "/ExtGState << " + Settings + settings + ">> " + Spaces + resources);
            made.Stream("/N 4", "");
            made.Stream("/FunctionType 4 /Domain [0 1] /Range [0 1 0 1 0 1 0 1]", "{0 0 0 4 -1 roll}");
            made.Stream("/FunctionType 4 /Domain [0 1 0 1] /Range [0 1 0 1 0 1 0 1]", "{pop 0 0 0 4 -1 roll}");
            foreach (var (dict, data) in streams) made.Stream(dict, data);
            return Ink(Look(made));
        }

        private static string Ink(JsonObject said)
        {
            var told = Regex.Match(All(said, "notes"), @"as much as (\d+) % ink in one place, more than most papers take \(300\): (.*?)( \||$)");
            return told.Success ? told.Groups[1].Value + " " + told.Groups[2].Value.Replace("things printed over each other", "over") : "";
        }

        [Theory]
        [InlineData("/Over gs " + Black, "340 over at 40,25")]
        [InlineData(Black, "")] // it takes out what lies under it
        [InlineData("/Old gs " + Black, "")] // so does a colour of the four inks where the page doesn't say otherwise
        [InlineData("/Over gs 0.5 0 0 1 k" + There, "310 over at 40,25")] // an ink it has takes the place of the same one
        [InlineData("/Over gs 0 g" + There, "")] // black as light takes them all out
        [InlineData("/Over gs 0 0 0 rg" + There, "")]
        [InlineData("/Over gs /Own cs 0 0 0 1 scn" + There, "")] // so may one that goes by a profile
        [InlineData("/Over gs 0 0 0 0 k" + There, "")]
        [InlineData("/Lines gs " + Black, "")] // that is only for lines
        [InlineData("/Lines gs 0 0 0 1 K 10 w 20 25 m 60 25 l S", "340 over at 40,25")]
        [InlineData("/K cs 1 scn" + There, "")]
        [InlineData("/Old gs /K cs 1 scn" + There, "340 over at 40,25")] // of the other three it says nothing
        [InlineData("/Old gs /K cs 0 scn" + There, "")]
        [InlineData("/Old gs /Red cs 1 scn" + There, "")] // how much an ink of its own adds isn't told
        [InlineData("/Old gs /Two cs 1 1 scn" + There, "")] // more yellow: 260
        [InlineData("/Old gs /Two cs 1 1 scn" + There + "/K cs 1 scn" + There, "360 over at 40,25")]
        [InlineData("/Old gs /All cs 1 scn" + There, "")] // told by itself
        public void What_prints_over_something_adds_its_ink(string drawing, string told)
        {
            Assert.Equal(told, Ink(Field + drawing));
        }

        [Theory]
        [InlineData("/Dark gs 0.5 0.5 0.5 0.5 k" + There, "320 over at 40,25")] // 0.8 and a half of what was left, three times
        [InlineData("/Dark gs " + Black, "340 over at 40,25")]
        [InlineData("/Dark gs 0 g" + There, "340 over at 40,25")]
        [InlineData("/Dark gs 0 0 0 rg" + There, "")] // how much ink that will be nobody knows
        [InlineData("/Dark gs 0 0 0 0 k" + There, "")]
        [InlineData("/Dark gs " + Black + "/Light gs 0.9 0.9 0.9 0.5 k" + There, "")] // it lightens again
        [InlineData("q /Dark gs " + Black + "Q 0 0 0 0 k" + There, "")] // covered after all
        [InlineData("q /Dark gs " + Black + "Q 0 0 0 0 k 20 10 38 30 re f", "")] // but for less than is told
        [InlineData("q /Dark gs " + Black + "Q 0 0 0 0 k 20 10 36 30 re f", "340 over at 58,25")]
        [InlineData("/Way gs 0.3 0.9 0.9 0.6 k" + There, "320 over at 40,25", "/BM /Darken")]
        [InlineData("/Way gs 0.9 0.9 0.9 0.2 k" + There, "", "/BM /Lighten")]
        [InlineData("/Way gs 0.9 0.9 0.9 1 k" + There, "", "/BM /Difference")] // what a press makes of that nobody can tell
        [InlineData("/Way gs 0.9 0.9 0.9 1 k" + There, "", "/BM /Luminosity")]
        [InlineData("/Way gs 0.9 0.9 0.9 0 k" + There, "", "/BM /HardLight")] // 0.96 each
        [InlineData("/Way gs 0.9 0.9 0.9 0.8 k" + There, "348 over at 40,25", "/BM /HardLight")] // and 0.6 on nothing
        public void What_is_laid_so_that_it_darkens_adds_some(string drawing, string told, string way = "")
        {
            Assert.Equal(told, Ink(Field + drawing, "/Way << " + way + " >> "));
        }

        /// <summary>An ink that is left as it is counts as one of what is laid (ISO 32000, 11.7.4.5), so that it is laid on itself.</summary>
        [Theory]
        [InlineData("/Way gs 0 0 0 1 k", "/BM /Multiply /OP true /OPM 1", "388 over at 40,25")] // 0.96 of each of the three
        [InlineData("/Way gs 0 0 0 1 k", "/BM /Multiply /OP true", "340 over at 40,25")]
        [InlineData("/Way gs 0.5 0 0 1 k", "/BM /Multiply /OP true /OPM 1", "382 over at 40,25")]
        [InlineData("/Way gs 0 0 0 1 k", "/BM /Darken /OP true /OPM 1", "340 over at 40,25")]
        [InlineData("/Way gs 0 0 0 1 k", "/BM /ColorBurn /OP true /OPM 1", "400 over at 40,25", "0.8 0.8 0.8 0.5 k -3 -3 96 56 re f ")]
        [InlineData("/Way gs /K cs 1 scn", "/BM /Multiply /OP true", "388 over at 40,25")] // of the three it says nothing
        [InlineData("/Way gs /K cs 1 scn", "/BM /Multiply", "340 over at 40,25")] // and has none of them
        [InlineData("/Way gs 0 g", "/BM /Multiply /OP true /OPM 1", "340 over at 40,25")]
        [InlineData("/Way gs 0 0 0 1 k", "/BM /Multiply /OP true /OPM 1 /ca 0.5", "314 over at 40,25")] // half of the way to 0.96, and half a black
        [InlineData("/Way gs 0 0 0 1 k", "/BM /Multiply /OP true /OPM 1", "352 over at 40,25", "0.6 0.6 0.6 0 k -3 -3 96 56 re f ")] // without that no more than 280
        public void What_is_left_is_darkened_by_itself(string laid, string way, string told, string under = Field)
        {
            Assert.Equal(told, Ink(under + laid + There, "/Way << " + way + " >> "));
        }

        [Theory]
        [InlineData("20 10 2.8 30 re f", "")] // narrower than is looked at
        [InlineData("20 10 4 30 re f", "340 over at 22,25")]
        [InlineData("89 10 10 30 re f", "")] // the rest is cut off
        [InlineData("86.5 10 10 30 re f", "340 over at 88,25")]
        [InlineData("20 10 m 60 10 l 60 40 l h f", "340 over at 47,20")]
        [InlineData("20 10 40 30 re 22 12 36 26 re f*", "")] // nothing of it is as wide
        [InlineData("20 10 40 30 re 22 12 32 26 re f*", "340 over at 57,25")]
        [InlineData("20 10 40 30 re 22 12 32 26 re f", "340 over at 40,25")]
        [InlineData("q 50 0 30 30 re W n 20 10 40 30 re f Q", "340 over at 55,20")] // of what is seen of it
        [InlineData("q 50 0 m 80 0 l 80 30 l h W n 50 0 m 50 30 l 80 30 l h W n 20 10 40 30 re f Q", "")]
        [InlineData("q 50 0 m 80 0 l 80 30 l 50 30 l h W n 50 0 m 50 30 l 58 30 l 58 0 l h W n 20 10 40 30 re f Q", "340 over at 54,20")]
        public void It_counts_where_both_are(string drawing, string told)
        {
            Assert.Equal(told, Ink(Field + "/Over gs 0 0 0 1 k " + drawing));
        }

        private const string Form = "/Type /XObject /Subtype /Form /BBox [0 0 300 200] ";

        /// <summary>A drawing in the drawing, laid as one.</summary>
        [Theory]
        [InlineData("/Dark gs", "/S /Transparency", "340 over at 40,25")]
        [InlineData("/Over gs", "/S /Transparency /I true", "")] // it is over nothing in there, and hides the rest
        [InlineData("/Over gs", "/S /Transparency", "340 over at 40,25")]
        [InlineData("/Over gs", "", "340 over at 40,25")]
        [InlineData("/Half gs", "/S /Transparency /I true", "")] // 290
        [InlineData("/Half gs", "/S /Transparency /I true", "320 over at 40,25", More)]
        [InlineData("/Seen gs", "/S /Transparency", "", More)] // a half of what is over it: 0.9 and 0.5 of black; its own way there is as a rule
        public void Things_laid_as_one(string how, string group, string told, string under = Field)
        {
            Assert.Equal(told, Ink(under + how + " /Form Do", "/Seen << /ca 0.5 >> ", "/XObject << /Form 8 0 R >> ",
                (Form + "/Group << " + group + " >>", Black)));
        }

        [Theory]
        [InlineData("/S /Transparency", "320 over at 40,25")] // each is over all that lies there: 0.9 as well, and all of the black, of that a half
        [InlineData("/S /Transparency /I true", "")]
        [InlineData("/S /Transparency /K true", "")] // the second takes the place of the first
        public void Things_that_mix_in_a_drawing_that_is_laid_as_one(string group, string told)
        {
            Assert.Equal(told, Ink(More + "/Seen gs /Form Do", "/Seen << /ca 0.5 >> ", "/XObject << /Form 8 0 R >> ",
                (Form + "/Group << " + group + " >> /Resources << /ExtGState << /Dark << /BM /Multiply >> >> >>",
                 "/Dark gs 0 0 0 1 k" + There + "0 0 0 0 k" + There)));
        }

        /// <summary>A mask that lets through what it has in it, by its light or by how much it covers.</summary>
        [Theory]
        [InlineData("/Luminosity", "1 g 0 0 90 50 re f", "340 over at 40,25")]
        [InlineData("/Luminosity", "0.7 g 0 0 90 50 re f", "310 over at 40,25")]
        [InlineData("/Luminosity", "0.3 g 0 0 90 50 re f", "")]
        [InlineData("/Luminosity", "1 g 30 0 90 50 re f", "340 over at 45,25")] // it lies on black
        [InlineData("/Luminosity", "1 g 0 0 90 50 re f 0 g 20 10 20 40 re f", "340 over at 50,25")]
        [InlineData("/Luminosity", "1 0.5 0 rg 0 0 90 50 re f", "")] // 0.3 and a half of 0.59
        [InlineData("/Luminosity", "0 1 1 rg 0 0 90 50 re f", "310 over at 40,25")]
        [InlineData("/Luminosity", "/Pattern cs /Tiles scn 0 0 90 50 re f", "")] // nobody can tell how light that is
        [InlineData("/Luminosity", "/Pattern cs /Tiles scn 0 0 90 50 re f 1 g 0 0 90 50 re f", "340 over at 40,25")]
        [InlineData("/Luminosity", "/Pattern cs /Tiles scn 0 0 40 50 re f 1 g 40 0 50 50 re f", "340 over at 50,25")]
        [InlineData("/Alpha", "0 g 0 0 90 50 re f", "340 over at 40,25")]
        [InlineData("/Alpha", "/Seen gs 0 g 0 0 90 50 re f", "")]
        [InlineData("/Alpha", "/Seen gs 0 g 0 0 90 50 re f 30 0 60 50 re f", "315 over at 45,25")] // a half, and a half of the rest
        [InlineData("/Alpha", "", "")]
        public void Seen_through_a_mask(string kind, string mask, string told)
        {
            (string dict, string data)[] streams =
            {
                (Form + "/Group << /S /Transparency /CS /DeviceRGB >> /Resources << /ExtGState << /Seen << /ca 0.5 >> >> /Pattern << /Tiles 9 0 R >> >>", mask),
                ("/PatternType 1 /PaintType 1 /TilingType 1 /BBox [0 0 5 5] /XStep 9 /YStep 9 /Resources << >>", "1 g 0 0 5 5 re f")
            };
            var masked = "/Masked << /BM /Multiply /SMask << /S " + kind + " /G 8 0 R >> >> ";
            Assert.Equal(told, Ink(Field + "/Masked gs " + Black, masked, "", streams));
            // And where nobody knows what becomes of it, the least that can.
            if (told.StartsWith("340")) Assert.Equal("", Ink(Field + "/Masked gs " + Black, masked.Replace("/G 8", "/TR 99 0 R /G 8"), "", streams));
        }

        [Fact]
        public void One_mask_for_several_things()
        {
            const string masked = "/Masked << /BM /Multiply /SMask << /S /Luminosity /G 8 0 R >> >> ";
            var mask = (Form + "/Group << /S /Transparency /CS /DeviceGray >>", "1 g 0 0 45 50 re f 0.8 g 45 0 45 50 re f");
            Assert.Equal("320 over at 58,26", Ink(Field + "/Masked gs 0 0 0 0.6 k 10 10 10 10 re f 0 0 0 1 k 50 20 16 12 re f 0 0 0 0.6 k 30 30 10 10 re f", masked, "", mask));
            Assert.Equal("", Ink(Field + "/Masked gs 0 0 0 0.6 k 10 10 10 10 re f 0 0 0 0.7 k 50 20 16 12 re f 0 0 0 0.6 k 30 30 10 10 re f", masked, "", mask));
        }

        [Fact]
        public void A_mask_that_is_seen_through_itself_ends()
        {
            var masked = "/Masked << /BM /Multiply /SMask << /S /Luminosity /G 8 0 R >> >> ";
            Ink(Field + "/Masked gs " + Black, masked, "", (Form + "/Group << /S /Transparency /CS /DeviceGray >> /Resources << /ExtGState << " + masked + ">> >>",
                "/Masked gs 1 g 0 0 90 50 re f"));
        }

        /// <summary>Two halves, side by side: how much of each of its inks a picture of 16 x 16 dots has there.</summary>
        private static string Halves(string left, string right)
        {
            return string.Concat(Enumerable.Range(0, 32).Select(half => string.Concat(Enumerable.Repeat(half % 2 == 0 ? left : right, 8)))) + ">";
        }

        private const string Photo = "/Type /XObject /Subtype /Image /Width 16 /Height 16 /BitsPerComponent 8 /Filter /ASCIIHexDecode ";

        [Theory]
        // under something
        [InlineData("/DeviceCMYK", "CCCCCC00", "CCCC0000", "", "q 80 0 0 40 5 5 cm /Photo Do Q /Over gs 0 0 0 1 k 10 10 70 30 re f", "340 over at 27,25")]
        [InlineData("/DeviceCMYK", "CCCCCC00", "CCCC0000", "", "q 80 0 0 40 5 5 cm /Photo Do Q 0 0 0 1 k 10 10 70 30 re f", "")]
        [InlineData("[/DeviceN [/Yellow /Cyan /Red /Magenta] /DeviceCMYK 7 0 R]", "CCCC00CC", "CCCC0000", "", "q 80 0 0 40 5 5 cm /Photo Do Q /Over gs " + Black, "340 over at 32,25")]
        [InlineData("[/Indexed /DeviceCMYK 1 <00000000CCCCCC00>]", "01", "00", "", "q 80 0 0 40 5 5 cm /Photo Do Q /Over gs " + Black, "340 over at 32,25")]
        // over something
        [InlineData("/DeviceGray", "FF", "00", "", Field + "/Dark gs q 80 0 0 40 5 5 cm /Photo Do Q", "340 over at 65,25")]
        [InlineData("/DeviceGray", "FF", "00", "", Field + "/Over gs q 80 0 0 40 5 5 cm /Photo Do Q", "")] // it takes the others out
        [InlineData("[/Separation /Black /DeviceCMYK 6 0 R]", "FF", "00", "", Field + "/Over gs q 80 0 0 40 5 5 cm /Photo Do Q", "340 over at 25,25")]
        [InlineData("[/Separation /Red /DeviceCMYK 6 0 R]", "FF", "00", "", Field + "/Over gs q 80 0 0 40 5 5 cm /Photo Do Q", "")]
        [InlineData("/DeviceCMYK", "000000FF", "00000000", "", Field + "/Over gs q 80 0 0 40 5 5 cm /Photo Do Q", "")] // that is for plain colours only
        [InlineData("/DeviceRGB", "000000", "FFFFFF", "", Field + "/Dark gs q 80 0 0 40 5 5 cm /Photo Do Q", "")]
        // with a mask of its own, that lets the right half through
        [InlineData("/DeviceGray", "00", "00", "/SMask 9 0 R", Field + "/Dark gs q 80 0 0 40 5 5 cm /Photo Do Q", "340 over at 65,25")]
        [InlineData("/DeviceCMYK", "FFFFFFFF", "33333333", "/SMask 9 0 R", "q 80 0 0 40 5 5 cm /Photo Do Q", "")] // what is hidden isn't printed
        [InlineData("/DeviceCMYK", "FFFFFFFF", "FFFFFFFF", "/SMask 9 0 R", "q 80 0 0 40 5 5 cm /Photo Do Q", "400 over at 65,25")]
        [InlineData("/DeviceCMYK", "FFFFFFFF", "FFFFFFFF", "/Mask [0 0 0 0 0 0 0 0]", "q 80 0 0 40 5 5 cm /Photo Do Q", "")] // nobody can tell where
        [InlineData("/DeviceCMYK", "FFFFFFFF", "FFFFFFFF", "", "q 80 0 0 40 5 5 cm /Photo Do Q", "400 picture at 45,25")]
        public void Pictures(string space, string left, string right, string more, string drawing, string told)
        {
            var said = Ink(drawing, "", "/XObject << /Photo 8 0 R >> ", (Photo + "/ColorSpace " + space + " " + more, Halves(left, right)),
                (Photo + "/ColorSpace /DeviceGray", Halves("00", "FF")));
            Assert.Equal(told, told.Contains("picture") ? Regex.Replace(said, @"at \d+,\d+", "at 45,25") : said);
        }

        [Fact]
        public void A_picture_that_only_says_where_a_colour_is()
        {
            var stencil = (Photo.Replace("8 /Filter", "1 /ImageMask true /Filter"), string.Concat(Enumerable.Repeat("FF00", 16)) + ">"); // a nought is pressed
            Assert.Equal("340 over at 65,25", Ink(Field + "/Over gs 0 0 0 1 k q 80 0 0 40 5 5 cm /Photo Do Q", "", "/XObject << /Photo 8 0 R >> ", stencil));
            Assert.Equal("", Ink(Field + "/Over gs 0 0 0 0.5 k q 80 0 0 40 5 5 cm /Photo Do Q", "", "/XObject << /Photo 8 0 R >> ", stencil));
        }

        /// <summary>From nothing on the left to so much on the right, from 5 to 85 mm.</summary>
        private static string Shade(string to, string space = "/DeviceCMYK", string more = "")
        {
            return "/Shading << /Go << /ShadingType 2 /ColorSpace " + space + " /Coords [5 0 85 0] /Function << /FunctionType 2 /Domain [0 1] /N 1 /C0 [" +
                   Regex.Replace(to, @"[\d.]+", "0") + "] /C1 [" + to + "] >> " + more + " >> >> ";
        }

        [Fact]
        public void Gradients()
        {
            // 300 % and more from where it has two thirds of its ink on: 58 mm; the most is where it ends, the last three places of it.
            Assert.Equal("391 over at 83,25", Ink("q 5 5 80 40 re W n /Go sh Q /Over gs 0 0 0 1 k 5 5 80 40 re f", "", Shade("1 1 1 0")));
            Assert.Equal("337 over at 83,25", Ink(Field + "/Dark gs q 5 5 80 40 re W n /Go sh Q", "", Shade("0 0 0 1")));
            Assert.Equal("337 over at 83,25", Ink(Field + "/Old gs q 5 5 80 40 re W n /Go sh Q", "", Shade("1", "/K")));
            Assert.Equal("", Ink(Field + "/Over gs q 5 5 80 40 re W n /Go sh Q", "", Shade("0 0 0 1"))); // that is for plain colours only
            Assert.Equal("337 over at 83,25", Ink(Field + "/Dark gs q 5 5 80 40 re W n /Go sh Q", "", Shade("1", "/DeviceGray").Replace("/C0 [0] /C1 [1]", "/C0 [1] /C1 [0]")));
        }

        [Fact]
        public void What_is_seen_only_in_part_has_only_a_part_of_its_ink()
        {
            const string Rich = "1 1 1 1 k";
            Assert.Equal("400 shape of 40 x 30 mm at 40,25", Ink(Rich + There));
            Assert.Equal("", Ink("/Seen gs " + Rich + There, "/Seen << /ca 0.5 >> "));
            Assert.Equal("", Ink("/Seen gs " + Rich + " BT /F 9 Tf 20 20 Td (a) Tj ET", "/Seen << /ca 0.7 >> ", "/Font << /F << /Type /Font /Subtype /Type1 /BaseFont /Helvetica >> >> "));
            Assert.Equal("320 shape of 40 x 30 mm at 40,25", Ink("/Seen gs " + Rich + There, "/Seen << /ca 0.8 >> "));
            Assert.Equal("320 over at 40,25", Ink(Field + "/Seen gs " + Rich + There, "/Seen << /ca 0.5 >> ")); // a half of each
            var masked = "/Masked << /SMask << /S /Luminosity /G 8 0 R >> >> ";
            var mask = (Form + "/Group << /S /Transparency /CS /DeviceGray >>", "0.5 g 0 0 40 50 re f 0.8 g 40 0 50 50 re f");
            Assert.Equal("320 over at 50,25", Ink("/Masked gs " + Rich + There, masked, "", mask));
        }

        [Fact]
        public void What_nobody_can_tell_counts_as_nothing()
        {
            const string tiles = "/PatternType 1 /PaintType 1 /TilingType 1 /BBox [0 0 5 5] /XStep 5 /YStep 5 /Resources << >>";
            // A pattern hides what lies under it as far as is known here.
            Assert.Equal("", Ink(Field + "/Pattern cs /Tiles scn" + There + "/Over gs " + Black, "", "/Pattern << /Tiles 8 0 R >> ", (tiles, "0.8 0.8 0.8 0 k 0 0 5 5 re f")));
            Assert.Equal("", Ink(Field + "1 0 0 rg" + There + "/Over gs " + Black));
            Assert.Equal("340 over at 40,25", Ink(Field + "BT /F 40 Tf 1 g 20 20 Td (M) Tj ET /Over gs " + Black, "", "/Font << /F << /Type /Font /Subtype /Type1 /BaseFont /Helvetica >> >> "));
        }

        [Fact]
        public void Where_too_much_lies_one_over_the_other_that_is_told()
        {
            const string more = "more lies one over the other on it than is added up here, so how much ink comes together there isn't known";
            string Heap(int count, string one) => All(Look(Card(Field + string.Concat(Enumerable.Repeat(one, count)) + "/Dark gs 0 0 0 1 k " + one, "/ExtGState << " + Settings + ">> ")), "notes");
            // It is looked at in 4500 places of the card.
            Assert.Contains(more, Heap(12000, "0 0 90 50 re f "));
            Assert.Contains("as much as 340 % ink", Heap(1000, "0 0 90 50 re f "));
        }

        [Fact]
        public void The_page_is_told_and_nothing_twice()
        {
            var made = Card(Field + "/Over gs " + Black + "/Lost gs /Lost Do", "/ExtGState << " + Settings + ">> ", pages: 2);
            var said = Look(made);
            Assert.StartsWith("340 over at 40,25 on page ", Ink(said));
            Assert.Contains("a setting that isn't in the file (2)", All(said)); // once on each of them, though they are gone through again
        }

        [Fact]
        public void A_large_page_is_looked_at_in_places_farther_apart()
        {
            foreach (var (drawn, told) in new[] { ("500 500 2000 1000 re f", "340 over at 1501,998"), ("500 500 5 5 re f 2500 1500 5 5 re f", "") })
            {
                var made = Card("0.8 0.8 0.8 0 k 0 0 3000 2000 re f /Over gs 0 0 0 1 k " + drawn, "/ExtGState << " + Settings + ">> ", 0,
                    "/MediaBox [0 0 " + Points(3000, 2000) + "]");
                Assert.Equal(told, Ink(Look(made)));
            }
        }
    }
}
