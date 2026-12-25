using System;
using System.Linq;
using CorelMcp.Host;
using CorelMcp.Json;
using Xunit;

namespace CorelMcpHost.Tests
{
    /// <summary>Letters that are drawings in the file (Type 3): those with colours of their own, and those in the text's.</summary>
    public sealed class PdfLetterTests : PdfTests
    {
        private const string Red = "1 0 0 rg 0 0 6 6 re f";

        /// <summary>A card with a font of its own, whose letters a and b are these: 10 and 20 wide in a space in which 10 are as large as the font.</summary>
        private static PdfMade Lettered(string text, string a, string b = "20 0 d0", string more = "", string resources = "")
        {
            var made = Card("0 0 0 1 k BT /Own 10 Tf " + text + " ET", "/Font << /Own 5 0 R /In 9 0 R >> " + resources);
            made.Add("<< /Type /Font /Subtype /Type3 /Name /Signs /FontBBox [0 0 0 0] /FontMatrix [0.1 0 0 0.1 0 0] /FirstChar 97 /Widths [10 20 10] " +
                     "/Encoding << /Differences [97 /one /two /three] >> /CharProcs << /one 6 0 R /two 7 0 R >> " + more + " >>");
            made.Stream("", a);
            made.Stream("", b);
            made.Stream("/Subtype /Image /Width 2 /Height 4 /BitsPerComponent 8 /ColorSpace /DeviceRGB", new string('p', 24));
            made.Add("<< /Subtype /TrueType /BaseFont /ABCDEF+Letters /FirstChar 1 /Widths [500 500] /FontDescriptor << /FontFile2 10 0 R >> >>");
            made.Stream("", "letters");
            return made;
        }

        private string Told(PdfMade made, string colors = "gray")
        {
            const string before = "not everything is ";
            var said = All(Look(made, new PdfPlan { Colors = colors }));
            return said.StartsWith(before) ? said.Substring(before.Length) : said;
        }

        [Fact]
        public void A_letter_with_colours_of_its_own_is_told_by_them_and_where_it_is()
        {
            // The first one's space begins at 10, 20, the other one's after 10 more.
            var said = Look(Lettered("10 20 Td (ab) Tj", "10 0 d0 " + Red, "20 0 d0 1 0 0 0 k 2 0 6 6 re f"));
            Assert.Equal("rgb 1, cmyk 1", Inks(said)); // and nothing is as black as the text would be
            Assert.Equal(new[] { "Signs" }, ((JsonArray)said["fonts"]).Select(one => one.AsString()));
            Assert.Equal("gray: rgb text at 13,23; cmyk text at 25,23", Told(Lettered("10 20 Td (ab) Tj", "10 0 d0 " + Red, "20 0 d0 1 0 0 0 k 2 0 6 6 re f")));
        }

        [Theory]
        [InlineData("10 20 Td (aa) Tj", "13,23; rgb text at 23,23")]
        [InlineData("2 Tc 10 20 Td (aa) Tj", "13,23; rgb text at 25,23")]
        [InlineData("10 20 Td [(a) -400 (a)] TJ", "13,23; rgb text at 27,23")]
        [InlineData("200 Tz 1 Tc 10 20 Td (aa) Tj", "16,23; rgb text at 38,23")] // twice as wide, and what is between them too
        [InlineData("4 Ts 10 20 Td (a) Tj", "13,27")]
        [InlineData("0 2 -2 0 40 20 Tm (a) Tj", "34,26")] // upright, twice as large
        [InlineData("/Own 20 Tf 10 20 Td (a) Tj", "16,26")]
        [InlineData("10 20 Td (a) Tj 30 0 Td (a) Tj", "13,23; rgb text at 43,23")]
        public void It_lies_where_the_text_has_it(string text, string places)
        {
            Assert.Equal("gray: rgb text at " + places, Told(Lettered(text, "10 0 d0 " + Red)));
        }

        [Fact]
        public void A_letter_in_the_colour_of_the_text_has_no_other()
        {
            Assert.Equal("cmyk 1", Inks(Look(Lettered("10 20 Td (a) Tj", "10 0 0 0 6 6 d1 " + Red))));
            Assert.Equal("cmyk 1, rgb 1", Inks(Look(Lettered("10 20 Td (ab) Tj", "10 0 0 0 6 6 d1 " + Red, "20 0 d0 " + Red)))); // each as it is
            Assert.Equal("cmyk 1", Inks(Look(Lettered("10 20 Td (a) Tj", "10 0 d0 0 0 6 6 re f")))); // it takes the text's where it names none
            Assert.Equal("cmyk 1", Inks(Look(Lettered("10 20 Td (c) Tj", "")))); // its drawing isn't there
            Assert.Equal("cmyk 1", Inks(Look(Lettered("10 20 Td (d) Tj", "")))); // nor has it a name
        }

        [Theory]
        [InlineData("10 0 d0")]
        [InlineData("10 0 0 0 6 6 d1")]
        [InlineData("")]
        public void One_with_nothing_in_it_is_a_blank(string letter)
        {
            Assert.Equal("nothing is drawn on it", All(Look(Lettered("10 20 Td (aa) Tj", letter))));
        }

        [Fact]
        public void A_picture_in_a_letter_is_one()
        {
            const string shown = "10 0 d0 q 20 0 0 40 0 0 cm /Photo Do Q", photo = "/XObject << /Photo 8 0 R >>";
            void Is(PdfMade made)
            {
                var said = Look(made, new PdfPlan { Colors = "cmyk", Dpi = 200 });
                Assert.Equal("not everything is cmyk: rgb picture of 20 x 40 mm at 20,20 | " +
                             "pictures of less than 200 dots an inch as large as they are printed: 3, picture of 20 x 40 mm at 20,20", All(said));
                Assert.Equal((1, 3), (said["pictures"].Value<int>(), said["lowestDpi"].Value<int>()));
            }
            Is(Lettered("10 0 Td (a) Tj", shown, more: "/Resources << " + photo + " >>")); // what is in it is found in the font
            Is(Lettered("10 0 Td (a) Tj", shown, resources: photo)); // or else on the page
            Assert.Contains("a picture that isn't in the file", All(Look(Lettered("10 0 Td (a) Tj", shown, more: "/Resources << >>", resources: photo))));
            // A form filled with one colour is a letter as any other, however few dots it has.
            var stencil = Look(Lettered("10 0 Td (a) Tj", "10 0 d0 q 20 0 0 20 0 0 cm BI /W 4 /H 4 /IM true ID 0000 EI Q"));
            Assert.Equal(("cmyk 1", null, null), (Inks(stencil), stencil["pictures"], stencil["lowestDpi"]));
        }

        [Fact]
        public void It_is_text_all_the_same()
        {
            Assert.Equal("it still has text, not curves: in Signs", All(Look(Lettered("10 20 Td (a) Tj", "10 0 d0 " + Red), new PdfPlan { Curves = true })));
            // Nobody expects it to go on into the bleed, or not to.
            var said = Look(Lettered("-3 20 Td (a) Tj 87 0 Td (a) Tj 0 10 Td (a) Tj", "10 0 d0 " + Red + " 2 w 0 3 m 6 3 l S"), new PdfPlan { Bleed = 3 });
            Assert.Equal("", All(said));
            Assert.Contains("text that lies on the cut line, or hard by it: text at 1,23; text at 87,23; text at 87,33", All(said, "notes"));
            // Neither shown nor drawn round: nothing of it is printed.
            Assert.Equal("nothing is drawn on it", All(Look(Lettered("3 Tr 10 20 Td (a) Tj", "10 0 d0 " + Red))));
        }

        [Fact]
        public void One_that_shows_itself_ends_there()
        {
            // The first shows the other one, which shows the first.
            const string shows = "10 0 d0 0 1 0 rg 0 0 3 3 re f BT /Own 10 Tf ";
            Assert.Equal("rgb 2", Inks(Look(Lettered("10 20 Td (a) Tj", shows + "(b) Tj ET", shows + "(a) Tj ET"))));
        }

        [Fact]
        public void Text_within_a_letter_has_a_font_of_its_own()
        {
            var said = Look(Lettered("10 20 Td (a) Tj", "10 0 d0 BT /In 5 Tf (\\001) Tj ET"));
            Assert.Equal("Letters", string.Join(", ", ((JsonArray)said["fonts"]).Select(one => one.AsString())));
        }

        [Fact]
        public void A_font_of_a_few_letters_may_number_them_from_one_on()
        {
            Assert.Equal("cmyk 1", Inks(Look(Lettered("/In 10 Tf 10 20 Td (\\001\\002) Tj", ""))));
            Assert.Equal("nothing is drawn on it", All(Look(Lettered("/In 10 Tf 10 20 Td ( ) Tj", ""))));
            var made = Card("BT /Out 10 Tf 10 20 Td (\\001\\002) Tj ET", "/Font << /Out << /Subtype /Type1 /BaseFont /Helvetica >> >>");
            Assert.Equal("nothing is drawn on it", All(Look(made))); // there every program has the same letters, and none of these
        }
    }
}
