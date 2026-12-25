using System;
using System.Collections.Generic;
using System.Linq;
using CorelMcp.Host;
using Xunit;

namespace CorelMcpHost.Tests
{
    /// <summary>
    /// A JPEG written bit by bit. Its codes are the plainest there are: whatever is said takes 8 bits, which are what is said.
    /// </summary>
    internal sealed class JpegMade
    {
        private readonly List<byte> _data = new List<byte> { 0xff, 0xd8 };
        private readonly List<bool> _bits = new List<bool>();

        /// <param name="wide">How many dots it is wide.</param>
        /// <param name="high">How many it is high.</param>
        /// <param name="parts">How many colours it is written in, all as fine as each other.</param>
        /// <param name="kind">Which of its ways it is written in; 0: at once.</param>
        /// <param name="way">How its colours were mixed, as Adobe's programs say it; null: nothing is said.</param>
        /// <param name="scale">What the first number of a square is multiplied by: 8 is one step of light.</param>
        public JpegMade(int wide, int high, int parts, int kind = 0, int? way = null, int scale = 8)
        {
            if (way != null) Part(0xee, PdfMade.Latin("Adobe\0d\0\0\0\0").Concat(new[] { (byte)way }).ToArray());
            Part(0xdb, new byte[] { 0 }.Concat(Enumerable.Repeat((byte)scale, 64)).ToArray());
            Part(0xc0 + kind, new[] { 8, high >> 8, high & 255, wide >> 8, wide & 255, parts }
                .Concat(Enumerable.Range(1, parts).SelectMany(id => new[] { id, 0x11, 0 })).Select(one => (byte)one).ToArray());
            foreach (var table in new[] { 0x00, 0x10 })
                Part(0xc4, new[] { table, 0, 0, 0, 0, 0, 0, 0, 255, 0, 0, 0, 0, 0, 0, 0, 0 }.Concat(Enumerable.Range(0, 255)).Select(one => (byte)one).ToArray());
        }

        public JpegMade Part(int kind, params byte[] said)
        {
            _data.AddRange(new byte[] { 0xff, (byte)kind, (byte)(said.Length + 2 >> 8), (byte)(said.Length + 2) });
            _data.AddRange(said);
            return this;
        }

        /// <summary>One pass over so many of its colours from now on: which numbers of a square, and which of their bits.</summary>
        public JpegMade Pass(int parts, int low = 0, int high = 63, int bits = 0)
        {
            End();
            return Part(0xda, new[] { parts }.Concat(Enumerable.Range(1, parts).SelectMany(id => new[] { id, 0 })).Concat(new[] { low, high, bits })
                .Select(one => (byte)one).ToArray());
        }

        public JpegMade Bits(int count, int said)
        {
            for (var bit = count - 1; bit >= 0; bit--) _bits.Add((said >> bit & 1) != 0);
            return this;
        }

        public JpegMade Say(params int[] codes)
        {
            foreach (var code in codes) Bits(8, code);
            return this;
        }

        /// <summary>How much lighter a square is than the one before it, and nothing more of it.</summary>
        public JpegMade Lighter(int by)
        {
            return Mean(by).Say(0);
        }

        public JpegMade Mean(int by)
        {
            var size = 0;
            while (Math.Abs(by) >> size != 0) size++;
            return Say(size).Bits(size, by < 0 ? by + (1 << size) - 1 : by);
        }

        /// <summary>The bits so far written out, the last byte filled up with ones.</summary>
        private void End()
        {
            while (_bits.Count % 8 != 0) _bits.Add(true);
            for (var at = 0; at < _bits.Count; at += 8)
            {
                var one = 0;
                for (var bit = 0; bit < 8; bit++) one = one << 1 | (_bits[at + bit] ? 1 : 0);
                _data.Add((byte)one);
                if (one == 0xff) _data.Add(0);
            }
            _bits.Clear();
        }

        /// <summary>A count begun anew.</summary>
        public JpegMade Restart(int number)
        {
            End();
            _data.AddRange(new byte[] { 0xff, (byte)(0xd0 + number) });
            return this;
        }

        public byte[] Bytes()
        {
            End();
            return _data.Concat(new byte[] { 0xff, 0xd9 }).ToArray();
        }

        /// <summary>One whose squares of 8 dots are each in one colour, row by row, and what each of its parts says 0 to 255.</summary>
        public static byte[] Flat(int wide, int high, int? way, params byte[][] squares)
        {
            var made = new JpegMade(wide * 8, high * 8, squares[0].Length, way: way).Pass(squares[0].Length);
            var before = Enumerable.Repeat((byte)128, squares[0].Length).ToArray();
            foreach (var square in squares)
            {
                for (var i = 0; i < square.Length; i++) made.Lighter(square[i] - before[i]);
                before = square;
            }
            return made.Bytes();
        }
    }

    /// <summary>A JPEG is gone through as programs that show it do, and what is no picture isn't taken for one.</summary>
    public sealed class JpegTests
    {
        private static Jpeg Read(byte[] data)
        {
            return new Jpeg(data, 0, data.Length, new Looking());
        }

        private static string Light(Jpeg jpeg, int plane = 0)
        {
            return string.Join(" ", jpeg.Planes[plane].Light);
        }

        [Fact]
        public void Each_square_is_as_light_as_it_is_written()
        {
            var jpeg = Read(JpegMade.Flat(3, 2, null, new byte[] { 0 }, new byte[] { 255 }, new byte[] { 128 }, new byte[] { 127 }, new byte[] { 1 }, new byte[] { 254 }));
            Assert.Equal((24, 16, null, "0 255 128 127 1 254"), (jpeg.Wide, jpeg.High, jpeg.Fault, Light(jpeg)));
            // A picture that isn't whole squares wide has them whole all the same; a square's other numbers say nothing of its mean.
            jpeg = Read(new JpegMade(17, 1, 1).Pass(1).Mean(10).Say(0x02).Bits(2, 3).Say(0xf0, 0x51).Bits(1, 0).Say(0).Lighter(-20).Lighter(5).Bytes());
            Assert.Equal((17, 1, null, "138 118 123"), (jpeg.Wide, jpeg.High, jpeg.Fault, Light(jpeg)));
            // All 64 numbers of a square: then it is over by itself.
            var full = new JpegMade(16, 8, 1).Pass(1).Mean(7);
            for (var k = 1; k < 64; k++) full.Say(0x01).Bits(1, k & 1);
            Assert.Equal((null, "135 131"), (Read(full.Lighter(-4).Bytes()).Fault, Light(Read(full.Bytes()))));
        }

        [Fact]
        public void One_written_in_steps_is_read_step_by_step()
        {
            // Its first numbers but for their last bit, then that bit; then the others, a square a time or many that have none.
            var jpeg = Read(new JpegMade(24, 8, 1, 2).Pass(1, 0, 0, 0x01).Mean(20).Mean(-10).Mean(0).Pass(1, 0, 0, 0x10).Bits(3, 5)
                .Pass(1, 1, 5, 0x01).Say(0x11).Bits(1, 1).Say(0x00).Say(0x10).Bits(1, 0)
                .Pass(1, 6, 63, 0x01).Say(0xf0, 0x61).Bits(1, 1).Say(0x10).Bits(1, 1).Bytes());
            Assert.Equal((null, "168 148 148"), (jpeg.Fault, Light(jpeg)));
            // A number that is there only from the second step on is sharpened in the third, before the next one comes.
            jpeg = Read(new JpegMade(8, 8, 1, 2).Pass(1, 0, 0).Mean(9).Pass(1, 1, 63, 0x02).Say(0).Pass(1, 1, 63, 0x21).Say(0x01).Bits(1, 1).Say(0)
                .Pass(1, 1, 63, 0x10).Say(0x01).Bits(2, 3).Say(0).Bytes());
            Assert.Equal((null, "137"), (jpeg.Fault, Light(jpeg)));

            // Much in every square, sharpened twice; a bit read too much or too little and nothing after it is right.
            var photo = Read(Convert.FromBase64String(Textured));
            Assert.Equal((24, 16, (string)null), (photo.Wide, photo.High, photo.Fault));
            Assert.All(photo.Planes[0].Light.Zip(new[] { 63.9, 130.4, 195.1, 67.9, 138.8, 197.6 }, (is_, was) => Math.Abs(is_ - was)), off => Assert.InRange(off, 0, 1.5));
        }

        /// <summary>24 by 16 dots, lighter from left to right, with much noise.</summary>
        private const string Textured = "/9j/4AAQSkZJRgABAQAAAQABAAD/2wBDAAQDAwMDAgQDAwMEBAQFBgoGBgUFBgwICQcKDgwPDg4MDQ0PERYTDxAVEQ0NExoTFRcYGRkZDxIbHR" +
            "sYHRYYGRj/wgALCAAQABgBAREA/8QAFQABAQAAAAAAAAAAAAAAAAAABwb/2gAIAQEAAAABP0JBAEe6/8QAGxAAAgIDAQAAAAAAAAAAAAAAAQIDBAAFERL/2gAIAQEA" +
            "AQUCqGTuvZmt1fMq01EmURwa9oxn/8QAJBAAAgEDBAAHAAAAAAAAAAAAAQIRAAMSIjFBUSFhcZHB8PH/2gAIAQEABj8CztXoDL3Ed/PvQJuMo2QtPcRWei" +
            "Mg0nZj9/KKtdm6W4fYc0XthGBYoF68o9fGiM8o1SzAc7zX/8QAHBABAAIDAQEBAAAAAAAAAAAAAREhMUFRAGGh/9oACAEBAAE/IUhpGDNDIs50ZTsKo1JT" +
            "EMglZ6pcSPlJsEuuTlnUuHK9Hq5RWYsDSIRGTNVT7QHUXdCop+J8iQyuYVfEvfde/9oACAEBAAAAEEf/xAAbEAEBAQACAwAAAAAAAAAAAAABESEAMUFRYf" +
            "/aAAgBAQABPxBfeEKAKkQe0QbKPJHL7RSS0IimnQAk165Yx9CmuEwUF0sJUSBdFwIRBxE7B6EVejRgRFOWmrmQHWpUCF8tf//Z";

        [Fact]
        public void What_no_picture_has_is_damage()
        {
            string Fault(JpegMade made) => Read(made.Bytes()).Fault;
            JpegMade One(int kind = 0, int scale = 8) => new JpegMade(8, 8, 1, kind, scale: scale);
            Assert.Null(Fault(One().Pass(1).Lighter(9)));
            // More numbers than a square has, one too large, light that is none.
            Assert.Null(Fault(One().Pass(1).Mean(9).Say(0xf1).Bits(1, 1).Say(0xf1).Bits(1, 1).Say(0xf1).Bits(1, 1).Say(0xe1).Bits(1, 1).Say(0)));
            Assert.Equal("is damaged", Fault(One().Pass(1).Mean(9).Say(0xf1).Bits(1, 1).Say(0xf1).Bits(1, 1).Say(0xf1).Bits(1, 1).Say(0xf1).Bits(1, 1).Say(0)));
            Assert.Equal("is damaged", Fault(One().Pass(1).Mean(9).Say(0x0b).Bits(11, 1).Say(0)));
            Assert.Equal("is damaged", Fault(One().Pass(1).Mean(9).Say(0x0b).Bits(11, 1).Say(0)));
            Assert.Equal("is damaged", Fault(One().Pass(1).Say(12).Bits(12, 4000).Say(0)));
            Assert.Null(Fault(One(scale: 32).Pass(1).Lighter(127)));
            Assert.Equal("is damaged", Fault(One(scale: 32).Pass(1).Lighter(140)));
            Assert.Equal("is damaged", Fault(One(scale: 32).Pass(1).Lighter(-140)));
            // Steps that aren't: past the last number of the step, a bit more of several bits.
            Assert.Null(Fault(One(2).Pass(1).Mean(9).Pass(1, 1, 5).Say(0x41).Bits(1, 1)));
            Assert.Equal("is damaged", Fault(One(2).Pass(1, 0, 0).Mean(9).Pass(1, 1, 5).Say(0x51).Bits(1, 1)));
            Assert.Null(Fault(One(2).Pass(1, 0, 0).Mean(9).Pass(1, 1, 5, 0x10).Say(0x01).Bits(1, 1).Say(0)));
            Assert.Equal("is damaged", Fault(One(2).Pass(1, 0, 0).Mean(9).Pass(1, 1, 5, 0x10).Say(0x02).Bits(2, 1).Say(0)));
            Assert.Equal("is damaged", Fault(One(2).Pass(1, 5, 1).Say(0)));
            // Much after it that nobody reads, and a pass over a colour there is none of.
            Assert.Equal("is damaged", Fault(One().Pass(1).Lighter(9).Say(Enumerable.Repeat(1, 40).ToArray()).Pass(1).Lighter(9)));
            Assert.Equal("is damaged", Fault(One().Pass(2).Lighter(9)));
        }

        /// <summary>The parts of the smallest there is: a square 9 steps lighter than the middle, by tables of one word each.</summary>
        private static readonly string[] Small =
        {
            "FFD8", "FFDB0043 00 08*64", "FFC0000B 08 0008 0008 01 011100", "FFC40014 00 01 00*15 04", "FFC40014 10 01 00*15 00",
            "FFDA0008 01 0100 003F00", "4B", "FFD9"
        };

        /// <summary>That one with another part in the place of one of its own.</summary>
        private static Jpeg Small_with(int part, string other)
        {
            var bytes = string.Join(" ", Small.Select((one, i) => i == part ? other : one)).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries)
                .SelectMany(one => Enumerable.Repeat(one.Split('*')[0], one.Contains("*") ? int.Parse(one.Split('*')[1]) : 1))
                .SelectMany(one => Enumerable.Range(0, one.Length / 2).Select(i => Convert.ToByte(one.Substring(2 * i, 2), 16)));
            return Read(bytes.ToArray());
        }

        [Theory]
        [InlineData(0, "FFD8", "137")]
        [InlineData(1, "FFDB0083 10 0010*64", "146")] // its steps in two bytes each
        [InlineData(1, "FFDB0083 10 0010*64 FFDB0043 01 08*64", "146")] // another table, which nothing goes by
        [InlineData(7, "", "137")] // some leave out the word that it has ended
        [InlineData(7, "FF01 FFD9", "137")] // a word that says nothing
        [InlineData(7, "FFFFFFD9", "137")]
        public void A_small_one_is_as_light_as_it_is_written(int part, string other, string light)
        {
            var jpeg = Small_with(part, other);
            Assert.Equal((null, light), (jpeg.Fault, Light(jpeg)));
        }

        [Theory]
        [InlineData(0, "FED8", "is damaged")]
        [InlineData(0, "FFD0", "is damaged")]
        [InlineData(1, "FFDB0001", "is damaged")] // shorter than what says how long it is
        [InlineData(1, "FFDB0042 00 08*63", "is damaged")]
        [InlineData(1, "FFDB0082 10 0008*63 00", "is damaged")]
        [InlineData(2, "", "is damaged")] // nothing says how large it is
        [InlineData(2, "FFC0000B 08 0008 0008 01 011100 FFC0000B 08 0008 0008 01 011100", "is damaged")]
        [InlineData(2, "FFC00007 08 0008 0008", "is damaged")]
        [InlineData(2, "FFC0000B 08 0008 0008 02 011100", "is damaged")] // of two colours, and one is told of
        [InlineData(2, "FFC0000B 08 0008 0000 01 011100", "is damaged")]
        [InlineData(2, "FFC00008 08 0008 0008 00", "is damaged")]
        [InlineData(2, "FFC0000B 08 0008 0008 01 010100", "is damaged")]
        [InlineData(2, "FFC0000B 08 0008 0008 01 015100", "is damaged")]
        [InlineData(2, "FFC0000B 08 0008 0008 01 011000", "is damaged")]
        [InlineData(2, "FFC0000B 08 0008 0008 01 011500", "is damaged")]
        [InlineData(3, "", "is damaged")] // a table it goes by is missing
        [InlineData(4, "", "is damaged")]
        [InlineData(5, "FFDA0002", "is damaged")]
        [InlineData(5, "FFDA0006 00 003F00", "is damaged")]
        [InlineData(5, "FFDA0007 01 0100 003F", "is damaged")]
        [InlineData(5, "", "breaks off")] // what it tells of never comes
        [InlineData(6, "", "breaks off")]
        [InlineData(7, "FFDB00", "breaks off")]
        [InlineData(7, "FFDB0043 00", "breaks off")]
        public void A_head_that_says_what_cannot_be_is_told(int part, string other, string fault)
        {
            Assert.Equal(fault, Small_with(part, other).Fault);
        }

        [Fact]
        public void One_that_is_not_whole_is_told_whatever_is_missing()
        {
            Assert.Equal("breaks off", Read(new byte[] { 0xff, 0xd8, 0xff }).Fault);
            Assert.Equal("breaks off", Read(new byte[] { 0xff, 0xd8, 0xff, 0xd9 }).Fault);
            Assert.Equal("breaks off", Read(new JpegMade(8, 8, 2).Pass(1).Lighter(9).Bytes()).Fault); // its second colour
            Assert.Equal("breaks off", Read(new JpegMade(8, 8, 1, 2).Pass(1, 1, 5).Say(0).Bytes()).Fault); // the first step
            Assert.Equal("is damaged", Read(new JpegMade(8, 8, 1, 2).Pass(1, 0, 0, 0x0e).Mean(9).Bytes()).Fault); // finer than there is
            // What sharpens a square comes colour by colour.
            Assert.Equal("is damaged", Read(new JpegMade(8, 8, 2, 2).Pass(2, 0, 0).Mean(9).Mean(9).Pass(2, 1, 5).Say(0, 0).Bytes()).Fault);
        }

        [Fact]
        public void Where_the_count_begins_anew_nothing_before_it_counts()
        {
            JpegMade Three(int first, int second) => new JpegMade(24, 8, 1).Part(0xdd, 0, 1).Pass(1).Lighter(50).Restart(first).Lighter(20).Restart(second).Lighter(-30);
            Assert.Equal((null, "178 148 98"), (Read(Three(0, 1).Bytes()).Fault, Light(Read(Three(0, 1).Bytes()))));
            Assert.Equal("is damaged", Read(Three(0, 2).Bytes()).Fault); // one is lost
            Assert.Equal("is damaged", Read(Three(1, 2).Bytes()).Fault);
            var whole = Three(0, 1).Bytes();
            int second = whole.Length - 1 - Array.IndexOf(Enumerable.Reverse(whole).ToArray(), (byte)0xd1);
            Assert.Equal("breaks off", Read(whole.Take(second - 1).ToArray()).Fault); // and nothing begins
            var filled = Read(whole.Take(second - 1).Concat(new byte[] { 0xff, 0xff }).Concat(whole.Skip(second - 1)).ToArray());
            Assert.Equal((null, "178 148 98"), (filled.Fault, Light(filled))); // a word may have more of its first byte before it
            var missing = new JpegMade(24, 8, 1).Part(0xdd, 0, 1).Pass(1).Lighter(50).Lighter(20).Lighter(-30);
            Assert.Equal("is damaged", Read(missing.Bytes()).Fault);
        }

        [Fact]
        public void A_size_that_no_data_has_room_for_takes_no_memory()
        {
            var jpeg = Read(new JpegMade(60000, 60000, 1).Pass(1).Lighter(9).Bytes());
            Assert.Equal(("breaks off", 0), (jpeg.Fault, jpeg.Planes.Length));
            Assert.True(Read(new JpegMade(65535, 65535, 3).Pass(3).Lighter(9).Bytes()).Closed);
        }

        [Fact]
        public void Kinds_that_are_not_gone_through_are_told_apart()
        {
            foreach (var kind in new[] { 3, 5, 9, 10, 11, 15 })
                Assert.True(Read(new JpegMade(8, 8, 1, kind).Pass(1).Lighter(9).Bytes()).Closed);
            foreach (var frame in new[] { "FFC0000B 0C 0008 0008 01 011100", "FFC0000B 08 0000 0008 01 011100" }) // 12 bits a dot; its height is told at its end
                Assert.True(Small_with(2, frame).Closed);
            Assert.False(Read(new JpegMade(8, 8, 1, 1).Pass(1).Lighter(9).Bytes()).Closed);
            Assert.False(Read(new JpegMade(8, 8, 1).Part(0xc8, 1).Pass(1).Lighter(9).Bytes()).Closed); // kept for later, it says nothing
        }
    }
}
