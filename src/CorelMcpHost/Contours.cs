using System;
using System.Collections.Generic;
using System.Linq;

namespace CorelMcp.Host
{
    /// <summary>The rectangle round a drawing, or a part of it.</summary>
    internal struct Box
    {
        public double X0, Y0, X1, Y1;

        public double Width => X1 - X0;
        public double Height => Y1 - Y0;
        public Spot Middle => new Spot((X0 + X1) / 2, (Y0 + Y1) / 2);

        public static Box Of(IEnumerable<Spot> points)
        {
            var box = new Box { X0 = double.MaxValue, Y0 = double.MaxValue, X1 = double.MinValue, Y1 = double.MinValue };
            foreach (var spot in points)
            {
                box.X0 = Math.Min(box.X0, spot.X);
                box.Y0 = Math.Min(box.Y0, spot.Y);
                box.X1 = Math.Max(box.X1, spot.X);
                box.Y1 = Math.Max(box.Y1, spot.Y);
            }
            return box;
        }

        public bool Has(Spot spot)
        {
            return X0 <= spot.X && spot.X <= X1 && Y0 <= spot.Y && spot.Y <= Y1;
        }
    }

    /// <summary>What can be measured of a contour: its corners in order, the first again at the end of a closed one.</summary>
    internal static class Contours
    {
        /// <summary>How far a spot is from the side ab.</summary>
        public static double Off(Spot spot, Spot a, Spot b)
        {
            double dx = b.X - a.X, dy = b.Y - a.Y;
            var length = dx * dx + dy * dy;
            var t = length == 0 ? 0 : Math.Max(0, Math.Min(1, ((spot.X - a.X) * dx + (spot.Y - a.Y) * dy) / length));
            return spot.To(new Spot(a.X + t * dx, a.Y + t * dy));
        }

        /// <summary>How far apart two sides are that don't cross, and the corner of one where they are nearest.</summary>
        public static double Apart(Spot a, Spot b, Spot c, Spot d, out Spot place)
        {
            double apart = Off(a, c, d), next = Off(b, c, d);
            place = a;
            if (next < apart) (apart, place) = (next, b);
            if ((next = Off(c, a, b)) < apart) (apart, place) = (next, c);
            if ((next = Off(d, a, b)) < apart) (apart, place) = (next, d);
            return apart;
        }

        public static double Length(List<Spot> points)
        {
            var length = 0.0;
            for (var i = 0; i + 1 < points.Count; i++) length += points[i].To(points[i + 1]);
            return length;
        }

        /// <summary>The area in it; below nothing when it runs with the clock.</summary>
        public static double Area(List<Spot> points)
        {
            var area = 0.0;
            for (var i = 0; i + 1 < points.Count; i++) area += points[i].X * points[i + 1].Y - points[i + 1].X * points[i].Y;
            return area / 2;
        }

        public static bool Inside(Spot spot, List<Spot> points)
        {
            var within = false;
            for (var i = 0; i + 1 < points.Count; i++)
            {
                Spot a = points[i], b = points[i + 1];
                if (a.Y > spot.Y != b.Y > spot.Y && spot.X < (b.X - a.X) * (spot.Y - a.Y) / (b.Y - a.Y) + a.X) within = !within;
            }
            return within;
        }

        /// <summary>
        /// How many of the others each closed contour lies in, and which is the nearest round it (-1: it lies in none).
        /// </summary>
        public static int[] Nested(List<List<Spot>> contours, out int[] holders, Looking looking)
        {
            var boxes = contours.Select(points => Box.Of(points)).ToArray();
            var areas = contours.Select(points => Math.Abs(Area(points))).ToArray();
            // The boxes on the squares of a grid as coarse as each is large: a place then looks at one square of each size.
            var shelves = new Dictionary<(double size, double column, double row), List<int>>();
            for (var n = 0; n < boxes.Length; n++)
            {
                var size = Math.Pow(2, Math.Ceiling(Math.Log(Math.Max(0.01, Math.Max(boxes[n].Width, boxes[n].Height)), 2)));
                for (var i = Math.Floor(boxes[n].X0 / size); i <= Math.Floor(boxes[n].X1 / size); i++)
                    for (var j = Math.Floor(boxes[n].Y0 / size); j <= Math.Floor(boxes[n].Y1 / size); j++)
                    {
                        List<int> there;
                        if (!shelves.TryGetValue((size, i, j), out there)) shelves[(size, i, j)] = there = new List<int>();
                        there.Add(n);
                    }
            }
            var sizes = shelves.Keys.Select(shelf => shelf.size).Distinct().ToArray();
            var levels = new int[contours.Count];
            holders = new int[contours.Count];
            for (var n = 0; n < contours.Count; n++)
            {
                holders[n] = -1;
                var spot = OnIt(contours[n]);
                foreach (var size in sizes)
                {
                    List<int> there;
                    if (!shelves.TryGetValue((size, Math.Floor(spot.X / size), Math.Floor(spot.Y / size)), out there)) continue;
                    foreach (var other in there)
                    {
                        looking.GoOn();
                        if (areas[other] <= areas[n] || !boxes[other].Has(spot)) continue;
                        looking.GoOn(contours[other].Count);
                        if (!Inside(spot, contours[other])) continue;
                        levels[n]++;
                        if (holders[n] < 0 || areas[other] < areas[holders[n]]) holders[n] = other;
                    }
                }
            }
            return levels;
        }

        /// <summary>The middle of its longest side, not a corner: contours that touch do so at corners more often.</summary>
        private static Spot OnIt(List<Spot> points)
        {
            int longest = 0;
            var size = -1.0;
            for (var i = 0; i + 1 < points.Count; i++)
                if (points[i].To(points[i + 1]) > size)
                {
                    longest = i;
                    size = points[i].To(points[i + 1]);
                }
            Spot a = points[longest], b = points[longest + 1];
            return new Spot((a.X + b.X) / 2, (a.Y + b.Y) / 2);
        }
    }

    /// <summary>Sides by the squares of a grid they run through, to find neighbours without looking at everything.</summary>
    internal sealed class Grid
    {
        /// <summary>All that is put in runs through no more squares than about this many, however far it goes.</summary>
        private const double MostSquares = 5e6;

        /// <summary>Stirs a square's column and row: .NET's hash of a long gives all squares of a diagonal one number.</summary>
        private const long Stir = unchecked((long)0x9E3779B97F4A7C15UL);

        private readonly double _size;

        /// <summary>By square: the last entry made there. By entry: whose it is, and the entry before it there (-1: none).</summary>
        private readonly Dictionary<long, int> _last = new Dictionary<long, int>();
        private int[] _whose = new int[256];
        private int[] _before = new int[256];
        private int _entries;

        /// <summary>By side: the last question that found it.</summary>
        private int[] _found = new int[256];
        private int _question;

        private long[] _squares = new long[16];

        /// <param name="size">How large its squares are, mm.</param>
        /// <param name="length">How long all is that will be put in, mm.</param>
        public Grid(double size, double length = 0)
        {
            _size = Math.Max(size, length / MostSquares);
        }

        public void Add(int side, Spot a, Spot b)
        {
            if (side >= _found.Length) Array.Resize(ref _found, Math.Max(side + 1, _found.Length * 2));
            for (var n = Squares(a, b, 0) - 1; n >= 0; n--)
            {
                if (_entries == _whose.Length)
                {
                    Array.Resize(ref _whose, _entries * 2);
                    Array.Resize(ref _before, _entries * 2);
                }
                int before;
                _whose[_entries] = side;
                _before[_entries] = _last.TryGetValue(_squares[n], out before) ? before : -1;
                _last[_squares[n]] = _entries++;
            }
        }

        /// <summary>What runs through the squares within that distance of the side ab, each once.</summary>
        public void Near(Spot a, Spot b, double within, List<int> found)
        {
            found.Clear();
            _question++;
            for (var n = Squares(a, b, within) - 1; n >= 0; n--)
            {
                int entry;
                if (!_last.TryGetValue(_squares[n], out entry)) continue;
                for (; entry >= 0; entry = _before[entry])
                {
                    if (_found[_whose[entry]] == _question) continue;
                    _found[_whose[entry]] = _question;
                    found.Add(_whose[entry]);
                }
            }
        }

        /// <summary>The squares within that distance of a side: column by column, those of its part in the column.</summary>
        private int Squares(Spot a, Spot b, double within)
        {
            if (a.X > b.X) (a, b) = (b, a);
            var slope = b.X - a.X > 1e-9 ? (b.Y - a.Y) / (b.X - a.X) : 0;
            var count = 0;
            var last = (long)Math.Floor((b.X + within) / _size);
            for (var i = (long)Math.Floor((a.X - within) / _size); i <= last; i++)
            {
                double y0 = a.Y, y1 = b.Y;
                if (slope != 0)
                {
                    y0 = a.Y + (Math.Max(a.X, Math.Min(b.X, i * _size - within)) - a.X) * slope;
                    y1 = a.Y + (Math.Max(a.X, Math.Min(b.X, (i + 1) * _size + within)) - a.X) * slope;
                }
                var top = (long)Math.Floor((Math.Max(y0, y1) + within) / _size);
                for (var j = (long)Math.Floor((Math.Min(y0, y1) - within) / _size); j <= top; j++)
                {
                    if (count == _squares.Length) Array.Resize(ref _squares, count * 2);
                    _squares[count++] = unchecked(((i << 32) ^ (j & 0xffffffffL)) * Stir);
                }
            }
            return count;
        }
    }
}
