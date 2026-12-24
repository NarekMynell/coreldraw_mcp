using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using CorelMcp.Host;
using CorelMcp.Json;
using Xunit;

namespace CorelMcpHost.Tests
{
    /// <summary>The values and words of a file as they are written, and what is told of those that aren't as they should be.</summary>
    public sealed class PdfReaderTests : PdfTests
    {
        /// <summary>A value in words of its own: a word that is none ends with !, a text stands in quotes.</summary>
        private static string Said(object one)
        {
            switch (one)
            {
                case null: return "null";
                case PdfName name: return "/" + name.Text;
                case PdfWord word: return word.Text + "!";
                case PdfRef other: return "#" + other.Number;
                case byte[] text: return "'" + Encoding.GetEncoding(28591).GetString(text) + "'";
                case double number: return number.ToString(CultureInfo.InvariantCulture);
                case List<object> list: return "[" + string.Join(" ", list.Select(Said)) + "]";
                case PdfDict dict: return "{" + string.Join(" ", dict.Keys.Select(key => key + "=" + Said(dict[key]))) + "}";
                default: return one.ToString();
            }
        }

        [Theory]
        [InlineData("12 -0.5 +.25 5. .5 -7 007", "12 -0.5 0.25 5 0.5 -7 7", false)]
        [InlineData("- + . 1.2.3 1e5 --4 4-2", "-! +! .! 1.2.3! 1e5! --4! 4-2!", false)]
        [InlineData("true false null True re f*", "True False null True! re! f*!", false)]
        [InlineData("/A/B#43 /D#2 /E#xy#4a/ 1", "/A /BC /D#2 /E#xyJ / 1", false)]
        [InlineData("1%2 (\n3 % 4\r5", "1 3 5", false)]
        [InlineData("(a(b)c)(\\)\\(\\\\)( \\101\\7\\1234\\0) (\\n\\t\\x)", "'a(b)c' ')(\\' ' A\u0007S4\0' '\n\tx'", false)]
        [InlineData("(a\\\nb)(a\\\r\nb)(a\\\rb)(a\nb)", "'ab' 'ab' 'ab' 'a\nb'", false)]
        [InlineData("<41 42\n4A><4><>", "'ABJ' '@' ''", false)]
        [InlineData("[1 [/A (b)] true]<</A 1/B<</C[2]>>>>", "[1 [/A 'b'] True] {A=1 B={C=[2]}}", false)]
        [InlineData("[3 0 R 1 4 0 R] <</A 5 0 R/A 6 0 R>>", "[#3 1 #4] {A=#6}", false)]
        [InlineData("] > >> ) } {", "]! >>! >>! )! }! {!", false)]
        // what isn't whole, or stands where nothing of its kind belongs
        [InlineData("[1 2", "[1 2]", true)]
        [InlineData("(ab", "'ab'", true)]
        [InlineData("(a(b)", "'a(b)'", true)]
        [InlineData("<41", "'A'", true)]
        [InlineData("<4x1>", "'A'", true)]
        [InlineData("<</A 1", "{A=1}", true)]
        [InlineData("<</A 1/B>>", "{A=1}", true)]
        [InlineData("<</A 1 2/B 3>>", "{A=1 B=3}", true)]
        [InlineData("<</A 1 endobj 2", "{A=1} endobj! 2", true)]
        [InlineData("[1 stream 2", "[1] stream! 2", true)]
        [InlineData("[1 re 2]", "[1 2]", true)]
        [InlineData("[0 R] [/A 0 R]", "[0] [/A 0]", true)]
        public void Each_value_is_read_as_it_is_written(string written, string read, bool odd)
        {
            var reader = new PdfReader(PdfMade.Latin(written), new Looking());
            var all = new List<string>();
            for (var one = reader.Next(); one != PdfReader.End; one = reader.Next()) all.Add(Said(one));
            Assert.Equal((read, odd), (string.Join(" ", all), reader.Odd));
        }

        [Fact]
        public void A_list_goes_on_from_one_part_into_the_next()
        {
            var parts = new Queue<string>(new[] { "1 [2 (a)", "", " 3] 4", "5" });
            var reader = new PdfReader(() => parts.Count == 0 ? null : PdfMade.Latin(parts.Dequeue()), new Looking());
            Assert.Equal("1 [2 'a' 3] 4 5", string.Join(" ", Enumerable.Range(0, 4).Select(_ => Said(reader.Next()))));
            Assert.Equal((PdfReader.End, false), (reader.Next(), reader.Odd));
        }

        [Fact]
        public void Lists_without_an_end_are_no_way_to_fill_the_memory()
        {
            object Read(string written) => new PdfReader(PdfMade.Latin(written), new Looking()).Next();
            Assert.Equal("it is nested too deep", Assert.Throws<InvalidDataException>(() => Read(new string('[', 65))).Message);
            Assert.Equal(64, Said(Read(new string('[', 64) + new string(']', 64))).Count(one => one == '['));
            Assert.Equal("there is more in it than can be looked at",
                Assert.Throws<InvalidDataException>(() => Read("[" + string.Concat(Enumerable.Repeat("1 ", 2000001)) + "]")).Message);
        }

        [Theory]
        [InlineData("[", "1 ", "]")]
        [InlineData("<<", "/A 1 ", ">>")]
        [InlineData("(", "a", ")")]
        public void However_long_one_is_it_is_read_no_longer_than_a_look_may_take(string begins, string item, string ends)
        {
            var written = PdfMade.Latin(begins + string.Concat(Enumerable.Repeat(item, 1000)) + ends);
            new PdfReader(written, new Looking()).Next();
            Assert.Throws<InvalidDataException>(() => new PdfReader(written, new Looking(TimeSpan.Zero)).Next());
        }

        // ------------------------------------------------------------ in a page

        private const string Lacks = "words without what they need", Whole = "a list or a text that isn't whole", NoFont = "text without a font";

        [Theory]
        [InlineData("[1 2", Whole)]
        [InlineData("<4142", Whole)]
        [InlineData("(ab", Whole)]
        [InlineData("/Tag (a(b)) DP [3 2] 0 d", "")]
        [InlineData("1 2 3 re", Lacks)]
        [InlineData("1 l", Lacks)]
        [InlineData("m", Lacks)]
        [InlineData("1 2 3 4 5 c", Lacks)]
        [InlineData("0 1 0 k", Lacks)]
        [InlineData("/A w", Lacks)]
        [InlineData("[1] Tj", Lacks)]
        [InlineData("(a) TJ", Lacks)]
        [InlineData("(a) Tj", NoFont)]
        [InlineData("[(a) 3 (b)] TJ", NoFont + "(2)")]
        [InlineData("/No gs", "a setting that isn't in the file")]
        [InlineData("/No Do", "a picture that isn't in the file")]
        [InlineData("/No sh", "a shade that isn't in the file")]
        [InlineData("/No 5 Tf", "a font that isn't in the file")]
        [InlineData("/No scn", "a pattern that isn't in the file")]
        [InlineData("/No cs", "a colour space that isn't in the file")]
        [InlineData("/Wrong gs", "a setting that isn't in the file")] // it is there, and is something else
        [InlineData("foo bar", "words no program knows(2)")]
        [InlineData("BX EX /A MP 0 i /Perceptual ri 0 0 d0 Q Q", "")]
        [InlineData("9 1 0 0 0 k 1 2 3 4 5 re f", "")] // more than it needs: the last count
        public void What_a_page_lacks_is_told(string drawing, string fault)
        {
            var made = Drawn("", PdfMade.Latin("10 10 9 9 re f " + drawing));
            made.Change(3, "<< /MediaBox [0 0 100 100] /Contents 4 0 R /Resources << /ExtGState << /Wrong [1] >> >> >>");
            Assert.Equal(fault.Length == 0 ? "" : "it is broken, and what a program shows of it differs from one to the next: " + fault.Replace("(2)", " (2)") +
                (fault.EndsWith("(2)") ? "" : " (1)") + ". Export it anew, with other settings if it comes out so again", All(Look(made)));
        }

        [Fact]
        public void A_page_drawn_in_parts_is_one_drawing()
        {
            var made = Drawn("", PdfMade.Latin("1 0 0 rg 10 10 9 9 re f /Tag [1"));
            made.Stream("", " 2] DP 0 1 0 0 k 30 10 9 9 re f");
            made.Change(3, "<< /MediaBox [0 0 100 100] /Contents [4 0 R 5 0 R] >>");
            var said = Look(made);
            Assert.Equal(("rgb 1, cmyk 1", ""), (Inks(said), All(said)));
            made.Change(3, "<< /MediaBox [0 0 100 100] /Contents [4 0 R 5 0 R 9 0 R] >>");
            Assert.Contains("a drawing that isn't in the file (1)", All(Look(made)));
            made.Change(3, "<< /MediaBox [0 0 100 100] >>"); // nothing is written of any
            Assert.Equal("nothing is drawn on it", All(Look(made)));
        }

        // ------------------------------------------------------------ in the file

        private const string Damaged = "it is broken, and what a program shows of it differs from one to the next: a part whose data is damaged ({0}). " +
            "Export it anew, with other settings if it comes out so again";

        [Fact]
        public void A_part_that_is_not_written_as_it_should_be_is_told_once()
        {
            // A dictionary that was never closed: what is in it counts all the same.
            var made = Drawn("", PdfMade.Latin("10 10 9 9 re f"));
            made.Change(3, "<< /MediaBox [0 0 100 100] /Contents 4 0 R");
            Assert.Equal(string.Format(Damaged, 1), All(Look(made)));
            // Read a second time, as its table is wrong, it still counts once.
            Assert.Equal("its table of contents is broken, which some programs put right and others don't. Export it anew | " + string.Format(Damaged, 1),
                All(Look(made.Bytes(off: 5))));
        }

        [Fact]
        public void Boxes_without_a_size_say_nothing()
        {
            Assert.Equal("96 x 56", Look(Card(Blue, boxes: "/TrimBox [5 5 5 5]"))["sizeMm"].AsString());
            Assert.Equal("96 x 56", Look(Card(Blue, boxes: "/TrimBox [5 5 50]"))["sizeMm"].AsString());
            var made = Drawn("", PdfMade.Latin("10 10 9 9 re f"));
            made.Change(3, "<< /Contents 4 0 R >>");
            Assert.Equal("215.9 x 279.4", Look(made)["sizeMm"].AsString()); // a letter, by the standard
        }

        [Theory]
        [InlineData("[3 0 R 9 0 R]", "", 1)]
        [InlineData("[3 0 R]", "/Count 3", 2)]
        [InlineData("[3 0 R 9 0 R]", "/Count 4", 3)]
        [InlineData("[3 0 R]", "/Count 0", 0)]
        [InlineData("[3 0 R 3 0 R]", "/Count 1", 0)] // the same page twice is one
        public void Pages_that_are_said_to_be_there_and_are_not_are_told(string kids, string count, int missing)
        {
            var made = Drawn("", PdfMade.Latin("10 10 9 9 re f"));
            made.Change(2, "<< /Kids " + kids + " " + count + " >>");
            Assert.Equal(missing == 0 ? "" : missing + (missing == 1 ? " page" : " pages") + " it says it has can't be read: it is damaged. Export it anew", All(Look(made)));
        }

        [Fact]
        public void Of_two_objects_of_one_number_the_later_holds()
        {
            // Without a table of contents, as one that was saved again and cut off.
            const string changed = "3 0 obj\n<< /Length 23 >>\nstream\n1 0 0 rg 90 90 9 9 re f\nendstream\nendobj\n";
            Assert.Equal("rgb 1", Inks(Look(PdfMade.Latin(Until(Card(Blue), "xref\n0 ") + changed))));
        }

        /// <summary>A file up to those words, the last of them in it, and with so many letters after they begin.</summary>
        private static string Until(PdfMade made, string words, int more = 0)
        {
            var text = Encoding.GetEncoding(28591).GetString(made.Bytes());
            return text.Substring(0, text.LastIndexOf(words, StringComparison.Ordinal) + more);
        }

        [Fact]
        public void One_cut_off_in_its_last_part_is_told_whatever_that_is()
        {
            // The file ends in it: a drawing, or a picture, though all its dots are there.
            var made = Card("");
            made.Change(4, "<< /Type /Page /Parent 2 0 R /Contents 5 0 R >>");
            made.Stream("", "10 10 9 9 re f 20 20 9 9 re f");
            var said = Look(PdfMade.Latin(Until(made, " 20 20 9")));
            Assert.Equal("gray 1", Inks(said));
            Assert.Contains("a part whose data is damaged (1)", All(said));

            var dots = new byte[64];
            foreach (var (how, data) in new[] { ("", dots), ("/Filter /FlateDecode", PdfMade.Deflated(dots)), ("/Filter /RunLengthDecode", new byte[] { 193, 0, 128 }) })
            {
                made = Card("q 20 0 0 20 10 10 cm /Photo Do Q", "/XObject << /Photo 5 0 R >>");
                made.Stream("/Subtype /Image /Width 8 /Height 8 /BitsPerComponent 8 /ColorSpace /DeviceGray " + how, data);
                Assert.Equal("", All(Look(made)));
                Assert.Contains("picture of 20 x 20 mm at 20,20, which breaks off", All(Look(PdfMade.Latin(Until(made, "\nendstream")))));
            }
        }
    }
}
