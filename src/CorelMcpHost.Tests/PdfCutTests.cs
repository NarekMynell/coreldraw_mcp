using System;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace CorelMcpHost.Tests
{
    /// <summary>What is printed goes on past a line that a plotter or a die cuts along.</summary>
    public sealed class PdfCutTests : PdfTests
    {
        private const string Spaces = "/ColorSpace << /Cut [/Separation /CutContour /DeviceCMYK 9 0 R] /Die [/Separation /Dieline /DeviceCMYK 9 0 R] " +
            "/Pink [/Separation /Pink /DeviceCMYK 9 0 R] /Book [/Separation /PANTONE#20Die#20C /DeviceCMYK 9 0 R] /Two [/DeviceN [/Cyan /CutContour] /DeviceCMYK 9 0 R] " +
            "/Odd [/ICCBased << /N 7 >>] >> /ExtGState << /Half << /ca 0.5 >> >> ";

        /// <summary>A label of 40 x 30 mm, and the line it is cut along.</summary>
        private const string Label = "1 0 0 0 k 20 10 40 30 re f ", Line = "/Cut CS 1 SCN 0.1 w 20 10 40 30 re S ", Here = "CutContour of 40 x 30 mm at 40,25";

        /// <summary>The lines it is told of.</summary>
        private string Told(string drawing)
        {
            var said = Look(Card(drawing, Spaces));
            Assert.DoesNotContain("too much lies round", All(said, "notes"));
            return Regex.Match(All(said), @"what is printed ends at a line that is cut along, or turns into something else by it, and a cut a hair off shows a rim " +
                @"of that: draw it on 1 to 2 mm past the line: (.*?)( \| |$)").Groups[1].Value;
        }

        [Theory]
        [InlineData("20 10 40 30 re f ", Here)]
        [InlineData("20.2 10.2 39.6 29.6 re f ", Here)] // a hair before it
        [InlineData("19.4 9.4 41.2 31.2 re f ", Here)] // drawn on by 0.6 mm
        [InlineData("19 9 42 32 re f ", "")] // by a mm
        [InlineData("18 8 44 34 re f ", "")]
        [InlineData("-3 -3 96 56 re f ", "")] // the ground of the whole sheet
        [InlineData("22 12 36 26 re f ", "")] // a white rim is meant
        [InlineData("30 20 5 5 re f ", "")]
        [InlineData("20 10 9 30 re f ", Here)] // a stripe at one side
        [InlineData("20 10 40 30 re 19 9 42 32 re f ", "")]
        [InlineData("19 9 42 32 re f 0 1 0 0 k 20 10 40 30 re f ", Here)] // another colour from there on
        [InlineData("-3 -3 96 56 re f 0 0 0 0 k 20 10 40 30 re f ", Here)] // white on a coloured sheet
        [InlineData("19 9 42 32 re f 0 1 0 0 k 19 9 42 32 re f ", "")]
        public void What_is_inside_goes_on_past_it(string ground, string told)
        {
            Assert.Equal(told, Told("1 0 0 0 k " + ground + Line));
            Assert.Equal(told, Told(Line + "1 0 0 0 k " + ground)); // whichever is drawn first
        }

        [Theory]
        [InlineData("/Die CS 1 SCN 0.1 w 20 10 40 30 re S", "Dieline of 40 x 30 mm at 40,25")]
        [InlineData("/Two CS 0 1 SCN 0.1 w 20 10 40 30 re S", Here)]
        [InlineData("/Pink CS 1 SCN 0.1 w 20 10 40 30 re S", "")] // nobody can tell that it is for a plotter
        [InlineData("/Book CS 1 SCN 0.1 w 20 10 40 30 re S", "")] // an ink of a book is printed, whatever it is called
        [InlineData("0 0 0 1 K 0.1 w 20 10 40 30 re S", "")]
        [InlineData("/Cut CS 1 SCN 1.5 w 20 10 40 30 re S", "")] // nobody cuts along so thick a line
        [InlineData("/Cut CS 1 SCN 0 w 20 10 40 30 re S", Here)]
        [InlineData("/Cut CS 1 SCN 0.1 w 20 10 40 30 re S 20 10 40 30 re S", Here)] // drawn twice it is one
        [InlineData("/Cut CS 1 SCN 0.1 w 20 10 m 60 10 l 60 40 l 20 40 l 20 10 l S", Here)] // closed by a line, and the other way round
        [InlineData("/Cut CS 1 SCN 0.1 w 20 10 m 20 40 l 60 40 l 60 10 l h S", Here)]
        [InlineData("/Cut CS 1 SCN 0.1 w 20 10 m 20 40 l 60 40 l 60 10 l S", "")] // open: it is no label's
        [InlineData("/Cut CS 1 SCN 0.1 w 20 10 m 60 10 l S 60 10 m 60 40 l S", "")]
        [InlineData("q 1 0 0 1 20 10 cm /Cut CS 1 SCN 0.1 w 0 0 40 30 re S Q", Here)]
        [InlineData("/Cut CS 1 SCN 0.1 w 20 10 40 30 re 30 20 10 10 re S", Here)] // a window in it, whose ground goes on
        public void It_is_a_closed_thin_line_in_an_ink_called_so(string line, string told)
        {
            Assert.Equal(told, Told(Label + line));
        }

        [Fact]
        public void Rounds_are_followed_too()
        {
            string Sticker(double by, double ground, double line = 0.1) => FormattableString.Invariant(
                $"q 1 0 0 1 45 25 cm 1 0 0 0 k {Round(ground)} f /Cut CS 1 SCN {line} w {Round(by)} S Q ");
            Assert.Equal("CutContour of 30 x 30 mm at 45,25", Told(Sticker(15, 15)));
            Assert.Equal("CutContour of 30 x 30 mm at 45,25", Told(Sticker(15, 15.6)));
            Assert.Equal("", Told(Sticker(15, 16.1)));
            Assert.Equal("CutContour of 4 x 4 mm at 45,25", Told(Sticker(2, 2)));
            Assert.Equal("", Told(Sticker(1.4, 1.4))); // too small to be looked at
            // One round in another: a ring cut out of a ground that is there all over, and one that isn't in its middle.
            Assert.Equal("", Told("1 0 0 0 k -3 -3 96 56 re f " + Sticker(15, 5) + Sticker(8, 5)));
        }

        [Fact]
        public void A_little_of_it_is_let_be()
        {
            // So many mm of the right side end at the line, the rest of the label is white.
            string Stripe(double high) => Told(FormattableString.Invariant($"1 0 0 0 k 40 15 20 {high} re f ") + Line);
            Assert.Equal("", Stripe(6));
            Assert.Equal(Here, Stripe(13));
            // Of a small one it is the half of it.
            string Small(double high) => Told(FormattableString.Invariant($"1 0 0 0 k 20 20 4 {high} re f /Cut CS 1 SCN 0.1 w 20 20 4 4 re S"));
            Assert.Equal("CutContour of 4 x 4 mm at 22,22", Small(4));
            Assert.Equal("", Small(1));
            // Two that end there and look different are no one's edge as long as neither is long enough.
            Assert.Equal("", Told("1 0 0 0 k 40 12 20 6 re f 0 1 0 0 k 40 30 20 6 re f " + Line));
        }

        [Fact]
        public void On_the_cut_of_the_page_it_is_the_page_that_is_looked_at()
        {
            // The label's left side is the page's, where the ground ends as well: that is told as the page's own fault.
            const string line = "/Cut CS 1 SCN 0.1 w 0 10 40 30 re S ";
            Assert.Equal("", Told("1 0 0 0 k 0 9 41 32 re f " + line));
            Assert.Equal("CutContour of 40 x 30 mm at 20,25", Told("1 0 0 0 k 0 10 40 30 re f " + line));
            Assert.Equal("", Told("1 0 0 0 k 0 0 90 50 re f /Cut CS 1 SCN 0.1 w 0 0 90 50 re S "));
            // One that lies beside the page is nobody's.
            Assert.Equal("", Told("1 0 0 0 k 95 10 10 10 re f 10 10 5 5 re f /Cut CS 1 SCN 0.1 w 95 10 10 10 re S "));
        }

        [Fact]
        public void What_nobody_can_name_is_left_to_the_eye()
        {
            Assert.Equal("", Told("/Odd cs 1 0 0 0 0 0 0 scn -3 -3 96 56 re f /Odd cs 0 1 0 0 0 0 0 scn 20 10 40 30 re f " + Line));
            Assert.Equal(Here, Told("/Odd cs 1 0 0 0 0 0 0 scn 20 10 40 30 re f " + Line)); // on bare paper it is seen all the same
            Assert.Equal(Here, Told("/Half gs 1 0 0 0 k 20 10 40 30 re f " + Line));
        }

        [Fact]
        public void Of_many_all_are_looked_at()
        {
            string Sheet(double by, int bad) => Told(string.Concat(Enumerable.Range(0, 40).Select(i =>
            {
                double x = 3 + i % 8 * 11, y = 2.5 + i / 8 * 9.5, more = i < bad ? 0 : by;
                return FormattableString.Invariant($"0 {0.2 + 0.02 * i} 1 0 k {x - more} {y - more} {8 + 2 * more} {7 + 2 * more} re f /Cut CS 1 SCN 0.1 w {x} {y} 8 7 re S ");
            })));
            Assert.Equal("", Sheet(1.2, 0));
            Assert.Equal("CutContour of 8 x 7 mm at 7,6; CutContour of 8 x 7 mm at 18,6", Sheet(1.2, 2));
            Assert.EndsWith(" and 35 more", Sheet(0, 0));
            // Of more than there are places for some are looked at: every other one of 220.
            string Many(double by) => Told(string.Concat(Enumerable.Range(0, 220).Select(i =>
            {
                double x = 1.8 + i % 20 * 4.35, y = 1.8 + i / 20 * 4.35;
                return FormattableString.Invariant($"0 1 1 0 k {x - by} {y - by} {3.1 + 2 * by} {3.1 + 2 * by} re f /Cut CS 1 SCN 0.1 w {x} {y} 3.1 3.1 re S ");
            })));
            Assert.EndsWith(" and 105 more", Many(0));
            Assert.Equal("", Many(1.2));
        }
    }
}
