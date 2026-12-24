using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using CorelMcp.Tools;

namespace CorelMcp.Host
{
    /// <summary>
    /// The dark squares of a QR code (ISO/IEC 18004) for a text: digits alone, capitals and digits, or any letters, as
    /// UTF-8. It is the smallest that holds the text at the correction asked for, and corrects more where there is room.
    /// Worked out as Project Nayuki's QR Code generator does it (nayuki.io, Copyright (c) Project Nayuki, MIT License).
    /// </summary>
    internal sealed class QrCode
    {
        /// <summary>How much of it may be spoiled and it is still read: 7, 15, 25 and 30 %.</summary>
        public const string Levels = "LMQH";

        /// <summary>How many squares of light must be left round it.</summary>
        public const int Border = 4;

        private const string Capitals = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ $%*+-./:";

        /// <summary>By the correction and the version: the correcting bytes of each block, and how many blocks there are.</summary>
        private static readonly int[][] Correcting =
        {
            Row("7 10 15 20 26 18 20 24 30 18 20 24 26 30 22 24 28 30 28 28 28 28 30 30 26 28 30 30 30 30 30 30 30 30 30 30 30 30 30 30"),
            Row("10 16 26 18 24 16 18 22 22 26 30 22 22 24 24 28 28 26 26 26 26 28 28 28 28 28 28 28 28 28 28 28 28 28 28 28 28 28 28 28"),
            Row("13 22 18 26 18 24 18 22 20 24 28 26 24 20 30 24 28 28 26 30 28 30 30 30 30 28 30 30 30 30 30 30 30 30 30 30 30 30 30 30"),
            Row("17 28 22 16 22 28 26 26 24 28 24 28 22 24 24 30 28 28 26 28 30 24 30 30 30 30 30 30 30 30 30 30 30 30 30 30 30 30 30 30")
        };

        private static readonly int[][] Blocks =
        {
            Row("1 1 1 1 1 2 2 2 2 4 4 4 4 4 6 6 6 6 7 8 8 9 9 10 12 12 12 13 14 15 16 17 18 19 19 20 21 22 24 25"),
            Row("1 1 1 2 2 4 4 4 5 5 5 8 9 9 10 10 11 13 14 16 17 17 18 20 21 23 25 26 28 29 31 33 35 37 38 40 43 45 47 49"),
            Row("1 1 2 2 4 4 6 6 8 8 8 10 12 16 12 17 16 18 21 20 23 23 25 27 29 34 34 35 38 40 43 45 48 51 53 56 59 62 65 68"),
            Row("1 1 2 4 4 4 5 6 8 8 11 11 16 16 18 16 19 21 25 25 25 34 30 32 35 37 40 42 45 48 51 54 57 60 63 66 70 74 77 81")
        };

        private static int[] Row(string byVersion)
        {
            return ("0 " + byVersion).Split(' ').Select(int.Parse).ToArray();
        }

        /// <summary>How much it corrects.</summary>
        public readonly char Level;

        /// <summary>Which squares are dark: from the left, from the top.</summary>
        public readonly bool[,] Dark;

        /// <summary>Those that belong to the code itself and hold no data.</summary>
        private readonly bool[,] _own;

        private readonly int _version, _size;

        public static QrCode Of(string text, char level)
        {
            var at = Levels.IndexOf(level);
            for (var version = 1; version <= 40; version++)
            {
                var bits = Written(text, version);
                if (bits.Count > Room(version, at) * 8) continue;
                while (at < 3 && bits.Count <= Room(version, at + 1) * 8) at++;
                return new QrCode(version, at, bits);
            }
            throw new ToolArgumentException("The text is too long for a QR code: " + Encoding.UTF8.GetByteCount(text) +
                                            " bytes, and one that corrects as much holds " + (Room(40, at) - 3) + ".");
        }

        private QrCode(int version, int level, List<bool> bits)
        {
            _version = version;
            Level = Levels[level];
            _size = version * 4 + 17;
            Dark = new bool[_size, _size];
            _own = new bool[_size, _size];
            Frame();
            Lay(Joined(Filled(bits, Room(version, level)), level));
            int least = int.MaxValue, best = 0;
            for (var mask = 0; mask < 8; mask++)
            {
                Cover(mask);
                Name(level, mask);
                var bad = Badness();
                if (bad < least) (least, best) = (bad, mask);
                Cover(mask); // twice is none
            }
            Cover(best);
            Name(level, best);
        }

        // ------------------------------------------------------------ what it says

        /// <summary>The text as bits: what kind of letters these are, how many, and they.</summary>
        private static List<bool> Written(string text, int version)
        {
            var bits = new List<bool>();
            void Add(int value, int length)
            {
                for (var i = length - 1; i >= 0; i--) bits.Add((value >> i & 1) > 0);
            }
            var size = version < 10 ? 0 : version < 27 ? 1 : 2;
            if (text.All(one => one >= '0' && one <= '9'))
            {
                Add(1, 4);
                Add(text.Length, 10 + 2 * size);
                for (var i = 0; i < text.Length; i += 3)
                {
                    var part = text.Substring(i, Math.Min(3, text.Length - i));
                    Add(int.Parse(part), part.Length * 3 + 1);
                }
            }
            else if (text.All(one => Capitals.IndexOf(one) >= 0))
            {
                Add(2, 4);
                Add(text.Length, 9 + 2 * size);
                for (var i = 0; i < text.Length; i += 2)
                    if (i + 1 < text.Length) Add(Capitals.IndexOf(text[i]) * 45 + Capitals.IndexOf(text[i + 1]), 11);
                    else Add(Capitals.IndexOf(text[i]), 6);
            }
            else
            {
                var all = Encoding.UTF8.GetBytes(text);
                Add(4, 4);
                Add(all.Length, size == 0 ? 8 : 16);
                foreach (var one in all) Add(one, 8);
            }
            return bits;
        }

        /// <summary>The bits as bytes, and what fills the rest of the room.</summary>
        private static byte[] Filled(List<bool> bits, int room)
        {
            var bytes = new byte[room];
            for (var i = 0; i < bits.Count; i++)
                if (bits[i]) bytes[i >> 3] |= (byte)(0x80 >> (i & 7));
            var at = (Math.Min(bits.Count + 4, room * 8) + 7) / 8;
            for (var i = at; i < room; i++) bytes[i] = (byte)((i - at) % 2 == 0 ? 0xEC : 0x11);
            return bytes;
        }

        /// <summary>How many squares hold bits.</summary>
        private static int Squares(int version)
        {
            var squares = (16 * version + 128) * version + 64;
            if (version < 2) return squares;
            var marks = version / 7 + 2;
            return squares - (25 * marks - 10) * marks + 55 - (version < 7 ? 0 : 36);
        }

        /// <summary>How many bytes a version holds besides those that correct.</summary>
        private static int Room(int version, int level)
        {
            return Squares(version) / 8 - Correcting[level][version] * Blocks[level][version];
        }

        /// <summary>The bytes in blocks, each with those that correct it, one of each block after the other.</summary>
        private byte[] Joined(byte[] data, int level)
        {
            int count = Blocks[level][_version], correcting = Correcting[level][_version], all = Squares(_version) / 8;
            int length = all / count - correcting, shorter = count - all % count; // the last ones hold a byte more
            var by = Divisor(correcting);
            var blocks = new List<(byte[] data, byte[] rest)>();
            for (int i = 0, from = 0; i < count; i++)
            {
                var block = data.Skip(from).Take(length + (i < shorter ? 0 : 1)).ToArray();
                from += block.Length;
                blocks.Add((block, Rest(block, by)));
            }
            var joined = new List<byte>();
            for (var i = 0; i <= length; i++) joined.AddRange(blocks.Where(one => i < one.data.Length).Select(one => one.data[i]));
            for (var i = 0; i < correcting; i++) joined.AddRange(blocks.Select(one => one.rest[i]));
            return joined.ToArray();
        }

        private static byte[] Divisor(int degree)
        {
            var by = new byte[degree];
            by[degree - 1] = 1;
            byte root = 1;
            for (var i = 0; i < degree; i++, root = Times(root, 2))
                for (var j = 0; j < degree; j++)
                    by[j] = (byte)(Times(by[j], root) ^ (j + 1 < degree ? by[j + 1] : 0));
            return by;
        }

        private static byte[] Rest(byte[] data, byte[] by)
        {
            var rest = new byte[by.Length];
            foreach (var one in data)
            {
                var first = (byte)(one ^ rest[0]);
                for (var i = 0; i < rest.Length; i++)
                    rest[i] = (byte)((i + 1 < rest.Length ? rest[i + 1] : 0) ^ Times(by[i], first));
            }
            return rest;
        }

        /// <summary>A product in the field of 256 numbers the correction is worked out in.</summary>
        private static byte Times(byte a, byte b)
        {
            var product = 0;
            for (var i = 7; i >= 0; i--)
            {
                product = product << 1 ^ (product >> 7) * 0x11D;
                product ^= (b >> i & 1) * a;
            }
            return (byte)product;
        }

        // ------------------------------------------------------------ how it is laid out

        private void Own(int x, int y, bool dark)
        {
            Dark[x, y] = dark;
            _own[x, y] = true;
        }

        /// <summary>What a reader finds it by: the squares in three corners, the lines between them, the marks, its version.</summary>
        private void Frame()
        {
            for (var i = 0; i < _size; i++)
            {
                Own(6, i, i % 2 == 0);
                Own(i, 6, i % 2 == 0);
            }
            void Square(int x, int y, int half, int light)
            {
                for (var dx = -half; dx <= half; dx++)
                    for (var dy = -half; dy <= half; dy++)
                    {
                        var far = Math.Max(Math.Abs(dx), Math.Abs(dy));
                        if (x + dx >= 0 && x + dx < _size && y + dy >= 0 && y + dy < _size) Own(x + dx, y + dy, far != light && far != 4);
                    }
            }
            Square(3, 3, 4, 2);
            Square(_size - 4, 3, 4, 2);
            Square(3, _size - 4, 4, 2);
            var marks = Marks();
            foreach (var x in marks)
                foreach (var y in marks)
                    if (!(x == 6 && y == 6 || x == 6 && y == _size - 7 || x == _size - 7 && y == 6)) Square(x, y, 2, 1);
            Name(0, 0); // its place
            if (_version < 7) return;
            var rest = _version;
            for (var i = 0; i < 12; i++) rest = rest << 1 ^ (rest >> 11) * 0x1F25;
            var bits = _version << 12 | rest;
            for (var i = 0; i < 18; i++)
            {
                var dark = (bits >> i & 1) > 0;
                Own(_size - 11 + i % 3, i / 3, dark);
                Own(i / 3, _size - 11 + i % 3, dark);
            }
        }

        private int[] Marks()
        {
            if (_version == 1) return new int[0];
            var count = _version / 7 + 2;
            var step = (_version * 8 + count * 3 + 5) / (count * 4 - 4) * 2;
            return new[] { 6 }.Concat(Enumerable.Range(0, count - 1).Select(i => _size - 7 - (count - 2 - i) * step)).ToArray();
        }

        /// <summary>Its correction and its mask, written twice beside its corners.</summary>
        private void Name(int level, int mask)
        {
            var data = (level ^ 1) << 3 | mask;
            var rest = data;
            for (var i = 0; i < 10; i++) rest = rest << 1 ^ (rest >> 9) * 0x537;
            var bits = (data << 10 | rest) ^ 0x5412;
            bool Bit(int i) => (bits >> i & 1) > 0;
            for (var i = 0; i < 15; i++)
            {
                if (i < 8) Own(8, i < 6 ? i : i + 1, Bit(i));
                else Own(i == 8 ? 7 : 14 - i, 8, Bit(i));
                if (i < 8) Own(_size - 1 - i, 8, Bit(i));
                else Own(8, _size - 15 + i, Bit(i));
            }
            Own(8, _size - 8, true);
        }

        /// <summary>The bits, two columns at a time from the right, up and down in turn.</summary>
        private void Lay(byte[] data)
        {
            var i = 0;
            var up = true;
            for (var right = _size - 1; right > 0; right -= 2, up = !up)
            {
                if (right == 6) right = 5; // a line of the frame
                for (var row = 0; row < _size; row++)
                    for (var x = right; x > right - 2; x--)
                    {
                        var y = up ? _size - 1 - row : row;
                        if (_own[x, y] || i >= data.Length * 8) continue;
                        Dark[x, y] = (data[i >> 3] >> 7 - (i & 7) & 1) > 0;
                        i++;
                    }
            }
        }

        private void Cover(int mask)
        {
            for (var x = 0; x < _size; x++)
                for (var y = 0; y < _size; y++)
                    if (!_own[x, y] && Turned(mask, x, y)) Dark[x, y] = !Dark[x, y];
        }

        private static bool Turned(int mask, int x, int y)
        {
            switch (mask)
            {
                case 0: return (x + y) % 2 == 0;
                case 1: return y % 2 == 0;
                case 2: return x % 3 == 0;
                case 3: return (x + y) % 3 == 0;
                case 4: return (x / 3 + y / 2) % 2 == 0;
                case 5: return x * y % 2 + x * y % 3 == 0;
                case 6: return (x * y % 2 + x * y % 3) % 2 == 0;
                default: return ((x + y) % 2 + x * y % 3) % 2 == 0;
            }
        }

        /// <summary>
        /// How hard it is to read, by the standard's four rules: long lines of one colour, fields of one colour, what looks
        /// like a corner, more dark than light or less.
        /// </summary>
        private int Badness()
        {
            int bad = 0, dark = 0;
            for (var a = 0; a < _size; a++)
                foreach (var line in new Func<int, bool>[] { i => Dark[i, a], i => Dark[a, i] })
                {
                    var run = 0;
                    var last = 0; // the last eleven squares of the line, as bits
                    for (var i = 0; i < _size; i++)
                    {
                        run = i > 0 && line(i) == line(i - 1) ? run + 1 : 1;
                        if (run == 5) bad += 3;
                        else if (run > 5) bad++;
                        last = (last << 1 | (line(i) ? 1 : 0)) & 0x7FF;
                        if (i >= 10 && (last == 0x5D0 || last == 0x05D)) bad += 40;
                    }
                }
            for (var x = 0; x < _size; x++)
                for (var y = 0; y < _size; y++)
                {
                    if (Dark[x, y]) dark++;
                    if (x > 0 && y > 0 && new[] { Dark[x - 1, y], Dark[x, y - 1], Dark[x - 1, y - 1] }.All(one => one == Dark[x, y])) bad += 3;
                }
            var all = _size * _size;
            return bad + (int)(Math.Abs(dark * 20L - all * 10L) / all) * 10;
        }
    }
}
