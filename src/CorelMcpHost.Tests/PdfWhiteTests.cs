using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace CorelMcpHost.Tests
{
    /// <summary>What is white and set to overprint is told of only where something it leaves lies under it.</summary>
    public sealed class PdfWhiteTests : PdfTests
    {
        private const string Settings = "/ExtGState << /Over << /OP true /OPM 1 >> /Old << /OP true >> /Not << /op false >> /Half << /ca 0.5 >> /None << /ca 0 >> /Whole << /ca 1 >> " +
                                        "/Dark << /BM /Multiply >> /Plain << /BM /Normal /SMask /None >> " +
                                        "/Through << /SMask << /S /Luminosity /G 8 0 R >> >> >> /Font << /F << /Type /Font /Subtype /Type1 /BaseFont /Helvetica >> >> ";

        private const string Spaces = "/ColorSpace << /Pink [/Separation /Pink /DeviceCMYK 5 0 R] /Cyan [/Separation /Cyan /DeviceCMYK 5 0 R] /K [/Separation /Black /DeviceCMYK 5 0 R] " +
                                      "/All [/Separation /All /DeviceCMYK 5 0 R] /Both [/DeviceN [/Pink /Teal] /DeviceCMYK 5 0 R] /Own [/ICCBased 6 0 R] " +
                                      "/Four [/DeviceN [/Cyan /Magenta /Yellow /Black] /DeviceCMYK 5 0 R] >> ";

        /// <summary>All of the page, and a place in it.</summary>
        private const string Field = " -3 -3 96 56 re f ", Here = " 20 10 40 20 re f ";
        private const string Cyan = "1 0 0 0 k" + Field, White = "/Over gs 0 0 0 0 k" + Here;

        /// <summary>What is told to print nothing. The streams that follow it begin with 7.</summary>
        private string Lost(string drawing, string resources = "", params (string dict, string data)[] streams)
        {
            var made = Card(drawing, Settings + Spaces + resources);
            made.Add("<< /FunctionType 2 /Domain [0 1] /C0 [0 0 0 0] /C1 [0 1 0 0] /N 1 >>");
            made.Stream("/N 4", "");
            foreach (var (dict, data) in streams) made.Stream(dict, data);
            return Regex.Match(All(Look(made)), @"white set to overprint, which prints nothing: (.*?)( \| |$)").Groups[1].Value;
        }

        private const string Shape = "shape of 40 x 20 mm at 40,20";

        [Theory]
        // over the four inks
        [InlineData("1 0 0 0 k", "/Over gs 0 0 0 0 k", Shape)]
        [InlineData("1 0 0 0 k", "/Old gs 0 0 0 0 k", "")] // it takes out all four
        [InlineData("1 0 0 0 k", "/Over gs /Own cs 0 0 0 0 scn", Shape)]
        [InlineData("1 0 0 0 k", "/Old gs /Own cs 0 0 0 0 scn", "")]
        [InlineData("1 0 0 0 k", "/Over gs 1 g", "")]
        [InlineData("1 0 0 0 k", "/Over gs 1 1 1 rg", "")]
        [InlineData("1 0 0 0 k", "/Not gs 0 0 0 0 k", "")]
        [InlineData("1 0 0 0 k", "/Old gs /Pink cs 0 scn", Shape)]
        [InlineData("1 0 0 0 k", "/Old gs /Cyan cs 0 scn", "")] // there is nothing but its own ink
        [InlineData("1 0 0.1 0 k", "/Old gs /Cyan cs 0 scn", Shape)]
        [InlineData("1 0 0.1 0 k", "/Over gs /Four cs 0 0 0 0 scn", "")] // all four by their names
        [InlineData("1 0 0.1 0 k", "/Old gs /All cs 0 scn", "")]
        [InlineData("/Cyan cs 1 scn", "/Over gs 0 0 0 0 k", Shape)]
        [InlineData("/Cyan cs 1 scn", "/Old gs 0 0 0 0 k", "")]
        // over an ink of its own, which none of the four takes out
        [InlineData("/Pink cs 1 scn", "/Over gs 0 0 0 0 k", Shape)]
        [InlineData("/Pink cs 1 scn", "/Old gs 0 0 0 0 k", Shape)]
        [InlineData("/Pink cs 1 scn", "/Old gs 1 g", Shape)]
        [InlineData("/Pink cs 1 scn", "/Old gs 1 1 1 rg", Shape)]
        [InlineData("/Pink cs 1 scn", "/Not gs 1 1 1 rg", "")]
        [InlineData("/Pink cs 1 scn", "/Old gs /Pink cs 0 scn", "")]
        [InlineData("/Pink cs 1 scn", "/Old gs /Cyan cs 0 scn", Shape)]
        [InlineData("/Pink cs 1 scn", "/Old gs /Four cs 0 0 0 0 scn", Shape)]
        [InlineData("/Pink cs 1 scn", "/Old gs /All cs 0 scn", "")]
        [InlineData("/Both cs 1 1 scn", "/Old gs /Pink cs 0 scn", Shape)]
        [InlineData("/Both cs 1 0 scn", "/Old gs /Pink cs 0 scn", "")]
        [InlineData("/Both cs 0 1 scn", "/Old gs /Both cs 0 0 scn", "")]
        // over a grey, which is black ink, and over red, green and blue, of which nobody knows what inks they are printed in
        [InlineData("0.5 g", "/Old gs /K cs 0 scn", "")]
        [InlineData("0.5 g", "/Old gs /Cyan cs 0 scn", Shape)]
        [InlineData("0 0 1 rg", "/Old gs /Cyan cs 0 scn", Shape)]
        [InlineData("0 0 1 rg", "/Old gs /Four cs 0 0 0 0 scn", "")]
        [InlineData("0 0 1 rg", "/Over gs 0 0 0 0 k", Shape)]
        // on the paper itself nothing is lost
        [InlineData("0 0 0 0 k", "/Over gs 0 0 0 0 k", "")]
        [InlineData("1 g", "/Old gs /Pink cs 0 scn", "")]
        [InlineData("0 0 0.02 0 k", "/Over gs 0 0 0 0 k", "")] // nor where nobody sees that
        [InlineData("0 0 0.03 0 k", "/Over gs 0 0 0 0 k", Shape)]
        public void White_takes_out_the_inks_its_colour_speaks_of(string ground, string white, string lost)
        {
            Assert.Equal(lost, Lost(ground + Field + white + Here));
        }

        [Theory]
        // over inks that stay a colour becomes another; not where it takes them out, or is black alone
        [InlineData("1 0 0 0 k", "/Over gs 0 1 0 0 k", Shape)]
        [InlineData("1 0 0 0 k", "/Old gs 0 1 0 0 k", "")]
        [InlineData("1 0 0 0 k", "/Not gs 0 1 0 0 k", "")]
        [InlineData("1 0 0 0 k", "/Over gs 0.5 1 0 0 k", "")] // of cyan there is what it says itself
        [InlineData("1 0 1 0 k", "/Over gs 0.5 1 0 0 k", Shape)]
        [InlineData("1 0 0 0 k", "/Over gs 0 0 0 1 k", "")]
        [InlineData("1 0 0 0 k", "/Over gs 0 0 0 0.4 k", "")]
        [InlineData("1 0 0 0 k", "/Over gs 0 1 0 0 K 0.3 w", "", " 20 10 40 20 re S ")] // a thin line is there to close a gap
        [InlineData("1 0 0 0 k", "/Over gs 0 1 0 0 K 0.6 w", "line at 40,20", " 20 10 40 20 re S ")]
        [InlineData("0 0 0 0 k", "/Over gs 0 1 0 0 k", "")] // on the paper itself it is what it says
        [InlineData("0 0 1 rg", "/Over gs 0 1 0 0 k", Shape)]
        // over an ink of a book; one that is there for others to lie on, as the white of a film, makes no other colour of them
        [InlineData("/Book cs 1 scn", "/Over gs 0 1 0 0 k", Shape)]
        [InlineData("/Book cs 1 scn", "/Old gs 0 1 0 0 k", Shape)]
        [InlineData("/Pink cs 1 scn", "/Over gs 0 1 0 0 k", "")]
        [InlineData("/Pink cs 1 scn 0 0 1 0 k", "/Over gs 0 1 0 0 k", Shape)]
        public void A_colour_that_leaves_what_lies_under_it_is_noted(string ground, string colour, string told, string drawn = Here)
        {
            var made = Card(ground + Field + colour + drawn, Settings + Spaces.Replace("/Pink [", "/Book [/Separation /PANTONE#20213#20C /DeviceCMYK 5 0 R] /Pink ["));
            made.Add("<< /FunctionType 2 /Domain [0 1] /C0 [0 0 0 0] /C1 [0 1 0 0] /N 1 >>");
            made.Stream("/N 4", "");
            var said = Look(made);
            Assert.DoesNotContain("overprint", All(said));
            Assert.Equal(told, Regex.Match(All(said, "notes"),
                "colours set to overprint, so what lies under them shows through and makes another colour of them: (.*?)( \\| |$)").Groups[1].Value);
        }

        [Theory]
        [InlineData("1 0 0 0 k 65 -3 28 56 re f " + White, "")] // beside it
        [InlineData("1 0 0 0 k 20 10 5 20 re f " + White, Shape)] // under a part of it, where none of the places is
        [InlineData("/Pink cs 1 scn 20 10 5 20 re f /Old gs 0 0 0 0 k" + Here, Shape)]
        [InlineData("/Pink cs 1 scn 38 10 8 20 re f /Old gs 0 0 0 0 k" + Here, Shape)]
        [InlineData("1 0 0 0 k 30 13 1 1 re f " + White, Shape)] // however small
        [InlineData("1 0 0 0 k 30 13 1 1 re f 0 0 0 0 k 29 12 3 3 re f " + White, "")] // as long as nothing hides it
        [InlineData("1 0 0 0 k 30 13 1 1 re f 0 0 0 0 k 29 12 1.4 3 re f " + White, Shape)]
        [InlineData("1 0 0 0 K 0.2 w 10 5 m 61 5 l 61 33 l S " + White, "")] // round it
        [InlineData("1 0 0 0 K 0.2 w 10 13 m 70 13 l S " + White, Shape)] // a line through it
        [InlineData("1 0 0 0 k 30 13 1 1 re f /Over gs 0 0 0 0 k 20 10 40 20 re 28 11 5 5 re f*", "")] // in a hole of what is white
        [InlineData("q 0 0 30 50 re W n 1 0 0 0 k 25 12 10 2 re f Q /Over gs 0 0 0 0 k 30 10 30 20 re f", "")] // cut off beside it
        [InlineData("1 0 0 0 k 10 5 60 30 re 15 8 50 24 re f* " + White, "")] // it is in a hole of it
        [InlineData("1 0 0 0 k 10 5 60 30 re 15 8 50 24 re f " + White, Shape)] // there is none
        [InlineData("q 65 -3 28 56 re W n " + Cyan + "Q " + White, "")] // seen beside it only
        [InlineData("q 60 0 m 90 0 l 90 30 l h W n " + Cyan + "Q " + White, "")]
        [InlineData("q 60 0 m 90 0 l 90 50 l 30 50 l h W n " + Cyan + "Q " + White, Shape)]
        [InlineData(Cyan + "q 65 10 20 20 re W n " + White + "Q", "")] // nothing of it is seen
        [InlineData("q 10 5 60 30 re 15 8 50 24 re W* n " + Cyan + "Q " + White, "")] // seen through a ring round it
        [InlineData("q 10 5 60 30 re 15 8 50 24 re W n " + Cyan + "Q " + White, Shape)] // the hole isn't one
        [InlineData("1 0 0 0 k 20 10 m 60 10 l 60 30 l h f /Over gs 0 0 0 0 k 20 10 m 20 30 l 60 30 l h f", "")] // aslant beside it
        [InlineData("1 0 0 0 k 20 10 m 60 10 l 60 30 l h f /Over gs 0 0 0 0 k 20 8 m 20 30 l 60 28 l h f", "shape of 40 x 22 mm at 40,19")]
        [InlineData("1 0 0 0 k 60 10 m 20 10 l 20 30 l h f /Over gs 0 0 0 0 k 60 10 m 60 30 l 20 30 l h f", "")]
        [InlineData("1 0 0 0 k 60 10 m 20 10 l 20 30 l h f /Over gs 0 0 0 0 k 60 8 m 60 30 l 20 28 l h f", "shape of 40 x 22 mm at 40,19")]
        [InlineData(White + "/Not gs " + Cyan, "")] // it lies on it, not under it
        [InlineData("/None gs " + Cyan + "/Whole gs " + White, "")] // it is nothing itself
        // what hides that, and what doesn't
        [InlineData(Cyan + "0 0 0 0 k 15 5 50 30 re f " + White, "")]
        [InlineData(Cyan + "0 0 0 0 k 15 5 30 30 re f " + White, Shape)] // a part of it
        [InlineData("1 0 0 0 k 20 10 5 20 re f 0 0 0 0 k 15 5 50 30 re f " + White, "")]
        [InlineData(Cyan + "/Half gs 0 0 0 0 k 15 5 50 30 re f /Whole gs " + White, Shape)]
        [InlineData(Cyan + "/Dark gs 0 0 0 0 k 15 5 50 30 re f /Plain gs " + White, Shape)]
        [InlineData(Cyan + "/Old gs 0 0 0 0 k 15 5 50 30 re f " + White, "")] // it takes the four out
        [InlineData(Cyan + "/Old gs /Pink cs 0 scn 15 5 50 30 re f " + White, "shape of 50 x 30 mm at 40,20; " + Shape)]
        [InlineData(Cyan + "0 0 0 0 K 40 w 10 20 m 70 20 l S " + White, "")] // a line
        // text, which is only known to be somewhere in its box
        [InlineData(Cyan + "/Over gs 0 0 0 0 k BT /F 20 Tf 20 20 Td (HIM) Tj ET", "text at 35,25")]
        [InlineData("/Over gs 0 0 0 0 k BT /F 20 Tf 20 20 Td (HIM) Tj ET", "")]
        [InlineData("0 0 0 1 k BT /F 20 Tf 20 20 Td (HIM) Tj ET /Over gs 0 0 0 0 k 15 15 50 20 re f", "shape of 50 x 20 mm at 40,25")]
        [InlineData("0 0 0 1 k BT /F 20 Tf 20 20 Td (HIM) Tj ET /Over gs 0 0 0 0 k 15 35 50 10 re f", "")]
        // a line
        [InlineData(Cyan + "/Over gs 0 0 0 0 K 2 w 20 20 m 60 20 l S", "line at 40,20")]
        [InlineData("/Over gs 0 0 0 0 K 2 w 20 20 m 60 20 l S", "")]
        public void It_is_lost_where_what_it_leaves_lies_under_it(string drawing, string lost)
        {
            Assert.Equal(lost, Lost(drawing));
        }

        private const string Form = "/Type /XObject /Subtype /Form /BBox [-3 -3 93 53] ", Group = Form + "/Group << /S /Transparency >>";
        private const string Apart = Form + "/Group << /S /Transparency /I true >>", Resources = "/XObject << /A 7 0 R /B 8 0 R >>";

        [Theory]
        [InlineData(Cyan + "/A Do", Apart, White, "")] // what lies in a group that is apart doesn't see what is under that
        [InlineData(Cyan + "/A Do", Group, White, Shape)]
        [InlineData(Cyan + "/A Do", Form, White, Shape)]
        [InlineData("/A Do", Apart, Cyan + White, Shape)]
        [InlineData(Cyan + "/A Do", Apart, "/B Do " + White, "", Apart, "0 1 0 0 k 65 -3 28 56 re f")]
        [InlineData("/A Do", Apart, "/B Do " + White, Shape, Apart, Cyan)] // a group apart in it, under it
        [InlineData("/B Do /A Do", Apart, White, "", Apart, Cyan)] // beside it, under its group
        [InlineData("/A Do", Apart, Cyan + "/B Do", Shape, Group, White)]
        [InlineData("/A Do", Apart, Cyan + "/B Do", "", Apart, White)]
        [InlineData("/A Do " + White, Group, Cyan, Shape)]
        [InlineData(Cyan + "/A Do " + White, Group, "0 0 0 0 k" + Here, "")] // hidden by what is in a group
        [InlineData(Cyan + "/Half gs /A Do /Whole gs " + White, Group, "0 0 0 0 k" + Here, Shape)] // seen through
        [InlineData(Cyan + "/Dark gs /A Do /Plain gs " + White, Group, "0 0 0 0 k" + Here, Shape)]
        [InlineData(Cyan + "/Through gs /A Do /Plain gs " + White, Group, "0 0 0 0 k" + Here, Shape, Group, "0.5 g" + Field)] // through a mask
        [InlineData("/A Do", Apart, Cyan + "/Half gs /B Do", Shape, Group, White)] // a group that isn't apart, in one that is
        [InlineData(Cyan + "/A Do", Apart, "/Half gs /B Do", "", Group, White)]
        [InlineData("/Through gs " + Cyan + "/Plain gs " + White, Form, "", Shape, Group, "0.5 g" + Field)] // what a mask is made of isn't counted
        public void In_a_group_that_is_apart_only_what_lies_in_that_is_under_it(string drawing, string how, string within, string lost, string howNext = Form, string next = "")
        {
            Assert.Equal(lost, Lost(drawing, Resources, (how, within), (howNext, next)));
        }

        [Fact]
        public void A_picture_lies_under_it_too_and_what_is_seen_of_that_hides()
        {
            const string picture = "/Type /XObject /Subtype /Image /Width 8 /Height 8 /BitsPerComponent 8 /ColorSpace ";
            const string lay = "q 96 0 0 56 -3 -3 cm /A Do Q ";
            string Of(string drawing, string how, char light) => Lost(drawing, "/XObject << /A 7 0 R >>", (picture + how, new string(light, 256)), (picture + "/DeviceGray", new string('\u0080', 64)));
            Assert.Equal(Shape, Of(lay + White, "/DeviceCMYK", '\u0060'));
            Assert.Equal(Shape, Of(lay + "/Old gs /Cyan cs 0 scn" + Here, "/DeviceCMYK", '\u0060')); // nobody looks which inks it has
            Assert.Equal("", Of(lay + "/Old gs 0 0 0 0 k" + Here, "/DeviceCMYK", '\u0060'));
            Assert.Equal(Shape, Of(lay + "/Old gs 0 0 0 0 k" + Here, "/Pink", '\u0060'));
            Assert.Equal("", Of(lay + "/Old gs /Pink cs 0 scn" + Here, "/Pink", '\u0060'));
            Assert.Equal("", Of("/Pink cs 1 scn" + Field + lay + "/Old gs 0 0 0 0 k" + Here, "/DeviceCMYK", '\u0060'));
            Assert.Equal(Shape, Of("/Pink cs 1 scn" + Field + lay + "/Old gs 0 0 0 0 k" + Here, "/DeviceCMYK /SMask 8 0 R", '\u0060')); // half of it shows through
        }

        [Fact]
        public void What_isnt_looked_at_is_as_those_that_are()
        {
            string Many(int count) => "/Over gs 0 0 0 0 k " + string.Concat(Enumerable.Range(0, count).Select(i => $"{i % 40 * 2 + 3} {i / 40 * 2 + 3} 1 1 re f "));
            Assert.Equal("", Lost(Many(210)));
            Assert.EndsWith(" and 205 more", Lost(Cyan + Many(210)));
            // what a pattern is made of goes by what it is itself
            const string tile = "/Type /Pattern /PatternType 1 /PaintType 1 /TilingType 1 /BBox [0 0 9 9] /XStep 9 /YStep 9", scn = " /Pattern cs /T scn";
            const string within = "/Over gs 0 0 0 0 k 1 1 3 3 re f", named = "/Pattern << /T 7 0 R >>";
            Assert.Equal(Shape, Lost(Cyan + scn + Here, named, (tile, within)));
            Assert.Equal("", Lost(Cyan + scn + Here, named, (tile, within.Replace("Over", "Old"))));
            Assert.Equal("shape of 5 x 5 mm at 72,42; " + Shape, Lost(Cyan + scn + Here + "/Over gs 0 0 0 0 k 70 40 5 5 re f", named, (tile, within)));
            Assert.Equal("", Lost(scn + Here + "/Over gs 0 0 0 0 k 70 40 5 5 re f", named, (tile, within)));
            Assert.Equal(Shape, Lost(scn + Field + White, named, (tile, "1 0 0 0 k 1 1 3 3 re f"))); // and lies under others
            Assert.Equal("", Lost(scn + Field + White, named, (tile, "0 0 0 0 k 1 1 3 3 re f")));
        }
    }
}
