using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace CorelMcp.Host
{
    /// <summary>
    /// A JPEG gone through from its first bit to its last: whether all of it is there and reads as one, and how light each square
    /// of 8 dots is in each of its colours. It isn't drawn.
    /// </summary>
    internal sealed class Jpeg
    {
        /// <summary>One of its colours: its squares, row by row, as many as whole units of the file hold.</summary>
        internal sealed class Plane
        {
            public int Id, Across, Down, Wide, High;

            /// <summary>How light each square is on average, 0 to 255.</summary>
            public short[] Light;

            internal int Table, Before;
            internal Letters First, Rest;

            /// <summary>Which of a square's 64 numbers are not nought so far: what the later passes over it are written by.</summary>
            internal ulong[] Known;
            internal bool Seen;
        }

        /// <summary>Codes of up to 16 bits, and what each stands for.</summary>
        internal sealed class Letters
        {
            private readonly byte[] _said;
            private readonly int[] _most = new int[17], _first = new int[17];

            /// <summary>By the next 9 bits: how long the code is and what it says; 0: it is a longer one.</summary>
            public readonly ushort[] Short = new ushort[512];

            /// <summary>How many bytes of the file it takes: how many codes there are of each length, and what they say.</summary>
            public int Size => 16 + _said.Length;

            public Letters(byte[] data, int at, int end)
            {
                var count = 0;
                for (var length = 0; length < 16; length++) count += at + length < end ? data[at + length] : throw Broken;
                if (at + 16 + count > end) throw Broken;
                _said = new byte[count];
                Buffer.BlockCopy(data, at + 16, _said, 0, count);
                for (int length = 1, code = 0, number = 0; length <= 16; length++, code <<= 1)
                {
                    int many = data[at + length - 1];
                    _first[length] = number - code;
                    for (var i = 0; i < many; i++, code++, number++)
                        for (var rest = 0; length <= 9 && rest < 1 << (9 - length); rest++)
                            Short[(code << (9 - length) | rest) & 511] = (ushort)(length << 8 | _said[number]);
                    _most[length] = many > 0 ? code - 1 : -1;
                }
            }

            /// <summary>What a code of that length says; -1: it is no code yet.</summary>
            public int Of(int code, int length)
            {
                return code <= _most[length] && code + _first[length] < _said.Length ? _said[code + _first[length]] : -1;
            }
        }

        /// <summary>More squares than this aren't looked at: a picture of 80 by 80 thousand dots.</summary>
        private const long MostSquares = 100000000;

        private readonly byte[] _data;
        private readonly int _end;
        private readonly Looking _looking;
        private readonly Letters[] _firsts = new Letters[4], _rests = new Letters[4];
        private readonly int[] _scales = new int[4];
        private int _at, _restarts, _zeros;
        private bool _steps;

        /// <summary>The bits taken from the data and not used yet, how many, and how many of them are none of its own.</summary>
        private ulong _bits;
        private int _held, _past;

        public int Wide { get; private set; }
        public int High { get; private set; }
        public Plane[] Planes { get; private set; } = new Plane[0];

        /// <summary>
        /// How its colours were mixed before they were written: 0 not at all, 1 as light and two differences, 2 so with black
        /// beside them; -1: it doesn't say.
        /// </summary>
        public int Way { get; private set; } = -1;

        /// <summary>What is wrong with it; null: nothing.</summary>
        public string Fault { get; private set; }

        /// <summary>It is of a kind that isn't gone through here.</summary>
        public bool Closed { get; private set; }

        public Jpeg(byte[] data, int at, int length, Looking looking)
        {
            _data = data;
            _at = at;
            _end = at + length;
            _looking = looking;
            try
            {
                Look();
            }
            catch (InvalidDataException ex) when (ex.Message == "breaks off" || ex.Message == "is damaged")
            {
                Fault = ex.Message;
            }
        }

        private static InvalidDataException Broken => new InvalidDataException("breaks off");
        private static InvalidDataException Damaged => new InvalidDataException("is damaged");

        private void Look()
        {
            // Among the strokes of a drawing a line may end before it begins.
            while (_at < _end && PdfReader.IsSpace(_data[_at]) && _data[_at] != 0) _at++;
            if (_end - _at < 4) throw Broken;
            if (_data[_at] != 0xff || _data[_at + 1] != 0xd8) throw Damaged;
            _at += 2;
            while (true)
            {
                // What stands between two parts of it is passed over.
                while (_at < _end && _data[_at] != 0xff) _at++;
                while (_at < _end && _data[_at] == 0xff) _at++;
                if (_at >= _end)
                {
                    // Some leave out the word that it has ended; one written in steps may lack its last ones.
                    if (_steps || Planes.Length == 0 || !Planes.All(plane => plane.Seen)) throw Broken;
                    return;
                }
                var kind = _data[_at++];
                if (kind == 0xd9)
                {
                    if (Planes.Length == 0 || !Planes.All(plane => plane.Seen)) throw Broken;
                    return;
                }
                if (kind == 0 || kind == 1 || kind >= 0xd0 && kind <= 0xd8) continue;
                if (_at + 2 > _end) throw Broken;
                int length = _data[_at] << 8 | _data[_at + 1], from = _at + 2, end = _at + length;
                if (length < 2) throw Damaged;
                if (end > _end) throw Broken;
                _at = end;
                switch (kind)
                {
                    case 0xdb:
                        Scales(from, end);
                        break;
                    case 0xc4:
                        while (from + 17 <= end)
                        {
                            var letters = new Letters(_data, from + 1, end);
                            (_data[from] >> 4 == 0 ? _firsts : _rests)[_data[from] & 3] = letters;
                            from += 1 + letters.Size;
                        }
                        break;
                    case 0xc0:
                    case 0xc1:
                    case 0xc2:
                        _steps = kind == 0xc2;
                        Frame(from, end);
                        break;
                    case 0xdd:
                        _restarts = length < 4 ? throw Damaged : _data[from] << 8 | _data[from + 1];
                        break;
                    case 0xee:
                        if (end - from >= 12 && _data[from] == 'A' && _data[from + 1] == 'd') Way = _data[from + 11];
                        break;
                    case 0xda:
                        Scan(from, end);
                        break;
                    default:
                        // Other ways of packing, which no PDF has room for but one that a program made itself.
                        if (kind >= 0xc3 && kind <= 0xcf && kind != 0xc8) Closed = true;
                        break;
                }
                if (Closed) return;
            }
        }

        /// <summary>What each table multiplies the first number of a square by: the others only sharpen it.</summary>
        private void Scales(int from, int end)
        {
            while (from < end)
            {
                var twice = _data[from] >> 4 != 0;
                if (from + (twice ? 129 : 65) > end) throw Damaged;
                _scales[_data[from] & 3] = twice ? _data[from + 1] << 8 | _data[from + 2] : _data[from + 1];
                from += twice ? 129 : 65;
            }
        }

        private void Frame(int from, int end)
        {
            if (Planes.Length > 0 || end - from < 6 || end - from < 6 + 3 * _data[from + 5]) throw Damaged;
            (High, Wide) = (_data[from + 1] << 8 | _data[from + 2], _data[from + 3] << 8 | _data[from + 4]);
            if (Closed = _data[from] != 8 || High == 0) return; // finer than 8 bits, or its height told at its end
            if (Wide == 0 || _data[from + 5] == 0) throw Damaged;
            var planes = Enumerable.Range(0, _data[from + 5]).Select(i => from + 6 + 3 * i).Select(at => new Plane
            {
                Id = _data[at], Across = _data[at + 1] >> 4, Down = _data[at + 1] & 15, Table = _data[at + 2] & 3
            }).ToArray();
            if (planes.Any(plane => plane.Across < 1 || plane.Across > 4 || plane.Down < 1 || plane.Down > 4)) throw Damaged;
            int across = (Wide + 8 * planes.Max(plane => plane.Across) - 1) / (8 * planes.Max(plane => plane.Across));
            int down = (High + 8 * planes.Max(plane => plane.Down) - 1) / (8 * planes.Max(plane => plane.Down));
            var squares = planes.Sum(plane => (long)across * plane.Across * down * plane.Down);
            if (Closed = squares > MostSquares) return;
            if (squares > 8L * (_end - _at)) throw Broken; // each takes a bit at least
            foreach (var plane in planes)
            {
                (plane.Wide, plane.High) = (across * plane.Across, down * plane.Down);
                _looking.Room((_steps ? 10L : 2) * plane.Wide * plane.High);
                plane.Light = new short[plane.Wide * plane.High];
                if (_steps) plane.Known = new ulong[plane.Wide * plane.High];
            }
            Planes = planes;
        }

        // ------------------------------------------------------------ the squares

        /// <summary>One pass over some of its colours: all of each square, or, in steps, some of its numbers or one more bit of them.</summary>
        private void Scan(int from, int end)
        {
            int count = from < end ? _data[from] : 0;
            if (Planes.Length == 0 || count == 0 || end - from < 4 + 2 * count) throw Damaged;
            var planes = new Plane[count];
            for (var i = 0; i < count; i++)
            {
                int id = _data[from + 1 + 2 * i], tables = _data[from + 2 + 2 * i];
                planes[i] = Planes.FirstOrDefault(plane => plane.Id == id) ?? throw Damaged;
                (planes[i].First, planes[i].Rest) = (_firsts[tables >> 4 & 3], _rests[tables & 3]);
            }
            int at = from + 1 + 2 * count, low = _data[at], high = Math.Min(63, (int)_data[at + 1]), before = _data[at + 2] >> 4, by = _data[at + 2] & 15;
            if (!_steps) (low, high, before, by) = (0, 63, 0, 0);
            if (low > high || low > 0 && count > 1 || by > 13) throw Damaged;

            (_bits, _held, _past, _zeros) = (0, 0, 0, 0);
            foreach (var plane in planes) plane.Before = 0;
            int left = _restarts, next = 0;
            void Unit(Plane plane, int column, int row)
            {
                var square = row * plane.Wide + column;
                if (_steps) Step(plane, square, low, high, before, by);
                else Whole(plane, square);
                if (_past > _held) throw Broken; // more was read than there is
            }
            void Another()
            {
                _looking.GoOn();
                if (_restarts == 0 || left-- > 0) return;
                Restart(next++ & 7);
                left = _restarts - 1;
                _zeros = 0;
                foreach (var plane in planes) plane.Before = 0;
            }
            if (count == 1)
            {
                // A colour by itself has only the squares the picture needs.
                var plane = planes[0];
                int wide = Squares(Wide, plane.Across, Planes.Max(one => one.Across)), tall = Squares(High, plane.Down, Planes.Max(one => one.Down));
                for (var row = 0; row < tall; row++)
                    for (var column = 0; column < wide; column++)
                    {
                        Another();
                        Unit(plane, column, row);
                    }
            }
            else
            {
                int wide = planes[0].Wide / planes[0].Across, tall = planes[0].High / planes[0].Down;
                for (var row = 0; row < tall; row++)
                    for (var column = 0; column < wide; column++)
                    {
                        Another();
                        foreach (var plane in planes)
                            for (var y = 0; y < plane.Down; y++)
                                for (var x = 0; x < plane.Across; x++) Unit(plane, column * plane.Across + x, row * plane.Down + y);
                    }
            }
            foreach (var plane in planes) plane.Seen |= low == 0;
            if (IsLeft()) throw Damaged;
        }

        /// <summary>
        /// Whether much stands before the next part that nobody has read: something before it was read wrong then. What a camera
        /// writes after the picture is no part of it: nothing else follows, and the picture's last byte is filled up with ones.
        /// </summary>
        private bool IsLeft()
        {
            int own = _held - _past, rest = own % 8, next = _at;
            var isEmpty = true;
            for (; next < _end && !IsMark(next); next++) isEmpty &= _data[next] == 0;
            if (own / 8 + next - _at <= 16) return false;
            var ones = (1UL << rest) - 1;
            return next < _end || isEmpty || (_bits >> (_held - rest) & ones) != ones;
        }

        private static int Squares(int dots, int part, int most)
        {
            return ((dots * part + most - 1) / most + 7) / 8;
        }

        private bool IsMark(int at)
        {
            return _data[at] == 0xff && (at + 1 >= _end || _data[at + 1] != 0);
        }

        /// <summary>Where the count begins anew, so that what is broken before it doesn't spoil what comes after.</summary>
        private void Restart(int number)
        {
            if ((_held - _past) / 8 > 0) throw Damaged;
            (_bits, _held, _past) = (0, 0, 0);
            while (_at + 1 < _end && _data[_at] == 0xff && _data[_at + 1] == 0xff) _at++;
            if (_at + 1 >= _end) throw Broken;
            if (_data[_at] != 0xff || _data[_at + 1] != 0xd0 + number) throw Damaged;
            _at += 2;
        }

        /// <summary>A square written at once: its mean, told from the one before, and the numbers that sharpen it.</summary>
        private void Whole(Plane plane, int square)
        {
            Mean(plane, square, 0);
            if (plane.Rest == null) throw Damaged;
            for (var k = 1; k < 64; k++)
            {
                int said = Code(plane.Rest), size = said & 15;
                if (size == 0)
                {
                    if (said < 0xf0) return;
                    k += 15;
                    continue;
                }
                k += said >> 4;
                if (k > 63 || size > 10) throw Damaged;
                Skip(size);
            }
        }

        private void Mean(Plane plane, int square, int by)
        {
            if (plane.First == null) throw Damaged;
            var size = Code(plane.First);
            if (size > 11) throw Damaged;
            if (size > 0)
            {
                var value = Bits(size);
                plane.Before += value < 1 << (size - 1) ? value - (1 << size) + 1 : value;
            }
            var light = 128 + (plane.Before << by) * (long)_scales[plane.Table] / 8;
            if (light < -400 || light > 650) throw Damaged; // no picture has such a square
            plane.Light[square] = (short)light;
        }

        /// <summary>What one pass adds to a square.</summary>
        private void Step(Plane plane, int square, int low, int high, int before, int by)
        {
            if (low == 0)
            {
                if (before == 0) Mean(plane, square, by);
                else Skip(1);
                return;
            }
            if (plane.Rest == null) throw Damaged;
            if (before > 0)
            {
                Sharpen(plane, square, low, high);
                return;
            }
            if (_zeros > 0)
            {
                _zeros--;
                return;
            }
            for (var k = low; k <= high; k++)
            {
                int said = Code(plane.Rest), run = said >> 4, size = said & 15;
                if (size == 0)
                {
                    if (run < 15)
                    {
                        _zeros = (1 << run) - 1 + (run > 0 ? Bits(run) : 0);
                        return;
                    }
                    k += 15;
                    continue;
                }
                k += run;
                if (k > high || size > 10) throw Damaged;
                Skip(size);
                plane.Known[square] |= 1UL << k;
            }
        }

        /// <summary>One more bit of each number that is there, and those that only now are none of nought.</summary>
        private void Sharpen(Plane plane, int square, int low, int high)
        {
            var known = plane.Known[square];
            var k = low;
            for (; _zeros == 0 && k <= high; k++)
            {
                int said = Code(plane.Rest), run = said >> 4, size = said & 15;
                if (size > 1) throw Damaged;
                if (size == 1) Skip(1);
                else if (run < 15)
                {
                    _zeros = (1 << run) + (run > 0 ? Bits(run) : 0);
                    break;
                }
                for (; k <= high; k++)
                    if ((known >> k & 1) != 0) Skip(1);
                    else if (--run < 0) break;
                if (size == 1 && k <= high) plane.Known[square] |= 1UL << k;
            }
            if (_zeros == 0) return;
            for (; k <= high; k++)
                if ((known >> k & 1) != 0) Skip(1);
            _zeros--;
        }

        // ------------------------------------------------------------ bits

        /// <summary>Takes in as much as there is room for; after its end noughts, which are counted.</summary>
        private void Fill()
        {
            while (_held <= 48)
            {
                byte one = 0;
                if (_at < _end && !IsMark(_at))
                {
                    one = _data[_at];
                    _at += one == 0xff ? 2 : 1;
                }
                else _past += 8;
                _bits = _bits << 8 | one;
                _held += 8;
            }
        }

        private int Bits(int count)
        {
            if (_held < count) Fill();
            _held -= count;
            return (int)(_bits >> _held) & ((1 << count) - 1);
        }

        private void Skip(int count)
        {
            if (_held < count) Fill();
            _held -= count;
        }

        private int Code(Letters letters)
        {
            if (_held < 16) Fill();
            int said = letters.Short[(int)(_bits >> (_held - 9)) & 511];
            if (said != 0)
            {
                _held -= said >> 8;
                return said & 255;
            }
            for (var length = 10; length <= 16; length++)
            {
                said = letters.Of((int)(_bits >> (_held - length)) & ((1 << length) - 1), length);
                if (said < 0) continue;
                _held -= length;
                return said;
            }
            throw _past > 0 ? Broken : Damaged;
        }
    }
}
