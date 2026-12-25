using System;
using System.Linq;
using CorelMcp.Host;
using Xunit;

namespace CorelMcpHost.Tests
{
    /// <summary>What a colour is made of, however the file writes it, and which of them print nothing.</summary>
    public sealed class PdfInkTests : PdfTests
    {
        private const string Spaces = "/ColorSpace << /Pink [/Separation /Pink /DeviceCMYK 9 0 R] /Teal [/Separation /Teal /DeviceCMYK 9 0 R] /Nothing [/Separation /None /DeviceCMYK 9 0 R] " +
            "/Two [/DeviceN [/None /Pink] /DeviceCMYK 9 0 R] /Both [/DeviceN [/Pink /Teal] /DeviceCMYK 9 0 R] /Sky [/DeviceN [/None /Cyan] /DeviceCMYK 9 0 R] " +
            "/Sun [/DeviceN [/Yellow /Cyan] /DeviceCMYK 9 0 R] /Table [/Indexed /DeviceCMYK 1 <00000000 FF000000>] /Lights [/Indexed /DeviceRGB 2 <FFFFFF FF0000 00>] " +
            "/Tint [/Indexed /Pink 1 <00FF>] /Shades [/Indexed /DeviceGray 1 6 0 R] /Lab [/Lab << >>] /Named /DeviceCMYK /Again /Named /Old [/CalRGB << >>] /Gray [/CalGray << >>] " +
            "/Tiles [/Pattern /Pink] /Four [/DeviceN [/Cyan /Magenta /Yellow /Black] /DeviceCMYK 9 0 R] >> /ExtGState << /Over << /OP true >> /One << /OP true /OPM 1 >> /Half << /ca 0.5 >> /Whole << /ca 1 >> >>";

        /// <summary>A field at the left that ends at the cut line, 10 to 30 mm up, and the part that would lie in the bleed.</summary>
        private const string Here = " 0 10 40 20 re f ", Past = " -3 10 3 20 re f ";

        [Theory]
        // the colour a space begins with
        [InlineData("/DeviceCMYK cs", "cmyk 1", "ends")]
        [InlineData("/DeviceRGB cs", "rgb 1", "ends")]
        [InlineData("/Pink cs", "Pink 1", "ends")]
        [InlineData("/Table cs", "", "")] // the first in its table is white
        [InlineData("/Lab cs", "lab 1", "ends")]
        [InlineData("/Named cs", "cmyk 1", "ends")]
        [InlineData("/Again cs", "cmyk 1", "ends")]
        [InlineData("/Old cs", "rgb 1", "ends")]
        [InlineData("/Gray cs", "gray 1", "ends")]
        // what prints nothing
        [InlineData("/Pink cs 0 scn", "", "")]
        [InlineData("/Nothing cs 1 scn", "", "")]
        [InlineData("/Two cs 1 0 scn", "", "")]
        [InlineData("/Two cs 0 1 scn", "Pink 1", "ends")]
        [InlineData("/Both cs 0 1 scn", "Pink 1, Teal 1", "ends")]
        [InlineData("/Sky cs 1 0 scn", "", "")]
        [InlineData("/Sky cs 0 1 scn", "cmyk 1", "ends")]
        [InlineData("/Lab cs 100 0 0 scn", "", "")]
        [InlineData("/Lab cs 90 0 0 scn", "lab 1", "ends")]
        [InlineData("1 1 1 rg", "", "")]
        [InlineData("0.99 1 1 rg", "rgb 1", "")] // it is printed, but nobody sees it
        [InlineData("0 0 0 0.05 k", "cmyk 1", "ends")]
        [InlineData("0 0 0 0.03 k", "cmyk 1", "ends")] // a cream, or a pale grey: a white edge beside it is seen
        [InlineData("0 0.02 0.03 0 k", "cmyk 1", "ends")]
        [InlineData("0 0 0 0.005 k", "cmyk 1", "")] // nobody tells it from the paper
        // places in a table
        [InlineData("/Table cs 1 scn", "cmyk 1", "ends")]
        [InlineData("/Table cs 0 scn", "", "")]
        [InlineData("/Table cs 9 scn", "cmyk 1", "ends")] // there is none: nobody can tell
        [InlineData("/Lights cs 0 scn", "", "")]
        [InlineData("/Lights cs 1 scn", "rgb 1", "ends")]
        [InlineData("/Lights cs 2 scn", "rgb 1", "ends")] // it breaks off
        [InlineData("/Tint cs 0 scn", "", "")]
        [InlineData("/Tint cs 1 scn", "Pink 1", "ends")]
        [InlineData("/Shades cs 0 scn", "", "")]
        [InlineData("/Shades cs 1 scn", "gray 1", "ends")]
        public void A_colour_is_what_its_space_says(string colour, string inks, string told)
        {
            var made = Card("/Two cs 0 0 scn 50 10 5 5 re f 1 0 0 0 k 60 10 5 5 re f " + colour + Here, Spaces);
            made.Add("<< >>");
            made.Stream("", "\u00ff\u0080");
            Assert.Equal(told, Cut(made));
            var said = Inks(Look(made));
            Assert.Equal(inks == "cmyk 1" ? "cmyk 2" : inks.Length > 0 ? string.Join(", ", inks.Split(new[] { ", " }, StringSplitOptions.None).Concat(new[] { "cmyk 1" }).OrderBy(one => one, StringComparer.Ordinal))
                : "cmyk 1", string.Join(", ", said.Split(new[] { ", " }, StringSplitOptions.None).OrderBy(one => one, StringComparer.Ordinal)));
        }

        [Theory]
        // the same colour in other words follows
        [InlineData("1 0 0 0 k", "0 1 1 rg", "")]
        [InlineData("0 1 0 0 k", "1 0 1 rg", "")]
        [InlineData("0 0 1 0 k", "1 1 0 rg", "")]
        [InlineData("0 0 0 0.5 k", "0.5 g", "")]
        [InlineData("0.5 0 0 0.5 k", "0.25 0.5 0.5 rg", "")]
        [InlineData("/Table cs 1 scn", "0 1 1 rg", "")]
        [InlineData("/Lights cs 1 scn", "0 1 1 0 k", "")]
        [InlineData("/Shades cs 1 scn", "0.5 g", "")]
        [InlineData("/Tint cs 1 scn", "/Pink cs 1 scn", "")]
        [InlineData("/Sky cs 0 1 scn", "1 0 0 0 k", "")]
        [InlineData("/Sun cs 1 0 scn", "0 0 1 0 k", "")] // in whatever order its inks are named
        [InlineData("/Sun cs 0 1 scn", "0 0 1 0 k", "changes")]
        [InlineData("1 0 0 0 k", "1 0 0 rg", "changes")]
        [InlineData("/Lab cs 50 0 0 scn", "50 5 5 scn", "")]
        [InlineData("/Lab cs 50 0 0 scn", "50 60 0 scn", "changes")]
        [InlineData("/Lab cs 50 0 0 scn", "80 0 0 scn", "changes")]
        [InlineData("/Half gs /Lab cs 0 0 0 scn", "/Whole gs 50 0 0 scn", "")] // half of a black is a gray
        [InlineData("/Half gs /Pink cs 1 scn", "/Whole gs 0.5 scn", "")]
        [InlineData("/Pink cs 1 scn", "/Teal cs 1 scn", "may change")]
        [InlineData("/Both cs 1 0 scn", "0 1 scn", "changes")]
        [InlineData("/Pink cs 1 scn", "0 1 0 0 k", "may change")]
        [InlineData("/Table cs 9 scn", "1 0 0 0 k", "may change")]
        public void Two_colours_are_one_when_they_look_the_same(string one, string other, string told)
        {
            var made = Card(one + Here + other + Past, Spaces);
            made.Add("<< >>");
            made.Stream("", "\u00ff\u0080");
            Assert.Equal(told, Cut(made));
        }

        [Theory]
        // what printers mix by a book, whatever else it is called; what is cut along; the rest nobody can tell
        [InlineData("PANTONE 213 C", true, false)]
        [InlineData("pantone Cutting Edge C", true, false)]
        [InlineData("PANTONE", true, false)]
        [InlineData("PMS 185", true, false)]
        [InlineData("HKS 13 K", true, false)]
        [InlineData("RAL 9005", true, false)]
        [InlineData("DIC123", true, false)]
        [InlineData("Ralph", false, false)]
        [InlineData("Dicing", false, false)]
        [InlineData("CutContour", false, true)]
        [InlineData("Thru-cut", false, true)]
        [InlineData("kiss CUT", false, true)]
        [InlineData("Dieline", false, true)]
        [InlineData("Stanzkontur", false, true)]
        [InlineData("Schneidlinie", false, true)]
        [InlineData("\u041a\u043e\u043d\u0442\u0443\u0440 \u0440\u0435\u0437\u0430", false, true)] // Russian: the outline of the cut
        [InlineData("\u0412\u044b\u0440\u0443\u0431\u043a\u0430", false, true)] // a die's cut
        [InlineData("\u053f\u057f\u0580\u0574\u0561\u0576 \u0563\u056b\u056e", false, true)] // Armenian: a line of the cut
        [InlineData("White", false, false)]
        [InlineData("Varnish", false, false)]
        [InlineData("Cyan", false, false)]
        public void What_an_ink_is_for_is_read_off_its_name(string name, bool isBook, bool isCut)
        {
            foreach (var names in new[] { new[] { name }, new[] { "Cyan", name }, new[] { name, "None" } })
                Assert.Equal((isBook, isCut), (PdfInk.By(names).IsBook, PdfInk.By(names).IsCut));
            Assert.Equal(isBook || name == "Cyan", PdfInk.IsColour(name));
        }

        [Fact]
        public void Black_is_black_whatever_it_is_written_in()
        {
            Assert.True(PdfInk.Gray.IsBlack(new[] { 0.5 }));
            Assert.True(PdfInk.Gray.IsBlack(null));
            foreach (var ink in new[] { PdfInk.Cmyk, PdfInk.OwnCmyk })
            {
                Assert.True(ink.IsBlack(new[] { 0, 0, 0, 1.0 }));
                Assert.True(ink.IsBlack(new[] { 0, 0.003, 0, 0.2 }));
                Assert.False(ink.IsBlack(new[] { 0, 0, 0.05, 1.0 }));
                Assert.False(ink.IsBlack(null)); // nobody knows
                Assert.False(ink.IsBlack(new[] { 0.0, 0 }));
            }
            Assert.True(PdfInk.By(new[] { "Black" }).IsBlack(new[] { 1.0 }));
            Assert.True(PdfInk.By(new[] { "None", "Black" }).IsBlack(new[] { 1.0, 0.7 }));
            Assert.False(PdfInk.By(new[] { "Black", "Cyan" }).IsBlack(new[] { 1.0, 0.7 }));
            Assert.False(PdfInk.By(new[] { "Pink" }).IsBlack(new[] { 1.0 }));
            Assert.False(PdfInk.Rgb.IsBlack(new[] { 0.0, 0, 0 }));
        }

        private const string Lost = "white set to overprint, which prints nothing: shape of 40 x 20 mm at 20,20";

        [Theory]
        // over the blue, set to leave what is under it: what it takes out, and what prints nothing
        [InlineData("/Over gs 0 0 0 0 k", "changes")]
        [InlineData("/One gs 0 0 0 0 k", Lost)]
        [InlineData("/Over gs 1 1 1 rg", "changes")]
        [InlineData("/One gs 1 1 1 rg", "changes")]
        [InlineData("/One gs 1 g", "changes")]
        [InlineData("/Over gs /Pink cs 0 scn", Lost)]
        [InlineData("/Over gs /Sky cs 0 0 scn", Lost)]
        [InlineData("/Over gs /Table cs 0 scn", "changes")]
        [InlineData("/One gs /Table cs 0 scn", Lost)]
        [InlineData("/Over gs /Pink cs 1 scn", "")]
        [InlineData("/One gs /Four cs 0 0 0 0 scn", "changes")] // all four called by their names, so that they are taken out
        [InlineData("/Pink cs 0 scn", "changes")] // without that it takes it out
        public void What_is_set_to_overprint_takes_nothing_out(string colour, string told)
        {
            Assert.Equal(told, Cut(Card(Blue + colour + Here, Spaces)));
        }

        [Fact]
        public void A_colour_space_whose_profile_is_cut_off_is_told()
        {
            foreach (var cut in new[] { 0, 5 })
            {
                var made = Card(Blue + "/Own cs 1 0 0 0 scn 10 10 5 5 re f", "/ColorSpace << /Own [/ICCBased 5 0 R] >>");
                var profile = PdfMade.Deflated(new byte[500]);
                made.Stream("/N 4 /Filter /FlateDecode", profile.Take(profile.Length - cut).ToArray());
                Assert.Equal(("cmyk 2", cut > 0), (Inks(Look(made)), All(Look(made)).Contains("a part whose data is damaged (1)")));
            }
        }
    }
}
