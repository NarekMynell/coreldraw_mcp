using System.Linq;
using Xunit;

namespace CorelMcpHost.Tests
{
    /// <summary>What is seen at the cut line where one thing is laid over another, in whatever way it is laid.</summary>
    public sealed class PdfOverTests : PdfTests
    {
        private const string Ways =
            "/ExtGState << /Half << /ca 0.5 /CA 0.5 >> /Dark << /BM /Multiply >> /Glass << /BM /Multiply /ca 0.5 >> /None << /ca 0 >> " +
            "/Plain << /BM /Normal /ca 1 /CA 1 /SMask /None >> /Odd << /BM /Hue >> /Over << /OP true /OPM 1 >> /Masked << /SMask << /G 5 0 R >> >> >> " +
            "/ColorSpace << /Pink [/Separation /Pink /DeviceCMYK 9 0 R] /Teal [/Separation /Teal /DeviceCMYK 9 0 R] >> " +
            "/Shading << /Fade << /ColorSpace /DeviceRGB >> /Other << /ColorSpace /DeviceRGB >> >> /XObject << /F5 5 0 R /F6 6 0 R >>";

        /// <summary>A field at the left, 10 to 30 mm up, that ends at the cut line; one that goes on; the part of it that is in the bleed.</summary>
        private const string Here = " 0 10 40 20 re f ", On = " -3 10 40 20 re f ", Past = " -3 10 3 20 re f ";

        /// <summary>The same as a shade, whose colours nobody can tell.</summary>
        private const string ShadeHere = "q 0 10 40 20 re W n /Fade sh Q ", ShadeOn = "q -3 10 40 20 re W n /Fade sh Q ";

        private const string Black = "0 0 0 1 k", White = "0 0 0 0 k", Yellow = "0 0 1 0 k", Cyan = "1 0 0 0 k", Sea = "1 0.6 0 0 k";

        [Theory]
        // half of it is seen through
        [InlineData("/Half gs " + Cyan + Here, "ends")]
        [InlineData(Blue + "/Half gs " + Sea + Here, "")] // blue on the same blue
        [InlineData(Blue + "/Half gs " + White + Here, "changes")]
        [InlineData(Blue + "/Half gs " + White + On + White + Here, "changes")] // two films inside, one past it
        [InlineData(Blue + "/Half gs " + Black + On + White + On + Black + On, "")]
        [InlineData("/Half gs " + Cyan + Here + "/Plain gs 0.5 0 0 0 k" + Past, "")] // half of it on the paper is half as much of it
        [InlineData("/Half gs /Pink cs 1 scn" + Here + "/Plain gs 0.5 scn" + Past, "")]
        [InlineData("/Half gs /Pink cs 1 scn" + Here + "/Plain gs 1 scn" + Past, "changes")]
        [InlineData(Blue + "/None gs " + Black + Here, "")]
        // it darkens what is under it
        [InlineData(Yellow + Here + "/Dark gs " + Cyan + Here + "/Plain gs 1 0 1 0 k" + Past, "")] // cyan on yellow is green
        [InlineData(Yellow + Here + "/Glass gs " + Cyan + Here + "/Plain gs 0.5 0 1 0 k" + Past, "")]
        [InlineData(Yellow + On + "/Dark gs " + Cyan + Here, "changes")]
        [InlineData("/Dark gs " + Cyan + Here, "ends")]
        [InlineData("/Pink cs 1 scn" + On + "/Dark gs 1 g" + Here, "")] // white does nothing, whatever it is on
        [InlineData("/Pink cs 1 scn" + Here + "/Dark gs 1 g" + Here + "/Plain gs /Pink cs 0.95 scn" + Past, "")]
        [InlineData("/Pink cs 1 scn" + On + "/Dark gs 0 g" + Here, "may change")]
        [InlineData(Black + Here + "/Dark gs " + Sea + On, "changes")] // what is under it is seen
        [InlineData("/Half gs " + Cyan + On + "/Dark gs 1 g" + Here, "")]
        // laid in a way that isn't worked out
        [InlineData("/Odd gs " + Black + Here, "")]
        [InlineData("/Odd gs " + Black + On, "")]
        [InlineData("/Odd gs " + Black + Here + Cyan + Past, "may change")]
        [InlineData("/Odd gs " + Black + Here + "/Plain gs " + Black + Past, "may change")]
        [InlineData("/Masked gs " + Black + Here, "")]
        [InlineData("/Masked gs /Plain gs " + Black + Here, "ends")] // the mask is taken off again
        [InlineData(Blue + Black + Here + "/Odd gs 0 1 0 0 k" + On, "changes")] // under it a known thing ends
        // an ink of its own that takes nothing out
        [InlineData(Blue + Black + Here + "/Over gs /Pink cs 1 scn" + On, "changes")]
        [InlineData("/Over gs /Pink cs 1 scn" + Here, "ends")]
        [InlineData("/Pink cs 1 scn" + Here + "/Teal cs 1 scn" + Past, "may change")] // two inks nobody has seen
        [InlineData("/Pink cs 1 scn" + On + "0.9 scn" + Here, "")]
        // white, and what is nearly white
        [InlineData("0 0 0 0.1 k" + Here, "ends")]
        [InlineData("0 0 0 0.015 k" + Here, "")]
        [InlineData(Black + On + White + Here, "changes")]
        // a shade that goes on is one, whatever lies on it all along
        [InlineData(ShadeOn + "/Half gs " + White + On, "")]
        [InlineData(ShadeOn + "/Half gs " + White + Here, "may change")]
        [InlineData(Blue + ShadeOn + "/Dark gs " + Yellow + On, "")]
        [InlineData(ShadeHere + "q -3 10 3 20 re W n /Other sh Q", "may change")]
        [InlineData("/Half gs " + ShadeHere, "ends")]
        [InlineData("/Half gs " + White + On + On + On + ShadeHere, "ends")]
        public void What_is_seen_is_what_all_that_lies_there_makes(string drawing, string told)
        {
            Assert.Equal(told, Cut(Card(drawing, Ways)));
        }

        // ------------------------------------------------------------ groups

        private const string Group = "/Group << /S /Transparency >>", Apart = "/Group << /S /Transparency /I true >>",
            Knocks = "/Group << /S /Transparency /K true >>";

        /// <summary>A card with a drawing in the drawing, /F5, and one in that, /F6.</summary>
        private static PdfMade With(string drawing, string how, string inner, string howInIt = "", string inIt = "")
        {
            var made = Card(drawing, Ways);
            foreach (var (what, content) in new[] { (how, inner), (howInIt, inIt) }) made.Stream("/Subtype /Form /BBox [-9 -9 99 59] " + what, content);
            return made;
        }

        [Theory]
        // black under a blue that covers it: as one it is blue, one by one the black shows through
        [InlineData(Blue + "/Half gs /F5 Do", Group, Black + Here + Sea + On, "")]
        [InlineData(Blue + "/Half gs /F5 Do", "", Black + Here + Sea + On, "changes")]
        [InlineData(Blue + "/Dark gs /F5 Do", Group, Black + Here + White + On, "")]
        [InlineData(Blue + "/Dark gs /F5 Do", "", Black + Here + White + On, "changes")]
        [InlineData(Blue + "/Half gs /F5 Do", Group, Black + Here, "changes")]
        [InlineData(Blue + "/Dark gs /F5 Do", Group, White + Here, "")]
        [InlineData(Blue + "/None gs /F5 Do", Group, Black + Here, "")]
        [InlineData(Blue + "/Masked gs /F5 Do", Group, Black + Here, "")]
        [InlineData(Blue + "/Half gs /F5 Do", "/Group << /S /Other >>", Black + Here + Sea + On, "changes")]
        // how it is laid is said of all of it, not again of each thing in it
        [InlineData("/Half gs /F5 Do /Plain gs 0.5 0 0 0 k" + Past, Group, Cyan + Here, "")]
        [InlineData("/Half gs /F5 Do /Plain gs 0.5 0 0 0 k" + Past, Group, "0 1 0 0 K 1 w 20 10 m 20 30 l S " + Cyan + Here, "")]
        // white that darkens: apart from the page it is white, else nothing
        [InlineData(Blue + "/F5 Do", Apart, "/Dark gs " + White + Here, "changes")]
        [InlineData(Blue + "/F5 Do", Group, "/Dark gs " + White + Here, "")]
        [InlineData(Blue + "/F5 Do", "", "/Dark gs " + White + Here, "")]
        [InlineData(Blue + "/F5 Do", Apart, "/Dark gs " + Sea + Here, "")]
        [InlineData(Blue + "/F5 Do", Group, "/Dark gs " + Yellow + Here, "changes")]
        [InlineData(Blue + "/F5 Do", Apart, "/Dark gs " + Black + Here + "/Plain gs " + Sea + On, "")]
        [InlineData(Blue + "/F5 Do", Apart, "/Half gs " + Black + On + "/Plain gs /Dark gs " + White + Here, "changes")] // half of it is on nothing
        // each in the place of those under it
        [InlineData(Blue + "/F5 Do", Knocks, Black + Here + "/Half gs " + White + On, "")]
        [InlineData(Blue + "/F5 Do", Apart, Black + Here + "/Half gs " + White + On, "changes")]
        [InlineData(Black + On + "/F5 Do", Knocks, "/Half gs " + White + Here, "changes")] // of what lies under the group nothing is taken
        [InlineData(Black + Here + "/F5 Do", Knocks, "/Half gs " + White + On, "ends")]
        [InlineData(Black + Here + "/F5 Do", Knocks, White + On, "")]
        // what comes before it and after it is no part of it
        [InlineData(Blue + Black + Here + "/F5 Do", Apart, Sea + On, "")]
        [InlineData(Blue + "/F5 Do " + Black + Here, Apart, Sea + On, "changes")]
        [InlineData(Blue + "/Half gs /F5 Do /F5 Do", Group, White + Here, "changes")]
        public void What_is_put_together_is_laid_as_one(string drawing, string how, string inner, string told)
        {
            Assert.Equal(told, Cut(With(drawing, how, inner)));
        }

        [Theory]
        // the inner one is whole before it is laid in the outer one
        [InlineData(Black + On + "/F5 Do", Apart, White + On + "/Half gs /F6 Do", Group, Black + Here + Sea + On, "")]
        [InlineData(Black + On + "/F5 Do", Apart, White + On + "/Half gs /F6 Do", "", Black + Here + Sea + On, "changes")]
        [InlineData(Blue + "/Half gs /F5 Do", Group, "/F6 Do " + Sea + On, Group, Black + Here, "")]
        [InlineData(Blue + "/Half gs /F5 Do", Group, Sea + On + "/F6 Do", Group, Black + Here, "changes")]
        [InlineData(Blue + "/F5 Do", Knocks, "/F6 Do /Half gs " + White + On, Apart, Black + Here, "")]
        [InlineData(Blue + "/F5 Do", Knocks, "/F6 Do", Apart, Black + Here + "/Half gs " + White + On, "changes")]
        [InlineData(Blue + "/None gs /F5 Do", Group, "/F6 Do", Apart, Black + Here, "")]
        // two in one, one after the other, and what lies between them
        [InlineData(Blue + "/Half gs /F5 Do", Group, "/F6 Do " + White + Here + "/F6 Do", Apart, Sea + On, "")]
        [InlineData(Blue + "/Half gs /F5 Do", Group, "/F6 Do /F6 Do " + White + Here, Apart, Sea + On, "changes")]
        public void And_so_is_one_in_another(string drawing, string how, string inner, string howInIt, string inIt, string told)
        {
            Assert.Equal(told, Cut(With(drawing, how, inner, howInIt, inIt)));
        }

        [Theory]
        [InlineData("/Half gs /F5 Do", "1 0 0 rg" + Here, "", "cmyk 1, rgb 1")]
        [InlineData("/None gs /F5 Do", "1 0 0 rg" + Here, "", "cmyk 1")]
        [InlineData("/Half gs /F5 Do", "/F6 Do", "1 0 0 rg" + Here, "cmyk 1, rgb 1")]
        [InlineData("/None gs /F5 Do", "/F6 Do", "1 0 0 rg" + Here, "cmyk 1")]
        [InlineData("/Half gs /F5 Do", "/None gs /F6 Do", "1 0 0 rg" + Here, "cmyk 1")]
        public void What_is_in_one_that_is_not_seen_prints_in_no_ink(string drawing, string inner, string inIt, string inks)
        {
            foreach (var how in new[] { Group, Apart }) Assert.Equal((how, inks), (how, Inks(Look(With(Blue + drawing, Group, inner, how, inIt)))));
        }

        [Theory]
        // cyan with a line of 10 mm round it in magenta, the middle of which lies at the cut
        [InlineData("/Half gs 1 0 0 0 k 0 1 0 0 K 10 w 0 10 40 20 re B", "")]
        [InlineData("/Dark gs 1 0 0 0 k 0 1 0 0 K 10 w 0 10 40 20 re B", "")]
        [InlineData("/Plain gs 1 0 0 0 k 0 1 0 0 K 10 w 0 10 40 20 re B", "")]
        [InlineData("/Half gs 1 0 0 0 k 0 1 0 0 K 10 w 0 10 40 20 re f 0 10 40 20 re S", "changes")] // one after the other
        [InlineData("/Dark gs 1 0 0 0 k 0 1 0 0 K 10 w 0 10 40 20 re f 0 10 40 20 re S", "changes")]
        [InlineData("/Half gs 1 0 0 0 k 0 1 0 0 K 10 w 0 10 40 20 re f 0 0 0 1 k 0 10 20 20 re f", "ends")] // the way it was laid before
        // and it is laid over what is there as anything else
        [InlineData(Blue + "/Half gs 1 1 1 0 k 1 1 1 0 K 2 w 1 11 40 18 re B", "changes")]
        [InlineData(Blue + "/Dark gs 0 0 0 0 k 0 0 0 0 K 2 w 1 11 40 18 re B", "")]
        [InlineData(Blue + "/Dark gs 1 1 1 0 k 1 1 1 0 K 2 w 1 11 40 18 re B", "changes")]
        public void A_line_that_is_seen_through_does_not_show_what_it_goes_round(string drawing, string told)
        {
            Assert.Equal(told, Cut(Card(drawing, Ways)));
        }

        [Fact]
        public void Many_films_one_over_the_other_hide_nothing_that_ends()
        {
            var films = string.Concat(Enumerable.Repeat("/Half gs " + White + On, 3));
            Assert.Equal("", Cut(Card(Blue + films, Ways)));
            Assert.Equal("changes", Cut(Card(Blue + films + "/Half gs " + Black + Here, Ways)));
        }
    }
}
