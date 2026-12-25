using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using CorelMcp.Host;
using CorelMcp.Json;
using Xunit;

namespace CorelMcpHost.Tests
{
    /// <summary>However a file is packed it says the same, and one that breaks off is told.</summary>
    public sealed class PdfPackingTests : PdfTests
    {
        [Fact]
        public void Packed_it_says_the_same()
        {
            var made = Card(Blue + "0 0 0 1 K 0.25 w 10 10 m 80 10 l S", pages: 3);
            Assert.Equal(Look(made).ToString(), Look(made.Packed()).ToString());
        }

        private const string Lost = "its table of contents is broken, which some programs put right and others don't. Export it anew";

        [Theory]
        [InlineData(7)] // every place in its table is beside the object
        [InlineData(100000)]
        public void A_wrong_table_of_contents_is_done_without_and_told(int off)
        {
            var made = Card(Blue, pages: 2);
            JsonObject whole = Look(made), said = Look(made.Bytes(off));
            Assert.Equal(("", Lost), (All(whole), All(said)));
            foreach (var key in new[] { "pages", "sizeMm", "bleedMm", "colors" }) Assert.Equal(whole[key].ToString(), said[key].ToString());
        }

        [Fact]
        public void What_a_mailbox_puts_before_it_is_passed_over()
        {
            JsonObject After(string before) => Look(PdfMade.Latin(before).Concat(Card(Blue).Bytes()).ToArray());
            foreach (var before in new[] { "From somebody\r\n\r\n", new string('x', 1024) }) Assert.Equal("", All(After(before)));
            Assert.Equal("it doesn't begin as one", Assert.Throws<System.IO.InvalidDataException>(() => After(new string('x', 1025))).Message);
        }

        [Fact]
        public void A_table_of_contents_with_more_in_it_than_a_file_may_have_is_done_without()
        {
            const int most = 1 << 23; // more numbers no program has room for
            foreach (var (many, told) in new[] { (most, ""), (most + 1, Lost) })
            {
                var made = Card(Blue).Bytes();
                var text = Encoding.GetEncoding(28591).GetString(made);
                var table = text.LastIndexOf("startxref", StringComparison.Ordinal);
                var rows = PdfMade.Deflated(new byte[many - 5]); // numbers from 5 on, all of them taken out
                var more = PdfMade.Latin("9 0 obj\n<< /Type /XRef /Root 1 0 R /W [1 0 0] /Index [5 " + (many - 5) + "] /Size 9 /Filter /FlateDecode /Prev " +
                                         text.Substring(table + 10).Split('\n')[0] + " /Length " + rows.Length + " >>\nstream\n").Concat(rows)
                    .Concat(PdfMade.Latin("\nendstream\nendobj\nstartxref\n" + made.Length + "\n%%EOF\n"));
                Assert.Equal((many, told), (many, All(Look(made.Concat(more).ToArray()))));
            }
        }

        [Theory]
        // where one piece of it ends and the next one begins
        [InlineData(32)]
        [InlineData(33)]
        [InlineData(96)]
        [InlineData(97)]
        [InlineData(8160)]
        [InlineData(8161)]
        [InlineData(9500000)]
        public void However_long_a_part_is_all_of_it_is_unpacked(int length)
        {
            var any = new Random(length);
            var data = new byte[length];
            any.NextBytes(data);
            var packing = new PdfPacking(new PdfFile(Written(Card(Blue)), new Looking()), new Looking());
            byte[] Undone(string how, byte[] packed) => packing.Undone(packed, how, null);
            Assert.True(data.SequenceEqual(Undone("FlateDecode", PdfMade.Deflated(data))));
            Assert.Empty(Undone("FlateDecode", new byte[] { 0x78, 0x9c, 3, 0, 0, 0, 0, 1 })); // nothing, packed as it should be
            if (length > 100000) return;
            Assert.True(data.SequenceEqual(Undone("RunLengthDecode", Runs(data))));
            Assert.True(data.SequenceEqual(Undone("LZWDecode", Lzw(data, true))));
            Assert.True(data.SequenceEqual(Undone("ASCII85Decode", PdfMade.Latin(Eighty(data) + "~>"))));
            Assert.True(data.SequenceEqual(Undone("ASCIIHexDecode", PdfMade.Latin(string.Concat(data.Select(one => one.ToString("x2"))) + ">"))));
            Assert.False(packing.Breaks);
        }

        [Fact]
        public void Another_object_than_the_one_looked_for_is_not_taken_for_it()
        {
            var made = Card("/Sign Do /Sign Do", "/XObject << /Sign 5 0 R >>");
            made.Stream("/Subtype /Form", "1 0 0 rg 10 10 5 5 re f");
            var said = Look(made.Bytes(exchanged: (3, 5)));
            Assert.Equal(("rgb 2", Lost), (Inks(said), All(said)));
        }

        [Fact]
        public void What_was_read_by_a_wrong_table_is_not_counted_twice()
        {
            // The page is read before its drawing, where the table is found wrong, and it isn't written as it should be.
            var made = Card("/Sign Do", "/XObject << /Sign 5 0 R >>", boxes: "1 2");
            made.Stream("/Subtype /Form", "1 0 0 rg 10 10 5 5 re f");
            Assert.Equal(Lost + " | it is broken, and what a program shows of it differs from one to the next: a part whose data is damaged (1). " +
                         "Export it anew, with other settings if it comes out so again", All(Look(made.Bytes(exchanged: (3, 5)))));
        }

        [Fact]
        public void One_cut_off_before_its_table_is_read_as_far_as_it_goes()
        {
            foreach (var bytes in new[] { Card(Blue).Bytes(), Card(Blue).Packed() })
            {
                var text = Encoding.GetEncoding(28591).GetString(bytes);
                var said = Look(bytes.Take(text.LastIndexOf("startxref", StringComparison.Ordinal)).ToArray());
                Assert.Equal(("90 x 50", Lost), (said["sizeMm"].AsString(), All(said)));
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

        [Fact]
        public void The_later_of_two_packed_tables_holds_where_they_must_be_looked_for()
        {
            const string later = "20 0 obj\n<< /Type /Catalog /Pages 21 0 R >>\nendobj\n21 0 obj\n<< /Kids [22 0 R] >>\nendobj\n" +
                "22 0 obj\n<< /MediaBox [0 0 72 72] >>\nendobj\n" +
                "23 0 obj\n<< /Type /XRef /Root 20 0 R /W [1 1 1] /Length 0 >>\nstream\n\nendstream\nendobj\nstartxref\nnowhere\n";
            Assert.Equal("25.4 x 25.4", Look(Card(Blue).Packed().Concat(PdfMade.Latin(later)).ToArray())["sizeMm"].AsString());
        }

        /// <summary>Fifty things in two colours: more than a table of nine bits holds, in rows of every kind.</summary>
        private static readonly string Fifty = string.Concat(Enumerable.Range(0, 50).Select(i =>
            (i % 2 == 0 ? "0.1 0.22 0 0." + i + " k " : "0.33 1 0.5 rg ") + (5 + i) + " " + (89 - i * 7 % 66) + ".25 9 8.5 re f "));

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
            // So much before it, and so little of it twice, that the table is full and begins anew.
            var any = new Random(1);
            yield return So("/LZWDecode", Lzw(Text("%" + string.Concat(Enumerable.Range(0, 9000).Select(_ => (char)any.Next(33, 123))) + "\n").Concat(drawing).ToArray(), true));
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

        [Fact]
        public void A_picture_looks_the_same_whatever_its_rows_are_told_from()
        {
            // Three numbers a dot, each in so many bits: a ramp from dark at the left to white, a little lighter in each row.
            foreach (var bits in new[] { 1, 2, 4, 8, 16 })
            {
                const int wide = 90, high = 50;
                int row = (wide * 3 * bits + 7) / 8, most = (1 << bits) - 1;
                var dots = new byte[row * high];
                for (var i = 0; i < wide * high * 3; i++)
                {
                    int number = Math.Min(most, (int)(most * ((i / 3 % wide + i % 3 * 5) / 60.0 + i / 3 / wide / 200.0))), first = i / (3 * wide) * row * 8 + i % (3 * wide) * bits;
                    for (var bit = 0; bit < bits; bit++) dots[first + bit >> 3] |= (byte)((number >> (bits - 1 - bit) & 1) << (7 - (first + bit & 7)));
                }
                string Told(string how, byte[] data)
                {
                    var made = Card("q 90 0 0 50 0 0 cm /Photo Do Q 0 0 0 1 k 5 5 80 5 re f", "/XObject << /Photo 5 0 R >>");
                    made.Stream("/Subtype /Image /Width 90 /Height 50 /ColorSpace /DeviceRGB /BitsPerComponent " + bits + " " + how, data);
                    return Look(made).ToString();
                }
                var plain = Told("", dots);
                Assert.Contains("left from 0 to 50 mm", plain);
                var how = " /Columns 90 /Colors 3 /BitsPerComponent " + bits + " >>";
                Assert.Equal((bits, plain), (bits, Told("/Filter /FlateDecode /DecodeParms << /Predictor 15" + how, PdfMade.Deflated(Rows(dots, row, Math.Max(1, 3 * bits + 7 >> 3))))));
                Assert.Equal((bits, plain), (bits, Told("/Filter /FlateDecode /DecodeParms << /Predictor 2" + how, PdfMade.Deflated(Less(dots, row, 3, bits)))));
                Assert.Equal((bits, plain), (bits, Told("/Filter [/AHx /LZW] /DecodeParms [null << /Predictor 2" + how + "]",
                    PdfMade.Latin(string.Concat(Lzw(Less(dots, row, 3, bits), true).Select(one => one.ToString("x2"))) + ">"))));
            }
        }

        [Theory]
        [InlineData(9999)]
        [InlineData(20)]
        [InlineData(0)]
        public void A_length_that_is_wrong_is_not_believed(int length)
        {
            Assert.Equal("cmyk 25, rgb 25", Inks(Look(Drawn("", PdfMade.Latin(Fifty), length))));
        }

        private const string Damaged = "a part whose data is damaged (1)";

        [Fact]
        public void One_that_is_no_longer_what_was_packed_is_told()
        {
            // Packed by Flate a part has its sum after it; one that has none is taken as it is.
            var drawing = PdfMade.Latin("1 0 0 0 k 10 10 20 20 re f ");
            uint one = 1, two = 0;
            foreach (var letter in drawing) two = (two + (one = (one + letter) % 65521)) % 65521;
            var sum = new[] { (byte)(two >> 8), (byte)two, (byte)(one >> 8), (byte)one };
            byte[] flate = PdfMade.Deflated(drawing), wrong = { sum[0], sum[1], sum[2], (byte)(sum[3] + 1) };
            foreach (var (data, told) in new[]
                     {
                         (flate, false), (flate.Concat(sum), false), (flate.Concat(new byte[] { 13, 10 }), false), (flate.Concat(sum).Concat(new byte[] { 13, 10 }), false),
                         (flate.Concat(wrong), true), (flate.Concat(new byte[40]), true), (flate.Concat(sum).Concat(new byte[40]), false),
                         (new byte[] { 0x78, 0x9d }.Concat(flate.Skip(2)), true)
                     })
            {
                var said = Look(Drawn("/Filter /FlateDecode", data.ToArray()));
                Assert.Equal(("cmyk 1", told), (Inks(said), All(said).Contains(Damaged)));
            }
        }

        [Fact]
        public void Letters_that_are_none_of_its_own_are_told()
        {
            var drawing = PdfMade.Latin("1 0 0 0 k 10 10 20 20 re f   ");
            string by85 = Eighty(drawing), by16 = string.Concat(drawing.Select(one => one.ToString("X2")));
            foreach (var (how, said, told) in new[]
                     {
                         ("ASCII85Decode", by85 + "~>", false), ("ASCII85Decode", by85.Insert(11, "\r\n ") + "~>", false), ("ASCII85Decode", by85, false),
                         ("ASCII85Decode", by85.Insert(11, "x") + "~>", true), ("ASCII85Decode", by85.Insert(11, "\u00e5") + "~>", true),
                         ("ASCII85Decode", Eighty(drawing.Take(28).ToArray()) + "!~>", true), // one letter says less than a byte
                         ("ASCIIHexDecode", by16 + ">", false), ("ASCIIHexDecode", by16.Insert(11, "\r\n ") + ">", false),
                         ("ASCIIHexDecode", by16.Insert(11, "x") + ">", true)
                     })
            {
                var seen = Look(Drawn("/Filter /" + how, PdfMade.Latin(said)));
                Assert.Equal((how + said, "cmyk 1", told), (how + said, Inks(seen), All(seen).Contains(Damaged)));
            }
        }

        [Fact]
        public void Programs_that_end_a_table_of_codes_a_bit_sooner_or_later_are_read()
        {
            var found = 0;
            foreach (var early in new[] { true, false })
                for (var length = 200; length < 900; length++)
                {
                    var drawing = PdfMade.Latin("1 0 0 0 k 10 10 20 20 re f %" + string.Concat(Enumerable.Range(0, length).Select(i => (char)(33 + i * (i / 7) % 90))));
                    byte[] sooner = Lzw(drawing, early), later = Lzw(drawing, early, true);
                    if (sooner.SequenceEqual(later)) continue; // only where the table outgrows its codes with the last letter
                    found++;
                    foreach (var data in new[] { sooner, later, sooner.Concat(PdfMade.Latin("\r\n")).ToArray() }) // or with the end of the line
                        Assert.Equal((early, length, ""), (early, length, All(Look(Drawn("/Filter /LZWDecode /DecodeParms << /EarlyChange " + (early ? 1 : 0) + " >>", data)))));
                }
            Assert.InRange(found, 3, 100);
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
                         ("/LZWDecode", lzw.Take(600).Concat(wrong).ToArray()), ("/LZWDecode", lzw.Take(9000).ToArray()),
                         ("/RunLengthDecode", new byte[] { 26 }.Concat(drawing.Take(27)).Concat(new byte[] { 100, 32, 32 }).ToArray()),
                         ("/RunLengthDecode", new byte[] { 26 }.Concat(drawing.Take(27)).Concat(new byte[] { 200 }).ToArray())
                     })
            {
                var said = Look(Drawn("/Filter " + filter, data));
                Assert.Equal("cmyk 1", Inks(said));
                Assert.Contains(Damaged, All(said));
            }
            Assert.Equal("", All(Look(Drawn("/Filter /FlateDecode", flate))));
            foreach (var rows in new[] { "12 /Columns 0", "2 /Columns 0", "12 /Columns 99999999" }) // of nothing, and longer than any
                Assert.Contains(Damaged, All(Look(Drawn("/Filter /FlateDecode /DecodeParms << /Predictor " + rows + " >>", flate))));
            // A dot longer than its row: nothing comes before one.
            foreach (var kind in new[] { "2", "12" })
                Assert.DoesNotContain("error", Look(Drawn("/Filter /FlateDecode /DecodeParms << /Predictor " + kind + " /Columns 0." + new string('0', 299) + "1 /Colors 1" +
                                                          new string('0', 300) + " >>", flate)).ToString());
        }

        // ------------------------------------------------------------ packing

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
        private static byte[] Lzw(byte[] data, bool early, bool late = false)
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
            if (late && table.Count + 2 + (early ? 1 : 0) == 1 << bits) bits++; // as if the last one had made another entry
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

        /// <summary>Each number of a row, in so many bits, told from that of the dot before it, from the last to the first.</summary>
        private static byte[] Less(byte[] data, int row, int parts, int bits)
        {
            var said = (byte[])data.Clone();
            int Number(int at)
            {
                var number = 0;
                for (var bit = at; bit < at + bits; bit++) number = number << 1 | said[bit >> 3] >> (7 - (bit & 7)) & 1;
                return number;
            }
            for (var line = 0; line < data.Length / row; line++)
                for (var i = row * 8 / bits - 1; i >= parts; i--)
                {
                    int at = line * row * 8 + i * bits, number = Number(at) - Number(at - parts * bits);
                    for (var bit = 0; bit < bits; bit++)
                    {
                        int place = at + bit >> 3, shift = 7 - (at + bit & 7);
                        said[place] = (byte)(said[place] & ~(1 << shift) | (number >> (bits - 1 - bit) & 1) << shift);
                    }
                }
            return said;
        }

        /// <summary>Each byte of a row told from the one a dot before it.</summary>
        private static byte[] Differences(byte[] data, int row, int dot)
        {
            return data.Select((one, i) => (byte)(i % row >= dot ? one - data[i - dot] : one)).ToArray();
        }
    }
}
