using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using CorelMcp;
using CorelMcp.Host;
using CorelMcp.Json;
using CorelMcp.Tools;
using Xunit;
using corel = Corel.Interop.VGCore;

namespace CorelMcpHost.Tests
{
    /// <summary>
    /// QR codes and barcodes, square by square. What they should be was worked out by python-qrcode and python-barcode;
    /// checks/codes.py holds thousands more to them and to a reader.
    /// </summary>
    [Collection("corel thread")]
    public sealed class BarcodeTests
    {
        private const string Address = "https://example.com/p/KK-2026-0148";

        private readonly FakeCorel _fake = new FakeCorel();
        private readonly ToolRegistry _registry = ToolCatalog.Build();

        public BarcodeTests(CorelThread thread)
        {
            thread.Use(_fake);
            HostContext.Settings = new HostSettings();
            _fake.Doc.Unit = corel.cdrUnit.cdrMillimeter;
            Notes.Take();
        }

        private static string Short(string text)
        {
            using (var sum = SHA256.Create())
                return string.Concat(sum.ComputeHash(Encoding.UTF8.GetBytes(text)).Take(8).Select(one => one.ToString("x2")));
        }

        private static string Digits(int many)
        {
            return string.Concat(Enumerable.Range(0, many).Select(i => (char)('0' + i % 10)));
        }

        // ------------------------------------------------------------ what is dark

        [Fact]
        public void The_smallest_of_all_square_by_square()
        {
            Assert.Equal(
                "111111100010001111111\n100000100010101000001\n101110101001101011101\n101110101110001011101\n101110100111001011101\n" +
                "100000100101101000001\n111111101010101111111\n000000000111000000000\n000110110101100001100\n001101001000110111001\n" +
                "011111101010001101001\n001101000100100110000\n101100111110000111100\n000000001100011000101\n111111101000010001100\n" +
                "100000100101001000101\n101110101011111010101\n101110101111111110000\n101110100101010111011\n100000100010000101001\n" +
                "111111100101010110110", Barcode.Of("7", "qr", "H").ToString());
        }

        /// <summary>The most digits each version holds, as the standard's table has it, and all forty together.</summary>
        [Theory]
        [InlineData('L', "9a7bd955a665b0dd", "41 77 127 187 255 322 370 461 552 652 772 883 1022 1101 1250 1408 1548 1725 1903 2061 2232 2409 2620 2812 " +
                         "3057 3283 3517 3669 3909 4158 4417 4686 4965 5253 5529 5836 6153 6479 6743 7089")]
        [InlineData('M', "1bb0c8b083c5c775", "34 63 101 149 202 255 293 365 432 513 604 691 796 871 991 1082 1212 1346 1500 1600 1708 1872 2059 2188 " +
                         "2395 2544 2701 2857 3035 3289 3486 3693 3909 4134 4343 4588 4775 5039 5313 5596")]
        [InlineData('Q', "5ac25ad65b1da8b1", "27 48 77 111 144 178 207 259 312 364 427 489 580 621 703 775 876 948 1063 1159 1224 1358 1468 1588 1718 " +
                         "1804 1933 2085 2181 2358 2473 2670 2805 2949 3081 3244 3417 3599 3791 3993")]
        [InlineData('H', "60e4796d76aa836d", "17 34 58 82 106 139 154 202 235 288 331 374 427 468 530 602 674 746 813 919 969 1056 1108 1228 1286 1425 " +
                         "1501 1581 1677 1782 1897 2022 2157 2301 2361 2524 2625 2735 2927 3057")]
        public void Each_version_holds_what_the_standard_says(char level, string all, string most)
        {
            var codes = most.Split(' ').Select(many => Barcode.Of(Digits(int.Parse(many)), "qr", level.ToString())).ToArray();
            Assert.Equal(Enumerable.Range(1, 40).Select(version => version * 4 + 17), codes.Select(code => code.Dark.GetLength(0)));
            Assert.All(codes, code => Assert.Equal(level.ToString(), code.Correction));
            Assert.Equal(all, Short(string.Join("\n\n", codes.Select(code => code.ToString()))));
            Assert.Equal(25, Barcode.Of(Digits(int.Parse(most.Split(' ')[0]) + 1), "qr", level.ToString()).Dark.GetLength(0));
            var last = int.Parse(most.Split(' ').Last());
            Assert.Contains("is too long for a QR code", Assert.Throws<ToolArgumentException>(
                () => Barcode.Of(Digits(last + 1), "qr", level.ToString())).Message);
        }

        [Theory]
        [InlineData("HELLO WORLD", 1, "Q", "Q", 1, "453d0cc77a27d60d")]
        [InlineData(Address, 1, null, "M", 3, "b00bd74cee18a8fc")]
        [InlineData("Փոքր կռունկ ԿԿ-2", 1, "l", "L", 2, "2781d4a9a43b32e7")]
        [InlineData("HELLO WORLD", 1, "L", "Q", 1, "453d0cc77a27d60d")] // more than was asked, where there is room
        [InlineData("KK-2026-0148", 1, " h", "H", 2, "05cee766c661a939")]
        [InlineData("a", 230, "L", "L", 9, "6e0b0e0a6113f4a8")]
        [InlineData("a", 231, "L", "L", 10, "cd7cf4ddc49781dc")]
        [InlineData("order-00000103", 1, "M", "M", 1, "244ca21739da2dbd")] // the least bad of its masks only because it isn't too dark
        [InlineData("HELLO WORLD", 50, "M", "M", 15, "7767fb85ac39d0d4")]
        public void Letters_are_said_in_as_little_as_they_take(string text, int times, string asked, string corrects, int version, string squares)
        {
            text = string.Concat(Enumerable.Repeat(text, times));
            var code = Barcode.Of(text, null, asked);
            Assert.Equal((text, corrects, version * 4 + 17, squares), (code.Text, code.Correction, code.Dark.GetLength(1), Short(code.ToString())));
            Assert.Equal(code.ToString(), Barcode.Of(text, "QR-Code", asked).ToString());
        }

        [Fact]
        public void An_EAN_is_told_by_its_bars_and_its_last_digit()
        {
            const string bars = "10100011010100111010111101111010001001011001101010100001010000101000010111010010000101100110101";
            var one = Barcode.Of("4006381333931", "EAN-13");
            Assert.Equal((bars, "4006381333931"), (one.ToString().Split('\n')[0], one.Text));
            Assert.Equal("101" + new string('0', 42) + "01010" + new string('0', 42) + "101", one.ToString().Split('\n')[1]); // the longer ones
            var all = Enumerable.Range(0, 10).Select(first => Barcode.Of(" " + first + "00638133393 ", "ean13")).ToArray();
            Assert.Equal("5 4 3 2 1 0 9 8 7 6", string.Join(" ", all.Select(code => code.Text.Last())));
            Assert.Equal("9c32ea1ffbf4e045", Short(string.Join("\n", all.Select(code => code.ToString().Split('\n')[0]))));

            var small = Barcode.Of("9638507", "ean8");
            Assert.Equal("96385074", small.Text);
            Assert.Equal(new[] { "1010001011010111101111010110111010101001110111001010001001011100101",
                                 "101" + new string('0', 28) + "01010" + new string('0', 28) + "101" }, small.ToString().Split('\n'));
        }

        [Theory]
        [InlineData("KK-2026-0148", "110100100001011000111010110001110100110111001011101111011001001110111001001101011110111010011011100101110111101100110110011101110110100001011001100011101011")]
        [InlineData("1234567890", "110100111001011001110010001011000111000101101100001010011011110110100111100101100011101011")]
        [InlineData("a1", "110100100001001011000010011100110101111011101100011101011")]
        [InlineData("99", "1101001110010111011110111010111101100011101011")]
        [InlineData("A12B", "1101001000010100011000100111001101100111001010001011000110111000101100011101011")]
        [InlineData("~ ", "110100100001000101111011011001100101111010001100011101011")]
        public void Code_128_says_digits_in_pairs_where_that_is_shorter(string text, string bars)
        {
            var code = Barcode.Of(text, "Code 128");
            Assert.Equal((bars, text), (code.ToString(), code.Text));
        }

        [Theory]
        [InlineData(" ", "qr", null, "'text' is empty: nothing could be read off it.")]
        [InlineData("a", "aztec", null, "'kind' is qr, ean13, ean8 or code128, not 'aztec'.")]
        [InlineData("a", "qr", "X", "'correction' is L, M, Q or H, not 'X'.")]
        [InlineData("a", "qr", "LM", "'correction' is L, M, Q or H, not 'LM'.")]
        [InlineData("a", "code128", "M", "'correction' is for a QR code; bars have none.")]
        [InlineData("12345", "ean13", null, "An EAN-13 is 13 digits (the last one, which checks the others, may be left out), not '12345'.")]
        [InlineData("40063813339a", "ean13", null, "An EAN-13 is 13 digits (the last one, which checks the others, may be left out), not '40063813339a'.")]
        [InlineData("400638-133393", "ean13", null, "An EAN-13 is 13 digits (the last one, which checks the others, may be left out), not '400638-133393'.")]
        [InlineData("400638133393", "ean8", null, "An EAN-8 is 8 digits (the last one, which checks the others, may be left out), not '400638133393'.")]
        [InlineData("4006381333932", "ean13", null, "The last digit of 4006381333932 doesn't fit the others: one of them is wrong, or it is 4006381333931.")]
        [InlineData("N\t5", "code128", null, "Code 128 has Latin letters, digits and signs, and no '\t': a QR code (kind qr) has any letters.")]
        [InlineData("N° 5", "code128", null, "Code 128 has Latin letters, digits and signs, and no '°': a QR code (kind qr) has any letters.")]
        public void What_no_code_can_be_made_of_is_refused(string text, string kind, string correction, string said)
        {
            Assert.Equal(said, Assert.Throws<ToolArgumentException>(() => Barcode.Of(text, kind, correction)).Message);
        }

        // ------------------------------------------------------------ how it is drawn

        /// <summary>What outlines hold: how many times each square lies in them, by the way they run.</summary>
        private static int[,] Held(IEnumerable<IReadOnlyList<(int x, int y)>> outlines, int wide, int high)
        {
            var held = new int[wide, high];
            var sides = new HashSet<(int, int, bool)>();
            foreach (var outline in outlines)
                for (var i = 0; i < outline.Count; i++)
                {
                    var (from, to) = (outline[i], outline[(i + 1) % outline.Count]);
                    Assert.True(from.x == to.x != (from.y == to.y), "aslant");
                    Assert.True(from.x == to.x != (to.x == outline[(i + 2) % outline.Count].x), "no corner");
                    for (var x = Math.Min(from.x, to.x); x < Math.Max(from.x, to.x); x++) Assert.True(sides.Add((x, from.y, true)), "twice");
                    for (var y = Math.Min(from.y, to.y); y < Math.Max(from.y, to.y); y++)
                    {
                        Assert.True(sides.Add((from.x, y, false)), "twice");
                        for (var x = from.x; x < wide; x++) held[x, y] += to.y < from.y ? 1 : -1;
                    }
                }
            return held;
        }

        [Fact]
        public void The_outlines_hold_the_dark_and_nothing_else()
        {
            var any = new Random(7);
            for (var one = 0; one < 200; one++)
            {
                int wide = any.Next(1, 14), high = any.Next(1, 14), part = any.Next(1, 10);
                var dark = new bool[wide, high];
                for (var x = 0; x < wide; x++)
                    for (var y = 0; y < high; y++) dark[x, y] = any.Next(10) < part;
                var held = Held(Barcode.Outlines(dark), wide, high);
                for (var x = 0; x < wide; x++)
                    for (var y = 0; y < high; y++) Assert.Equal(dark[x, y] ? 1 : 0, held[x, y]);
            }
            // Two that only touch at a corner stay two; a ring has an outline within.
            Assert.Equal(new[] { 4, 4 }, Barcode.Outlines(new[,] { { true, false }, { false, true } }).Select(outline => outline.Count));
            Assert.Equal(new[] { 4, 4 }, Barcode.Outlines(new[,] { { true, true, true }, { true, false, true }, { true, true, true } })
                .Select(outline => outline.Count));
        }

        private JsonObject Call(params (string name, JsonValue value)[] given)
        {
            Assert.True(_registry.TryGet("create_barcode", out var tool));
            var args = new JsonObject();
            foreach (var one in given) args[one.name] = one.value;
            tool.Check(args);
            return (JsonObject)tool.Handler(args);
        }

        [Fact]
        public void It_is_drawn_where_and_as_large_as_asked()
        {
            var said = Call(("text", Address), ("x", 60), ("y", 10), ("width", 43.5));
            Assert.Equal(1.5, said["module"].Value<double>(), 9);
            Assert.Equal((6.0, "M"), (said["quietZone"].Value<double>(), said["correction"].AsString()));
            Assert.False(said.ContainsKey("digits"));
            var code = Barcode.Of(Address);
            var squares = _fake.Drawn.Select(outline => outline.Select(corner =>
                ((int)Math.Round((corner.x - 60) / 1.5), (int)Math.Round((53.5 - corner.y) / 1.5))).ToList()).ToList();
            Assert.All(_fake.Drawn.SelectMany(outline => outline), corner => Assert.Equal(0, Math.IEEERemainder(corner.x - 60, 1.5), 9));
            var held = Held(squares, 29, 29);
            for (var x = 0; x < 29; x++)
                for (var y = 0; y < 29; y++) Assert.Equal(code.Dark[x, y] ? 1 : 0, held[x, y]);
            Assert.Equal(new[]
            {
                "layer.CreateCurve(curve)", "app.CreateCMYKColor(0, 0, 0, 100)", "fill.ApplyUniformFill(color)", "outline.SetNoOutline()",
                "shape1.set_Name(QR " + Address + ")"
            }, _fake.Calls.SkipWhile(call => !call.StartsWith("layer.")));
            Assert.Equal(_fake.Drawn.Count, _fake.Calls.Count(call => call == "path.set_Closed(True)"));
            Assert.Empty(Notes.Take());

            // A long text names it only by its beginning.
            foreach (var (text, name) in new[] { (new string('7', 60), new string('7', 60)), (new string('7', 61), new string('7', 60) + "…") })
            {
                Call(("text", text), ("x", 0), ("y", 0), ("width", 50));
                Assert.Contains(_fake.Calls, call => call.EndsWith(".set_Name(QR " + name + ")"));
            }
        }

        [Fact]
        public void Bars_are_as_high_as_asked_and_those_that_guard_an_EAN_reach_below_the_others()
        {
            Assert.Equal("4006381333931", Call(("text", "400638133393"), ("x", 10), ("y", 20), ("width", 38), ("kind", "ean13"), ("height", 25))["digits"].AsString());
            string Ends() => string.Join(" ", _fake.Drawn.Select(bar => bar.Min(at => at.y).ToString("0.##", CultureInfo.InvariantCulture)).GroupBy(at => at).Select(at => at.Count() + "x" + at.Key));
            Assert.Equal("6x20 24x22", Ends());
            Assert.Equal((10.0, 48.0, 45.0), (_fake.Drawn.Min(bar => bar.Min(at => at.x)), _fake.Drawn.Max(bar => bar.Max(at => at.x)), _fake.Drawn.Min(bar => bar.Max(at => at.y))));

            // As high as the standard has it, when nobody says; never upside down.
            Call(("text", "4006381333931"), ("x", 0), ("y", 0), ("width", 95), ("kind", "ean13"));
            Assert.Equal((74.1, "6x0 24x5"), (Math.Round(_fake.Drawn.Max(bar => bar.Max(at => at.y)), 6), Ends()));
            Call(("text", "4006381333931"), ("x", 0), ("y", 0), ("width", 95), ("kind", "ean13"), ("height", 4));
            Assert.Equal("6x0 24x2", Ends());
            var said = Call(("text", "KK-1"), ("x", 0), ("y", 1), ("width", 40), ("kind", "code128"));
            Assert.Equal((10, 1.0, 11.0), (Math.Round(said["quietZone"].Value<double>() / said["module"].Value<double>()), _fake.Drawn.Min(bar => bar.Min(at => at.y)), _fake.Drawn.Max(bar => bar.Max(at => at.y))));
            Assert.False(said.ContainsKey("digits") || said.ContainsKey("correction"));
            Assert.Empty(Notes.Take());
        }

        [Theory]
        [InlineData("qr", 21, null)]
        [InlineData("qr", 8.4, null)]
        [InlineData("qr", 5, "The smallest part of the QR code is 0.238 mm wide; under 0.4 mm phones begin to fail. 8.4 mm is wide enough for this text.")]
        [InlineData("ean8", 17.7, null)]
        [InlineData("ean8", 17, "The smallest part of the EAN-8 code is 0.254 mm wide; under 0.264 mm scanners begin to fail. 17.7 mm is wide enough for this text.")]
        [InlineData("code128", 14, "The smallest part of the Code 128 code is 0.177 mm wide; under 0.25 mm scanners begin to fail. 19.8 mm is wide enough for this text.")]
        public void One_too_small_to_be_read_is_told_of(string kind, double width, string note)
        {
            Call(("text", "96385074"), ("x", 0), ("y", 0), ("width", width), ("kind", kind));
            Assert.Equal(note == null ? new string[0] : new[] { note }, Notes.Take());
            _fake.Doc.Unit = corel.cdrUnit.cdrInch;
            Call(("text", "96385074"), ("x", 0), ("y", 0), ("width", width / 25.4), ("kind", kind));
            Assert.Equal(note == null ? new string[0] : new[] { note }, Notes.Take());
        }

        [Fact]
        public void A_size_that_is_none_is_refused_before_anything_is_drawn()
        {
            string Refused(params (string name, JsonValue value)[] given) => Assert.Throws<ToolArgumentException>(
                () => Call(given.Concat(new (string, JsonValue)[] { ("text", "12345670"), ("x", 0), ("y", 0) }).ToArray())).Message;
            Assert.Equal("'width' must be more than 0.", Refused(("width", 0)));
            Assert.Equal("'width' must be more than 0.", Refused(("width", -5), ("kind", "ean8"), ("height", 5)));
            Assert.Equal("'height' must be more than 0.", Refused(("width", 20), ("kind", "ean8"), ("height", 0)));
            Assert.Equal("'height' is for bars: a QR code is as high as it is wide.", Refused(("width", 20), ("height", 20)));
            Assert.DoesNotContain(_fake.Calls, call => call.Contains("Curve"));
        }

        [Fact]
        public void Code_draws_one_as_the_tool_does()
        {
            var said = ScriptRunner.Run("var qr = Barcode(\"" + Address + "\", 5, 5, 29); print(qr.Name); Barcode(\"KK-1\", 0, 0, 40, \"code128\", 12); " +
                                        "return Barcode(\"" + Address + "\", 0, 0, 29, correction: \"H\").Shapes == null;", TimeSpan.FromSeconds(20));
            Assert.Equal("QR " + Address + "\n", said["printed"].AsString());
            Assert.Equal(Barcode.Outlines(Barcode.Of(Address, "qr", "H").Dark).Count, _fake.Drawn.Count);
            Assert.NotEqual(Barcode.Outlines(Barcode.Of(Address).Dark).Count, _fake.Drawn.Count);
            Assert.Contains("'text' is empty", Assert.Throws<ToolArgumentException>(
                () => ScriptRunner.Run("return Barcode(null, 0, 0, 21);", TimeSpan.FromSeconds(20))).Message);
        }
    }
}
