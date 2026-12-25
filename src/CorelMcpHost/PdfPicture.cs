using System;
using System.Collections.Generic;
using System.Linq;

namespace CorelMcp.Host
{
    /// <summary>A picture made small: the means of its dots in squares, row by row from its top.</summary>
    internal sealed class PdfGrid
    {
        private readonly double _across, _down;
        private readonly int _wide, _high, _parts;

        /// <summary>Of each square its parts, 0 to 255.</summary>
        public readonly byte[] Means;

        /// <param name="across">How many squares it is wide, the last one a part of one perhaps.</param>
        /// <param name="down">How many it is high.</param>
        /// <param name="parts">How many numbers a square has.</param>
        public PdfGrid(double across, double down, int parts)
        {
            _across = across;
            _down = down;
            _wide = (int)Math.Ceiling(across);
            _high = (int)Math.Ceiling(down);
            _parts = parts;
            Means = new byte[(long)_wide * _high * parts];
        }

        /// <summary>Where the numbers of a place begin; the place from the picture's bottom left corner, both ways 0 to 1.</summary>
        public int At(Spot place)
        {
            var column = Math.Max(0, Math.Min(_wide - 1, (int)(place.X * _across)));
            return (Math.Max(0, Math.Min(_high - 1, (int)((1 - place.Y) * _down))) * _wide + column) * _parts;
        }

        /// <summary>Where the way from one place to another goes from square to square, 0 to 1.</summary>
        public void Meets(Spot from, Spot to, List<double> at)
        {
            void Along(double one, double other, int squares)
            {
                double low = Math.Max(0, Math.Min(one, other)), high = Math.Min(squares, Math.Max(one, other));
                for (var side = Math.Floor(low) + 1; side < high; side++) at.Add((side - one) / (other - one));
            }
            Along(from.X * _across, to.X * _across, _wide);
            Along((1 - from.Y) * _down, (1 - to.Y) * _down, _high);
        }

        /// <summary>How far a square reaches one way, in which the picture's lower side goes so far and its left one so far.</summary>
        public double Reach(double lower, double left)
        {
            return Math.Abs(lower) / _across + Math.Abs(left) / _down;
        }

        /// <summary>
        /// How different a square is from the most different one round it, all its numbers together, 0 to 1 each: what is seen in
        /// a place of it, or in a square that is laid otherwise, may be so far from its mean.
        /// </summary>
        public float Rough(int at)
        {
            int cell = at / _parts, row = cell / _wide, column = cell % _wide, most = 0;
            for (var y = Math.Max(0, row - 1); y <= Math.Min(_high - 1, row + 1); y++)
                for (var x = Math.Max(0, column - 1); x <= Math.Min(_wide - 1, column + 1); x++)
                {
                    int far = 0, other = (y * _wide + x) * _parts;
                    for (var i = 0; i < _parts; i++) far += Math.Abs(Means[at + i] - Means[other + i]);
                    most = Math.Max(most, far);
                }
            return most / 255f;
        }

        /// <summary>The middle of each square, by its place in the grid.</summary>
        public Spot Middle(int square)
        {
            return new Spot(Math.Min(1, (square % _wide + 0.5) / _across), Math.Max(0, 1 - (square / _wide + 0.5) / _down));
        }
    }

    /// <summary>A picture gone through once: whether all of its data is there, and what it looks like from far.</summary>
    internal sealed class PdfPicture
    {
        /// <summary>Its size in dots.</summary>
        public double Wide, High;

        /// <summary>What its colours are written in; null when its dots only say where the colour at hand is pressed.</summary>
        public PdfInk Ink;

        /// <summary>What is wrong with its data; null: nothing.</summary>
        public string Fault;

        /// <summary>How it is packed, when that isn't undone here: whether its data is whole isn't known then.</summary>
        public string Closed;

        /// <summary>Red, green and blue, roughly; of a stencil one number, how much of a square it covers. Null: nobody can tell.</summary>
        public PdfGrid Colours;

        /// <summary>The most ink there is in each square, 2 % a step, and in the whole of it, %.</summary>
        public PdfGrid Inks;
        public double MostInk;

        /// <summary>How much of each of a press's four inks there is in each square; null: it isn't written in them.</summary>
        public PdfGrid Press;

        /// <summary>The picture that says how much of this one covers what lies under it, by its light; null: all of it does.</summary>
        public PdfPicture Mask;

        /// <summary>Something else says where it covers, which isn't looked at.</summary>
        public bool Unsure;

        /// <summary>What covers less than this of what lies under it isn't seen: a mask's black is seldom quite black.</summary>
        public const double Least = 0.03;

        /// <summary>How much it covers at a place, 0 to 1, as a stencil or as another's mask; not a number: nobody can tell.</summary>
        public double Covers(Spot place)
        {
            return Colours == null ? double.NaN : Colours.Means[Colours.At(place)] / 255.0;
        }
    }

    /// <summary>The pictures of a file, each looked at once however often it is shown.</summary>
    internal sealed class PdfPictures
    {
        /// <summary>
        /// A picture is kept in at most so many squares each way, all of them in so many bytes, and one of more dots than this
        /// one way isn't looked at: 80 m at 300 dots an inch.
        /// </summary>
        private const int MostSquares = 1024;
        private const long MostKept = 96L << 20;
        private const int MostDots = 1000000;
        private const int MostKnown = 10000;
        private const int MostMore = 1 << 20;

        private static readonly byte[] Ones = Enumerable.Range(0, 256).Select(one => (byte)Convert.ToString(one, 2).Count(bit => bit == '1')).ToArray();

        private readonly PdfFile _file;
        private readonly PdfInks _inks;
        private readonly Looking _looking;
        private readonly Dictionary<PdfStream, PdfPicture> _known = new Dictionary<PdfStream, PdfPicture>();
        private long _kept;

        public PdfPictures(PdfFile file, PdfInks inks, Looking looking)
        {
            _file = file;
            _inks = inks;
            _looking = looking;
        }

        /// <summary>Another page comes: when there are many already, those of the pages before are given up.</summary>
        public void Turn()
        {
            if (_kept < MostKept / 2) return;
            _known.Clear();
            _kept = 0;
        }

        public PdfPicture Of(PdfStream stream, PdfDict resources, bool isMask = false)
        {
            if (_known.TryGetValue(stream, out var picture)) return picture;
            if (_known.Count > MostKnown) _known.Clear();
            var dict = stream.Dict;
            _known[stream] = picture = new PdfPicture { Wide = _file.Number(dict, "Width", 0), High = _file.Number(dict, "Height", 0) };
            var stencil = _file.Get(dict, "ImageMask") is bool only && only;
            if (!stencil) picture.Ink = dict["ColorSpace"] == null ? PdfInk.Unknown : _inks.Of(dict["ColorSpace"], resources);
            var packed = _file.Filters(dict).LastOrDefault().name;
            if (packed == "JPXDecode") Newer(picture, stream, dict["ColorSpace"] == null);
            else if (packed == "CCITTFaxDecode" || packed == "CCF") picture.Closed = "fax";
            else if (packed == "JBIG2Decode") picture.Closed = "JBIG2";
            else if (picture.Wide >= 1 && picture.High >= 1)
            {
                if (picture.Wide > MostDots || picture.High > MostDots) picture.Closed = "more dots than are counted";
                else if (packed == "DCTDecode" || packed == "DCT") Photo(picture, stream);
                else Dots(picture, stream);
            }
            if (isMask) return picture;
            var mask = _file.Get(dict, "SMask") as PdfStream ?? _file.Get(dict, "Mask") as PdfStream;
            if (mask != null) picture.Mask = Of(mask, resources, true);
            // Some of its colours are to be left out, or its own data says where it is clear.
            else picture.Unsure = _file.Get(dict, "Mask") is List<object> || _file.Number(dict, "SMaskInData", 0) > 0;
            return picture;
        }

        /// <summary>A JPEG 2000 isn't undone: only whether its end is there, and what colours it says it has.</summary>
        private void Newer(PdfPicture picture, PdfStream stream, bool own)
        {
            picture.Closed = "JPEG 2000";
            var data = _file.Unwrapped(stream, out var whole);
            var end = data.Length;
            while (end > 1 && end > data.Length - 4 && !(data[end - 2] == 0xff && data[end - 1] == 0xd9)) end--;
            if (!whole || end < 2 || data[end - 2] != 0xff || data[end - 1] != 0xd9) picture.Fault = "breaks off";
            if (own && picture.Ink != null) picture.Ink = Said(data);
        }

        /// <summary>The colours a JPEG 2000 says it has: in a part of its own, or by how many there are.</summary>
        private static PdfInk Said(byte[] data)
        {
            int Number(int at, int bytes)
            {
                var number = 0;
                for (var i = 0; i < bytes; i++) number = number << 8 | (at + i < data.Length ? data[at + i] : 0);
                return number;
            }
            PdfInk By(int parts) => parts == 1 || parts == 2 ? PdfInk.Gray : parts == 3 ? PdfInk.Rgb : parts == 4 ? PdfInk.Cmyk : PdfInk.Unknown;
            int start = 0, end = data.Length;
            while (start + 8 <= end && Number(start, 2) != 0xff4f)
            {
                int length = Number(start, 4), kind = Number(start + 4, 4);
                if (kind == 0x6a703268) length = 8; // jp2h, which holds the next ones
                if (kind == 0x636f6c72) // colr
                    switch (Number(start + 8, 1) == 1 ? Number(start + 11, 4) : Number(start + 11 + 16, 4))
                    {
                        case 17:
                        case 0x47524159: // GRAY, as a colour profile has it
                            return PdfInk.Gray;
                        case 12:
                        case 0x434d594b: // CMYK
                            return PdfInk.Cmyk;
                        case 14:
                        case 0x4c616220: // Lab
                            return PdfInk.Lab;
                        case 16:
                        case 18:
                        case 0x52474220: // RGB
                            return PdfInk.OwnRgb;
                    }
                if (kind == 0x6a703263) length = 8; // jp2c, the picture
                if (length < 8 || length > end - start) return PdfInk.Unknown;
                start += length;
            }
            return By(Number(start + 40, 2));
        }

        private void Photo(PdfPicture picture, PdfStream stream)
        {
            byte[] data = stream.Data;
            int at = stream.At, length = stream.Length;
            var whole = !stream.Cut;
            if (_file.Filters(stream.Dict).Count > 1 || stream.Opens != null)
            {
                data = _file.Unwrapped(stream, out whole);
                (at, length) = (0, data.Length);
            }
            var jpeg = new Jpeg(data, at, length, _looking);
            if (jpeg.Closed) picture.Closed = "a rare kind of JPEG";
            picture.Fault = jpeg.Fault ?? (whole ? null : "breaks off");
            if (jpeg.Closed || jpeg.Planes.Length == 0) return;
            var ink = picture.Ink ?? PdfInk.Gray;
            var parts = ink.Table != null ? 1 : ink.Parts;
            var many = jpeg.Planes.Length;
            if (parts != 0 && many != parts)
            {
                picture.Fault = picture.Fault ?? "has other colours than the file says";
                return;
            }
            if (ink.Table != null || parts == 0) return; // means of places in a table say nothing
            // How its colours were mixed is said in it, or by the file, or it is as usual.
            var way = jpeg.Way >= 0 ? jpeg.Way : (int)_file.Number(_file.Filters(stream.Dict).Last().how, "ColorTransform", many == 3 ? 1 : 0);
            var squares = new Squares(this, picture, ink, Decode(stream.Dict, parts), jpeg.Wide, jpeg.High);
            int across = jpeg.Planes.Max(plane => plane.Across), down = jpeg.Planes.Max(plane => plane.Down);
            var light = new double[many];
            for (var row = 0; row < squares.High; row++)
            {
                _looking.GoOn();
                for (var column = 0; column < squares.Wide; column++)
                {
                    for (var i = 0; i < many; i++)
                    {
                        var plane = jpeg.Planes[i];
                        light[i] = plane.Light[row * plane.Down / down * plane.Wide + column * plane.Across / across];
                    }
                    if (way != 0 && many >= 3)
                    {
                        double y = light[0], blue = light[1] - 128, red = light[2] - 128;
                        double[] aside = { 1.402 * red, -0.344 * blue - 0.714 * red, 1.772 * blue };
                        // Colours are often written coarser than light is: one that can't be so light has less of the colour.
                        var most = aside.Min(one => one > 0 ? (255 - y) / one : one < 0 ? -y / one : 1);
                        for (var i = 0; i < 3; i++) light[i] = y + Math.Max(0, Math.Min(1, most)) * aside[i];
                        if (many == 4)
                            for (var i = 0; i < 3; i++) light[i] = 255 - light[i];
                    }
                    for (var i = 0; i < many; i++) light[i] = Math.Max(0, Math.Min(255, light[i])) / 255;
                    squares.Take(column, row, light);
                }
            }
            squares.End();
        }

        private double[] Decode(PdfDict dict, int parts)
        {
            return _file.Numbers(dict["Decode"], 2 * parts);
        }

        /// <summary>One whose dots are written one after another, row by row, each of its colours in as many bits.</summary>
        private void Dots(PdfPicture picture, PdfStream stream)
        {
            var ink = picture.Ink ?? PdfInk.Gray;
            var bits = picture.Ink == null ? 1 : (int)_file.Number(stream.Dict, "BitsPerComponent", 8);
            var parts = ink.Table != null ? 1 : ink.Parts;
            int wide = (int)picture.Wide, high = (int)picture.High;
            if (bits != 1 && bits != 2 && bits != 4 && bits != 8 && bits != 16)
            {
                picture.Fault = "is damaged";
                return;
            }
            var flows = _file.Flow(stream, () => picture.Fault = "breaks off");
            if (parts == 0) // nobody knows how much there should be
            {
                foreach (var _ in flows) { }
                return;
            }
            var row = ((long)wide * parts * bits + 7) / 8;
            if (row > 64 << 20)
            {
                picture.Closed = "more dots than are counted";
                return;
            }
            var sums = new Sums(ink, wide, parts, bits, new Squares(this, picture, ink.Table != null ? ink.Of : ink,
                ink.Table != null ? null : Decode(stream.Dict, parts), wide, high));
            var line = new byte[row];
            long filled = 0, rows = 0, more = 0;
            foreach (var (data, length) in flows)
            {
                if (rows == high && (more += length) > MostMore) break; // what follows is no part of it
                for (var from = 0; from < length && rows < high;)
                {
                    var some = (int)Math.Min(length - from, row - filled);
                    Buffer.BlockCopy(data, from, line, (int)filled, some);
                    from += some;
                    if ((filled += some) < row) continue;
                    filled = 0;
                    rows++;
                    sums.Row(line);
                }
            }
            sums.End();
            if (rows < high) picture.Fault = "breaks off";
        }

        /// <summary>Adds up the dots of rows until a row of squares is whole.</summary>
        private sealed class Sums
        {
            private readonly PdfInk _ink;
            private readonly int _wide, _parts, _bits, _of;
            private readonly Squares _squares;
            private readonly int[] _sums;
            private readonly double[] _light;
            private int _rows, _row;

            public Sums(PdfInk ink, int wide, int parts, int bits, Squares squares)
            {
                _ink = ink;
                _wide = wide;
                _parts = parts;
                _bits = bits;
                _of = ink.Table != null ? ink.Of.Parts : parts;
                _squares = squares;
                _sums = new int[(long)squares.Wide * _of];
                _light = new double[_of];
            }

            public void Row(byte[] row)
            {
                if (_ink.Table != null) Told(row);
                else if (_bits == 8 || _bits == 16)
                    for (int x = 0, i = 0, step = _bits / 8; x < _wide; x++)
                    {
                        var square = (x >> 3) * _parts;
                        for (var part = 0; part < _parts; part++, i += step) _sums[square + part] += row[i];
                    }
                else if (_bits == 1 && _parts == 1)
                    for (var i = 0; i < row.Length; i++) _sums[i] += Ones[row[i]] * 255;
                else
                    for (int x = 0, i = 0; x < _wide; x++)
                        for (var part = 0; part < _parts; part++, i++) _sums[(x >> 3) * _parts + part] += Said(row, i) * 255 / ((1 << _bits) - 1);
                if (++_rows == 8) Flush();
            }

            /// <summary>One number of a row.</summary>
            private int Said(byte[] row, int place)
            {
                if (_bits == 8) return row[place];
                if (_bits == 16) return row[2 * place];
                var bit = place * _bits;
                return row[bit >> 3] >> (8 - _bits - (bit & 7)) & ((1 << _bits) - 1);
            }

            /// <summary>Dots that are places in a table of colours.</summary>
            private void Told(byte[] row)
            {
                var table = _ink.Table;
                for (var x = 0; x < _wide; x++)
                {
                    var from = Said(row, x) * _of;
                    if (from + _of > table.Length) continue;
                    for (var part = 0; part < _of; part++) _sums[(x >> 3) * _of + part] += table[from + part];
                }
            }

            /// <summary>A row of squares is whole.</summary>
            private void Flush()
            {
                for (var column = 0; column < _squares.Wide; column++)
                {
                    var dots = _rows * Math.Min(8, _wide - column * 8) * 255.0;
                    for (var part = 0; part < _of; part++) _light[part] = Math.Min(1, _sums[column * _of + part] / dots);
                    _squares.Take(column, _row, _light);
                }
                Array.Clear(_sums, 0, _sums.Length);
                _row++;
                _rows = 0;
            }

            /// <summary>The picture is over.</summary>
            public void End()
            {
                if (_rows > 0) Flush();
                _squares.End();
            }
        }

        /// <summary>Takes a picture's squares of 8 dots, puts as many together as are kept as one, and finds the most ink in it.</summary>
        private sealed class Squares
        {
            private readonly PdfPicture _picture;
            private readonly PdfInk _ink;
            private readonly double[] _decode, _parts;
            private readonly int _each, _wide;
            private readonly float[] _sums, _press, _inks = new float[4];
            private readonly int[] _counts;
            private readonly bool _inky;

            public readonly int Wide, High;

            public Squares(PdfPictures all, PdfPicture picture, PdfInk ink, double[] decode, int wide, int high)
            {
                _picture = picture;
                _ink = ink;
                _decode = decode;
                _parts = new double[ink.Parts];
                (Wide, High) = ((wide + 7) / 8, (high + 7) / 8);
                _each = (Math.Max(Wide, High) + MostSquares - 1) / MostSquares;
                double across = wide / (8.0 * _each), down = high / (8.0 * _each);
                _wide = (int)Math.Ceiling(across);
                _inky = ink.IsInks && picture.Ink != null;
                var shown = picture.Ink == null ? 1 : ink.Lights(ink.First) != null ? 3 : 0;
                var isPress = picture.Ink != null && ink.IsPress;
                var bytes = (long)(Math.Ceiling(across) * Math.Ceiling(down)) * (shown + (_inky ? 1 : 0) + (isPress ? 4 : 0));
                if ((all._kept += bytes) > MostKept) return; // from here on they are only counted
                if (shown > 0) picture.Colours = new PdfGrid(across, down, shown);
                if (_inky) picture.Inks = new PdfGrid(across, down, 1);
                if (isPress) picture.Press = new PdfGrid(across, down, 4);
                if (isPress) _press = new float[picture.Press.Means.Length];
                _counts = new int[(long)Math.Ceiling(across) * (long)Math.Ceiling(down)];
                if (shown > 0) _sums = new float[picture.Colours.Means.Length];
            }

            /// <summary>A square by its place from the top left, each of its parts 0 to 1 as it is written.</summary>
            public void Take(int column, int row, double[] light)
            {
                for (var i = 0; i < _parts.Length; i++)
                    _parts[i] = _decode == null ? light[i] : _decode[2 * i] + light[i] * (_decode[2 * i + 1] - _decode[2 * i]);
                var cell = row / _each * _wide + column / _each;
                if (_inky)
                {
                    var ink = _parts.Sum() * 100;
                    _picture.MostInk = Math.Max(_picture.MostInk, ink);
                    if (_picture.Inks != null) _picture.Inks.Means[cell] = (byte)Math.Max(_picture.Inks.Means[cell], Math.Min(255, ink / 2));
                }
                if (_counts != null) _counts[cell]++;
                if (_press != null)
                {
                    _ink.Press(_parts, _inks);
                    for (var i = 0; i < 4; i++) _press[4 * cell + i] += float.IsNaN(_inks[i]) ? 0 : _inks[i];
                }
                if (_sums == null) return;
                if (_picture.Ink == null)
                {
                    _sums[cell] += (float)(1 - _parts[0]); // a nought is where it is pressed
                    return;
                }
                var shown = _ink.Lights(_parts);
                for (var i = 0; i < 3; i++) _sums[cell * 3 + i] += (float)shown[i];
            }

            public void End()
            {
                Mean(_sums, _picture.Colours);
                Mean(_press, _picture.Press);
            }

            private void Mean(float[] sums, PdfGrid grid)
            {
                if (sums == null) return;
                var parts = sums.Length / _counts.Length;
                for (var i = 0; i < sums.Length; i++)
                    grid.Means[i] = (byte)Math.Max(0, Math.Min(255, Math.Round(255 * sums[i] / Math.Max(1, _counts[i / parts]))));
            }
        }
    }
}
