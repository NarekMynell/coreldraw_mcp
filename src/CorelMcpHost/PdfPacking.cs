using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;

namespace CorelMcp.Host
{
    /// <summary>
    /// What Flate has packed, read little by little. Once it is over it is known whether all of it was there, and whether it
    /// is what was packed: its sum stands after it, though some programs leave that out.
    /// </summary>
    internal sealed class PdfFlate : IDisposable
    {
        private readonly Packed _packed;
        private readonly DeflateStream _stream;
        private uint _one = 1, _two;
        private bool _over;

        /// <summary>It breaks off, or is no longer what was packed.</summary>
        public bool Breaks { get; private set; }

        public PdfFlate(byte[] data, int at, int length)
        {
            if (length < 3)
            {
                _over = true;
                Breaks = length > 0;
                return;
            }
            // Two bytes say how it is packed; as a number they can be divided by 31.
            Breaks = (data[at] & 15) != 8 || (data[at] << 8 | data[at + 1]) % 31 != 0;
            _packed = new Packed(data, at + 2, length - 2);
            _stream = new DeflateStream(_packed, CompressionMode.Decompress);
        }

        /// <summary>
        /// The next of it, at most so much; 0: that was all. Where it breaks off all that was asked for in one go is lost with
        /// it, so whoever wants what comes before asks for little.
        /// </summary>
        public int Read(byte[] part, int from, int count)
        {
            if (_over) return 0;
            var read = 0;
            try
            {
                read = _stream.Read(part, from, count);
            }
            catch (InvalidDataException)
            {
                Breaks = _over = true;
                return 0;
            }
            if (read == 0)
            {
                _over = true;
                if (_packed.Short || !_packed.EndsWith(_two << 16 | _one)) Breaks = true;
                return 0;
            }
            for (int at = from, end; at < from + read; at = end)
            {
                end = Math.Min(from + read, at + 5552); // no more fit into 32 bits before they are divided
                for (var i = at; i < end; i++) _two += _one += part[i];
                _one %= 65521;
                _two %= 65521;
            }
            return read;
        }

        public void Dispose()
        {
            if (_stream != null) _stream.Dispose();
        }

        /// <summary>The packed bytes, which remember whether more was asked for than there is and how far they were taken.</summary>
        private sealed class Packed : Stream
        {
            /// <summary>At the end so many are given one by one: there it is known to a byte where the packed part ends.</summary>
            private const int Tail = 16;

            private readonly byte[] _data;
            private readonly int _end;
            private int _at, _last;

            /// <summary>More was asked for when all had been given: its end is missing.</summary>
            public bool Short { get; private set; }

            public Packed(byte[] data, int at, int length)
            {
                _data = data;
                _at = _last = at;
                _end = at + length;
            }

            public override int Read(byte[] buffer, int offset, int count)
            {
                var left = _end - _at;
                if (left == 0) Short = true;
                _last = _at;
                var read = Math.Min(count, left > Tail ? left - Tail : Math.Min(left, 1));
                Buffer.BlockCopy(_data, _at, buffer, offset, read);
                _at += read;
                return read;
            }

            /// <summary>Whether that sum stands after what was taken, or none does.</summary>
            public bool EndsWith(uint sum)
            {
                bool Is(int at) => at + 4 <= _end && ((uint)_data[at] << 24 | (uint)_data[at + 1] << 16 | (uint)_data[at + 2] << 8 | _data[at + 3]) == sum;
                if (_end - _at < Tail) return _end - _at < 4 || Is(_at);
                // Something else comes after it: it ends somewhere in what was given last.
                for (var at = _last; at + 4 <= _end; at++)
                    if (Is(at)) return true;
                return false;
            }

            public override bool CanRead => true;
            public override bool CanSeek => false;
            public override bool CanWrite => false;
            public override long Length => throw new NotSupportedException();
            public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
            public override void Flush() { }
            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
            public override void SetLength(long value) => throw new NotSupportedException();
            public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        }
    }

    /// <summary>Bytes of which nobody knows how many will come, kept in pieces: a list of them would take three times their room.</summary>
    internal sealed class PdfBytes
    {
        private const int First = 1 << 5, Most = 1 << 22;

        private readonly Looking _looking;
        private readonly List<byte[]> _full = new List<byte[]>();
        private byte[] _part = new byte[First];
        private int _filled;
        private long _before;

        public PdfBytes(Looking looking)
        {
            _looking = looking;
        }

        public void Add(byte one)
        {
            if (_filled == _part.Length) Turn();
            _part[_filled++] = one;
        }

        public void Add(byte[] data, int count)
        {
            for (int from = 0, some; from < count; from += some)
            {
                if (_filled == _part.Length) Turn();
                some = Math.Min(count - from, _part.Length - _filled);
                Buffer.BlockCopy(data, from, _part, _filled, some);
                _filled += some;
            }
        }

        private void Turn()
        {
            _full.Add(_part);
            _before += _part.Length;
            var size = Math.Min(Most, 2 * _part.Length);
            _looking.GoOn();
            _looking.Room(size);
            _part = new byte[size];
            _filled = 0;
        }

        public byte[] All()
        {
            _looking.Room(_before + _filled);
            var all = new byte[_before + _filled];
            long at = 0;
            foreach (var part in _full)
            {
                Array.Copy(part, 0, all, at, part.Length);
                at += part.Length;
            }
            Array.Copy(_part, 0, all, at, _filled);
            return all;
        }
    }

    /// <summary>The ways a PDF packs its parts, undone one after another.</summary>
    internal sealed class PdfPacking
    {
        /// <summary>More than this, all together, takes minutes to be read, whatever is in it.</summary>
        private const long MostUnpacked = 600L << 20;
        private const int MostRow = 1 << 26;

        private readonly PdfFile _file;
        private readonly Looking _looking;
        private long _unpacked;

        /// <summary>Whether what was unpacked last broke off before its end, or isn't what was packed.</summary>
        public bool Breaks;

        public PdfPacking(PdfFile file, Looking looking)
        {
            _file = file;
            _looking = looking;
        }

        /// <summary>One of its ways undone; null for one that is a picture's own (JPEG).</summary>
        public byte[] Undone(byte[] data, string filter, PdfDict how)
        {
            var undone = Unpacked(data, filter, how);
            if (undone != null && (_unpacked += undone.Length) > MostUnpacked) throw new InvalidDataException("it unpacks to more than can be looked at");
            return undone;
        }

        private byte[] Unpacked(byte[] data, string filter, PdfDict how)
        {
            switch (filter)
            {
                case "FlateDecode":
                case "Fl":
                    return Unpredicted(Inflated(data), how);
                case "LZWDecode":
                case "LZW":
                    return Unpredicted(Lzw(data, _file.Number(how, "EarlyChange", 1) != 0), how);
                case "ASCII85Decode":
                case "A85":
                    return Ascii85(data);
                case "ASCIIHexDecode":
                case "AHx":
                    var digits = new PdfReader(data, _looking);
                    var written = digits.Hex(false);
                    Breaks |= digits.Odd;
                    return written;
                case "RunLengthDecode":
                case "RL":
                    return RunLength(data);
                case "Crypt":
                    return data;
                default:
                    return null;
            }
        }

        private byte[] Inflated(byte[] data)
        {
            using (var flate = new PdfFlate(data, 0, data.Length))
            {
                var whole = new PdfBytes(_looking);
                var part = new byte[64];
                for (int read; (read = flate.Read(part, 0, part.Length)) > 0; whole.Add(part, read)) _looking.GoOn();
                if (flate.Breaks) Breaks = true;
                return whole.All();
            }
        }

        private byte[] Lzw(byte[] data, bool early)
        {
            var whole = new PdfBytes(_looking);
            var table = new List<byte[]>();
            byte[] before = null;
            int bits = 9, held = 0, count = 0;
            var ended = false;
            void Clear()
            {
                table.Clear();
                for (var i = 0; i < 258; i++) table.Add(i < 256 ? new[] { (byte)i } : new byte[0]);
                bits = 9;
                before = null;
            }
            Clear();
            // The end of the line after it may be counted with it.
            var end = data.Length;
            while (end > 0 && (data[end - 1] == '\r' || data[end - 1] == '\n')) end--;
            for (var i = 0; i < end; i++)
            {
                held = held << 8 | data[i];
                count += 8;
                if (count < bits && i + 1 < end) continue;
                if (ended = IsEnd(data, i + 1, end, held, count, bits - 1)) break;
                if (count < bits) break;
                var code = held >> (count - bits) & ((1 << bits) - 1);
                count -= bits;
                held &= (1 << count) - 1;
                if (ended = code == 257) break;
                if (code == 256)
                {
                    Clear();
                    continue;
                }
                if (code > table.Count || code == table.Count && before == null) break;
                var entry = code < table.Count ? table[code] : before.Concat(new[] { before[0] }).ToArray();
                if (before != null && table.Count < 4096) table.Add(before.Concat(new[] { entry[0] }).ToArray());
                _looking.GoOn();
                whole.Add(entry, entry.Length);
                before = entry;
                var next = table.Count + (early ? 1 : 0);
                bits = next >= 2048 ? 12 : next >= 1024 ? 11 : next >= 512 ? 10 : 9;
            }
            if (!ended) Breaks = true;
            return whole.All();
        }

        /// <summary>
        /// Whether what is left is the word that it has ended, in so many bits, one less than the codes have by now: programs don't
        /// agree on whether it has as many as these when the table has only just outgrown the shorter ones.
        /// </summary>
        private static bool IsEnd(byte[] data, int at, int end, int held, int count, int bits)
        {
            if (count + 8L * (end - at) >= bits + 8) return false;
            for (; at < end; at++, count += 8) held = held << 8 | data[at];
            return count >= bits && held >> (count - bits) == 257;
        }

        private byte[] Ascii85(byte[] data)
        {
            var whole = new PdfBytes(_looking);
            var group = new List<uint>();
            void Flush()
            {
                Breaks |= group.Count == 1;
                if (group.Count < 2) return;
                var bytes = group.Count - 1;
                while (group.Count < 5) group.Add(84);
                var value = group.Aggregate(0u, (sum, one) => unchecked(sum * 85 + one));
                for (var i = 0; i < bytes; i++) whole.Add((byte)(value >> (24 - 8 * i)));
                group.Clear();
            }
            foreach (var one in data)
            {
                if (one == '~') break;
                if (one == 'z' && group.Count == 0) whole.Add(new byte[4], 4);
                else if (one >= '!' && one <= 'u') group.Add((uint)(one - '!'));
                else Breaks |= !PdfReader.IsSpace(one);
                if (group.Count == 5) Flush();
            }
            Flush();
            return whole.All();
        }

        private byte[] RunLength(byte[] data)
        {
            var whole = new PdfBytes(_looking);
            for (var at = 0; at < data.Length && data[at] != 128;)
            {
                int length = data[at++], many = length < 128 ? length + 1 : 257 - length;
                if (at + (length < 128 ? many : 1) > data.Length) Breaks = true;
                for (var i = 0; i < many && at < data.Length; i++) whole.Add(length < 128 ? data[at++] : data[at]);
                if (length > 128) at++;
            }
            return whole.All();
        }

        /// <summary>In how many bits each number is written.</summary>
        public double Bits(PdfDict how)
        {
            return _file.Number(how, "BitsPerComponent", 8);
        }

        /// <summary>
        /// How many bytes a row has that is told from the one before it, and a dot of it; in the second kind, how many numbers a
        /// dot has. None: nothing is told so.
        /// </summary>
        public (int kind, int row, int dot) Rows(PdfDict how)
        {
            var kind = (int)_file.Number(how, "Predictor", 1);
            if (kind < 2) return (0, 0, 0);
            double colors = _file.Number(how, "Colors", 1), bits = colors * Bits(how);
            var row = Math.Ceiling(_file.Number(how, "Columns", 1) * bits / 8);
            var dot = Math.Max(1, kind == 2 ? colors : Math.Ceiling(bits / 8));
            return (kind, row < 1 || row > MostRow ? 0 : (int)row, (int)Math.Min(MostRow, dot));
        }

        /// <summary>Rows that were written as their difference from the row above or the dot before, put back.</summary>
        private byte[] Unpredicted(byte[] data, PdfDict how)
        {
            var (kind, row, dot) = Rows(how);
            if (kind == 0) return data;
            if (row == 0)
            {
                Breaks = true;
                return new byte[0];
            }
            if (kind == 2)
            {
                var part = new byte[row];
                for (var from = 0; from < data.Length; from += row)
                {
                    var length = Math.Min(row, data.Length - from);
                    Buffer.BlockCopy(data, from, part, 0, length);
                    PutBack(part, dot, Bits(how), length);
                    Buffer.BlockCopy(part, 0, data, from, length);
                }
                return data;
            }
            var size = (data.Length + (long)row) / (row + 1) * row;
            _looking.Room(size);
            var whole = new byte[size];
            byte[] above = new byte[row], here = new byte[row];
            for (int from = 0, to = 0; from < data.Length; to += row)
            {
                var way = data[from++];
                Array.Clear(here, 0, row);
                var length = Math.Min(row, data.Length - from);
                Buffer.BlockCopy(data, from, here, 0, length);
                from += length;
                PutBack(here, above, way, dot, length);
                Buffer.BlockCopy(here, 0, whole, to, length);
                (above, here) = (here, above);
            }
            return whole;
        }

        /// <summary>One row put back, by the one above it.</summary>
        public static void PutBack(byte[] row, byte[] above, int way, int dot, int length)
        {
            for (var i = 0; i < length; i++)
            {
                int left = i >= dot ? row[i - dot] : 0, over = above[i], corner = i >= dot ? above[i - dot] : 0;
                row[i] += (byte)(way == 1 ? left : way == 2 ? over : way == 3 ? (left + over) / 2 : way == 4 ? Paeth(left, over, corner) : 0);
            }
        }

        /// <summary>One row put back, each number of a dot told from that of the dot before it.</summary>
        public static void PutBack(byte[] row, int dot, double bits, int length)
        {
            if (bits == 8)
                for (var i = dot; i < length; i++) row[i] += row[i - dot];
            else if (bits == 16)
                for (var i = 2 * dot; i + 1 < length; i += 2)
                {
                    var sum = (row[i] << 8 | row[i + 1]) + (row[i - 2 * dot] << 8 | row[i - 2 * dot + 1]);
                    (row[i], row[i + 1]) = ((byte)(sum >> 8), (byte)sum);
                }
            else if (bits == 1 || bits == 2 || bits == 4) // several in a byte
            {
                int each = (int)bits, all = (1 << each) - 1;
                int Shift(int number) => 8 - each - (number * each & 7);
                for (var i = dot; i < length * 8 / each; i++)
                {
                    int at = i * each >> 3, before = row[(i - dot) * each >> 3] >> Shift(i - dot);
                    row[at] = (byte)(row[at] & ~(all << Shift(i)) | ((row[at] >> Shift(i)) + before & all) << Shift(i));
                }
            }
        }

        private static int Paeth(int left, int above, int corner)
        {
            var guess = left + above - corner;
            int a = Math.Abs(guess - left), b = Math.Abs(guess - above), c = Math.Abs(guess - corner);
            return a <= b && a <= c ? left : b <= c ? above : corner;
        }
    }
}
