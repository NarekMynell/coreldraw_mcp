using System;
using System.Collections.Generic;
using System.Linq;

namespace CorelMcp.Host
{
    /// <summary>
    /// What of closed contours is narrower than the plate they are cut from is thick, the narrowest first: holes and
    /// slots, steel (between two cuts, or a neck, a stroke, a tongue of one contour), and gaps between pieces or in one.
    /// metalwork's check_dxf.py measures the same way.
    /// </summary>
    internal sealed class ThinPlaces
    {
        /// <summary>A circle flattened is a hair narrower than it is: what is thinner by less than this, mm, will do.</summary>
        private const double Hair = 0.05;

        /// <summary>Nobody asks how narrow a hole wider than this, mm, is somewhere.</summary>
        private const double Wide = 50;

        /// <summary>How wide the narrowest hole is, whatever the plate; null: there is none.</summary>
        public readonly double? NarrowestHole;

        public readonly List<(double size, Spot place)> Holes = new List<(double, Spot)>();
        public readonly List<(double size, Spot place)> Steel = new List<(double, Spot)>();
        public readonly List<(double size, Spot place)> Gaps = new List<(double, Spot)>();

        /// <param name="contours">Closed ones, flattened.</param>
        /// <param name="levels">How many of the others each lies in: an even number, and it is a piece, else a hole.</param>
        /// <param name="holders">The nearest round each, -1 for none.</param>
        /// <param name="thickness">The plate's, mm; 0: nobody said, and nothing is too narrow.</param>
        public ThinPlaces(List<List<Spot>> contours, int[] levels, int[] holders, double thickness)
        {
            var limit = thickness > 0 ? thickness - Hair : 0;
            var wide = contours.Select(points => Whole(points)).ToArray();
            var narrowest = double.PositiveInfinity;
            foreach (var n in Enumerable.Range(0, contours.Count).OrderBy(n => wide[n].width))
            {
                var points = contours[n];
                var (width, convex) = wide[n];
                var hole = levels[n] % 2 != 0;
                var place = Box.Of(points).Middle;
                // A hole's own width is told whatever the plate, so it is looked for as far as it may be the narrowest.
                var reach = Math.Min(width, hole ? Math.Max(limit, Math.Min(narrowest, Wide)) : limit);
                double around = Contours.Length(points), area = Math.Abs(Contours.Area(points));
                if (convex && (thickness <= 0 || 4 * Math.PI * area > 0.6 * around * around))
                    reach = 0; // as wide as it is as a whole: too round for an end that stays thin
                if (reach > Straits.Same || limit > Straits.Same && !convex)
                {
                    var straits = new Straits(points, reach, convex ? 0 : limit, thickness, convex);
                    if (straits.Within != null) (width, place) = straits.Within.Value;
                    if (straits.Outside != null) (hole ? Steel : Gaps).Add(straits.Outside.Value);
                }
                if (hole) narrowest = Math.Min(narrowest, width);
                if (width < limit) (hole ? Holes : Steel).Add((width, place));
            }
            if (limit > Straits.Same) Between(contours, levels, holders, limit);
            if (!double.IsInfinity(narrowest)) NarrowestHole = narrowest;
            foreach (var found in new[] { Holes, Steel, Gaps }) found.Sort((one, other) => Told(one).CompareTo(Told(other)));
        }

        /// <summary>By what places are told: the narrowest first, those as narrow as each other as they lie.</summary>
        private static (double, double, double) Told((double size, Spot place) one)
        {
            return (Math.Round(one.size, 2), Math.Round(one.place.X, 1), Math.Round(one.place.Y, 1));
        }

        /// <summary>
        /// How wide a contour is as a whole (a circle's diameter, a slot's width whatever way it lies, a triangle's largest
        /// circle), and whether it is convex.
        /// </summary>
        internal static (double width, bool convex) Whole(List<Spot> points)
        {
            // Sides too short to have a direction would stop the look for the farthest corner on its way.
            points = points.Select(spot => new Spot(Math.Round(spot.X, 4), Math.Round(spot.Y, 4))).ToList();
            var hull = Hull(points);
            var around = Contours.Length(points);
            if (hull.Count < 3 || around <= 0) return (0, true);
            // The least distance between two lines that hold it: one lies along a side, the other goes round with it.
            var width = double.PositiveInfinity;
            for (int n = 0, across = 1; n < hull.Count; n++)
            {
                Spot a = hull[n], b = hull[(n + 1) % hull.Count];
                double size = a.To(b), ux = (b.X - a.X) / size, uy = (b.Y - a.Y) / size;
                double Away(int corner)
                {
                    var spot = hull[corner % hull.Count];
                    return (spot.Y - a.Y) * ux - (spot.X - a.X) * uy;
                }
                while (Away(across + 1) > Away(across)) across++;
                width = Math.Min(width, Away(across));
            }
            // Convex: nothing between two corners of the hull leaves the line that joins them.
            var corners = new HashSet<Spot>(hull);
            var convex = true;
            var start = points.IndexOf(hull[0]);
            var here = start;
            for (var n = 1; convex && n < points.Count; n++)
            {
                int At(int step) => (start + step) % (points.Count - 1); // the last is the first again
                if (!corners.Contains(points[At(n)])) continue;
                for (var between = here - start + 1; convex && between < n; between++)
                    convex = Contours.Off(points[At(between)], points[here % (points.Count - 1)], points[At(n)]) <= Straits.Same;
                here = start + n;
            }
            return (Math.Min(width, 4 * Math.Abs(Contours.Area(points)) / around), convex);
        }

        /// <summary>The convex outline round a contour, against the clock.</summary>
        private static List<Spot> Hull(List<Spot> points)
        {
            var sorted = points.OrderBy(spot => spot.X).ThenBy(spot => spot.Y).ToList();
            var hull = new List<Spot>();
            void Half(int from, int to, int step)
            {
                var first = hull.Count;
                for (var i = from; i != to + step; i += step)
                {
                    var spot = sorted[i];
                    while (hull.Count - first > 1)
                    {
                        Spot a = hull[hull.Count - 2], b = hull[hull.Count - 1];
                        if ((b.X - a.X) * (spot.Y - a.Y) - (b.Y - a.Y) * (spot.X - a.X) > 0) break;
                        hull.RemoveAt(hull.Count - 1);
                    }
                    if (hull.Count == first || !hull[hull.Count - 1].Equals(spot)) hull.Add(spot);
                }
                hull.RemoveAt(hull.Count - 1); // where the other half begins
            }
            Half(0, sorted.Count - 1, 1);
            Half(sorted.Count - 1, 0, -1);
            return hull;
        }

        /// <summary>
        /// Where two contours with nothing between them run nearer to each other than that. Between a contour and one in it
        /// lies what the outer one is, between two side by side what is round both: a piece's is steel, a hole's a gap.
        /// </summary>
        private void Between(List<List<Spot>> contours, int[] levels, int[] holders, double limit)
        {
            var sides = new List<(int of, int at)>();
            var grid = new Grid(Math.Max(limit, 1), contours.Sum(Contours.Length));
            var found = new Dictionary<(int, int), (double size, Spot place)>();
            // To each of the contours before: as near as this one has been seen to come.
            var reach = new double[contours.Count];
            var seen = new int[contours.Count];
            var near = new List<int>();
            for (var n = 0; n < contours.Count; n++)
            {
                var from = sides.Count;
                for (var i = 0; i + 1 < contours[n].Count; i++)
                {
                    Spot a = contours[n][i], b = contours[n][i + 1];
                    var size = a.To(b);
                    if (size == 0) continue;
                    sides.Add((n, i));
                    grid.Near(a, b, limit, near);
                    foreach (var side in near)
                    {
                        var (of, at) = sides[side];
                        Spot c = contours[of][at], d = contours[of][at + 1];
                        var least = seen[of] == n ? reach[of] : limit;
                        var far = least + size + c.To(d);
                        if (Math.Abs(c.X - a.X) > far || Math.Abs(c.Y - a.Y) > far) continue;
                        double apart = Contours.Off(a, c, d), next = Contours.Off(b, c, d);
                        var place = a;
                        if (next < apart) (apart, place) = (next, b);
                        if ((next = Contours.Off(c, a, b)) < apart) (apart, place) = (next, c);
                        if ((next = Contours.Off(d, a, b)) < apart) (apart, place) = (next, d);
                        if (apart <= Straits.Same || apart >= least) continue;
                        reach[of] = apart;
                        seen[of] = n;
                        if (holders[of] == holders[n] || holders[of] == n || holders[n] == of) found[(of, n)] = (apart, place);
                    }
                }
                for (var side = from; side < sides.Count; side++)
                    grid.Add(side, contours[n][sides[side].at], contours[n][sides[side].at + 1]);
            }
            foreach (var one in found)
            {
                int level = levels[one.Key.Item1], other = levels[one.Key.Item2];
                (((level == other ? level - 1 : Math.Min(level, other)) & 1) == 0 ? Steel : Gaps).Add(one.Value);
            }
        }
    }

    /// <summary>
    /// The narrowest place of one closed contour on each side of its line: where two stretches of it face each other, along
    /// each other, or a corner before a side or another corner. The line across it leaves both squarely, and what it cuts
    /// off is an end of its own, not a corner or a jag. A point is let be, unless it stays thinner than the plate for longer
    /// than one of 15 degrees does.
    /// </summary>
    internal sealed class Straits
    {
        /// <summary>Two lines this near, mm, are one.</summary>
        public const double Same = 0.02;

        /// <summary>Sides as near as this to one direction run along each other; those of a point lie farther apart.</summary>
        private static readonly double Along = Math.Cos(15 * Math.PI / 180);

        /// <summary>A point of 15 degrees is so many times as long around as it is wide.</summary>
        private static readonly double Long = 1 / Math.Sin(7.5 * Math.PI / 180);

        /// <summary>How much of the strip as long and as wide as it an end fills: a stroke's all of it, a point's half.</summary>
        private const double Full = 0.75;

        /// <summary>A jag less deep than this, mm, is the cut's roughness, and no part of its own.</summary>
        private const double Deep = 1;

        /// <summary>Where a side starts, its direction and length; the way along the contour to its start, and twice the area
        /// swept on that way.</summary>
        private struct Side
        {
            public Spot From, To;
            public double Ux, Uy, Length, Before, Swept;
        }

        private readonly Side[] _sides;
        private readonly double _around, _swept, _long;
        private readonly bool _convex;
        private readonly Grid _grid;
        private readonly List<int> _between = new List<int>();

        /// <summary>By side of the line, within it and outside it: how narrow, and where.</summary>
        private readonly double[] _size;
        private readonly Spot?[] _place = new Spot?[2];

        /// <summary>The narrowest within it and outside it; null: nothing is narrower than was asked for.</summary>
        public (double size, Spot place)? Within => Found(0);
        public (double size, Spot place)? Outside => Found(1);

        private (double, Spot)? Found(int side) => _place[side] == null ? ((double, Spot)?)null : (_size[side], _place[side].Value);

        /// <param name="points">The contour.</param>
        /// <param name="within">What isn't narrower than this within it, mm, isn't told; and outside it.</param>
        /// <param name="outside"></param>
        /// <param name="thickness">The plate's, mm; 0: a point is let be however long.</param>
        /// <param name="convex">Whether it is: then only a point can be narrower than all of it is.</param>
        public Straits(List<Spot> points, double within, double outside, double thickness, bool convex)
        {
            _size = new[] { within, outside };
            _long = thickness > 0 ? thickness * Long : double.PositiveInfinity;
            _convex = convex;
            var clockwise = Contours.Area(points) < 0;
            Spot At(int n) => points[clockwise ? points.Count - 1 - n : n];
            var sides = new List<Side>(points.Count);
            for (var n = 0; n + 1 < points.Count; n++)
            {
                Spot a = At(n), b = At(n + 1);
                var size = a.To(b);
                if (size <= 1e-6) continue;
                sides.Add(new Side
                {
                    From = a, To = b, Ux = (b.X - a.X) / size, Uy = (b.Y - a.Y) / size, Length = size, Before = _around, Swept = _swept
                });
                _around += size;
                _swept += a.X * b.Y - b.X * a.Y;
            }
            _sides = sides.ToArray();
            if (_sides.Length == 0) return;
            var typical = _sides.Select(side => side.Length).OrderBy(size => size).ElementAt(_sides.Length / 2);
            _grid = new Grid(Math.Max(1, Math.Max(typical, Math.Max(within, outside))), _around);
            for (var n = 0; n < _sides.Length; n++) _grid.Add(n, _sides[n].From, _sides[n].To);
            var near = new List<int>();
            for (var n = 0; n < _sides.Length; n++)
            {
                _grid.Near(_sides[n].From, _sides[n].To, Math.Max(_size[0], _size[1]), near);
                foreach (var other in near)
                    if (other < n) Face(other, n);
            }
        }

        /// <summary>The places between side j and side i, which comes after it.</summary>
        private void Face(int j, int i)
        {
            Side a = _sides[j], b = _sides[i];
            if (b.Before + b.Length - a.Before < 2 * Deep || _around - b.Before + a.Before + a.Length < 2 * Deep) return; // neighbours
            var reach = Math.Max(_size[0], _size[1]);
            double dx = b.From.X - a.From.X, dy = b.From.Y - a.From.Y;
            if (Math.Max(Math.Abs(dx), Math.Abs(dy)) > reach + a.Length + b.Length) return;
            // The corner at the start of i before the side j, and the other way about.
            double along = dx * a.Ux + dy * a.Uy, away = dy * a.Ux - dx * a.Uy;
            if (along >= 0 && along <= a.Length && Math.Abs(away) > Same && Math.Abs(away) < reach &&
                Squarely(i, away * a.Uy, -away * a.Ux, away > 0))
            {
                var turn = away > 0 ? 1 : -1;
                Tell(Math.Abs(away), away > 0 ? 0 : 1, new Spot(a.From.X + along * a.Ux, a.From.Y + along * a.Uy),
                    -a.Uy * turn, a.Ux * turn, j, i, b.Before - a.Before - along);
            }
            along = -dx * b.Ux - dy * b.Uy;
            away = dx * b.Uy - dy * b.Ux;
            if (along >= 0 && along <= b.Length && Math.Abs(away) > Same && Math.Abs(away) < reach &&
                Squarely(j, away * b.Uy, -away * b.Ux, away > 0))
            {
                var turn = away > 0 ? 1 : -1;
                Tell(Math.Abs(away), away > 0 ? 0 : 1, a.From, b.Uy * turn, -b.Ux * turn, j, i, b.Before + along - a.Before);
            }
            // The two corners before each other.
            var apart = Math.Sqrt(dx * dx + dy * dy);
            if (apart > Same && apart < reach)
                for (var side = 0; side < 2; side++)
                    if (Squarely(j, dx, dy, side == 0) && Squarely(i, -dx, -dy, side == 0))
                        Tell(apart, side, a.From, dx / apart, dy / apart, j, i, b.Before - a.Before);
            if (a.Ux * b.Ux + a.Uy * b.Uy <= -Along) Follow(j, i);
        }

        /// <summary>
        /// Whether the corner at the start of side i is the nearest place of the contour to whoever stands off it in the
        /// direction w, on that side of the line.
        /// </summary>
        private bool Squarely(int i, double wx, double wy, bool within)
        {
            Side before = _sides[(i + _sides.Length - 1) % _sides.Length], after = _sides[i];
            var hair = 1e-3 * Math.Sqrt(wx * wx + wy * wy);
            return wx * before.Ux + wy * before.Uy >= -hair && wx * after.Ux + wy * after.Uy <= hair &&
                   wy * (before.Ux + after.Ux) - wx * (before.Uy + after.Uy) > 0 == within;
        }

        /// <summary>
        /// The narrowest places where sides j and i run along each other. All that a line across them must be changes evenly
        /// along j: how long it is (d), where on i it ends, and the ways between its ends.
        /// </summary>
        private void Follow(int j, int i)
        {
            Side a = _sides[j], b = _sides[i];
            double dx = b.From.X - a.From.X, dy = b.From.Y - a.From.Y;
            // Across, as far off square on one as on the other.
            double wx = b.Uy - a.Uy, wy = a.Ux - b.Ux, both = Math.Sqrt(wx * wx + wy * wy);
            wx /= both;
            wy /= both;
            double d = 2 * (dx * b.Uy - dy * b.Ux) / both, dt = 2 * (a.Uy * b.Ux - a.Ux * b.Uy) / both;
            var slant = wx * b.Ux + wy * b.Uy;
            double e = d * slant - dx * b.Ux - dy * b.Uy, et = dt * slant + b.Ux * a.Ux + b.Uy * a.Uy;
            double t0 = 0, t1 = a.Length;
            Clip(ref t0, ref t1, e, et);
            Clip(ref t0, ref t1, b.Length - e, -et);
            if (t1 - t0 < 1e-6) return;
            var side = d + dt * (t0 + t1) / 2 > 0 ? 0 : 1;
            if (side == 1)
            {
                d = -d;
                dt = -dt;
                wx = -wx;
                wy = -wy;
            }
            if (Math.Min(d + dt * t0, d + dt * t1) >= _size[side]) return;
            double way = b.Before - a.Before + e, wayt = et - 1, back = _around - way, backt = -wayt;
            Clip(ref t0, ref t1, d - Same, dt);
            foreach (var (s, st) in new[] { (way, wayt), (back, backt) })
            {
                Clip(ref t0, ref t1, s - 2 * d, st - 2 * dt);
                Clip(ref t0, ref t1, s - d - 2 * Deep, st - dt);
            }
            void Tried(double low, double high)
            {
                if (low > high) return;
                foreach (var t in new[] { low, (low + high) / 2, high })
                    Tell(d + dt * t, side, new Spot(a.From.X + t * a.Ux, a.From.Y + t * a.Uy), wx, wy, j, i, way + wayt * t);
            }
            Tried(t0, t1);
            if (double.IsInfinity(_long)) return;
            foreach (var (s, st) in new[] { (way, wayt), (back, backt) })
            {
                double low = t0, high = t1;
                Clip(ref low, ref high, s - _long, st);
                Tried(low, high);
            }
        }

        /// <summary>Keep the part of t0..t1 where a + b t is not below nothing.</summary>
        private static void Clip(ref double t0, ref double t1, double a, double b)
        {
            if (b > 1e-12) t0 = Math.Max(t0, -a / b);
            else if (b < -1e-12) t1 = Math.Min(t1, -a / b);
            else if (a < 0) (t0, t1) = (1, 0);
        }

        /// <summary>
        /// A line across, d long, from p on side j in the direction w to side i: kept when it is the narrowest yet, cuts off
        /// an end of its own on both ways between its ends, and nothing lies in between.
        /// </summary>
        private void Tell(double d, int side, Spot p, double wx, double wy, int j, int i, double way)
        {
            if (d <= Same || d >= _size[side] - 1e-9) return;
            if (Math.Min(way, _around - way) < Math.Max(2 * d, d + 2 * Deep) - 1e-9) return;
            var q = new Spot(p.X + wx * d, p.Y + wy * d);
            // Twice the area the way from p on to q shuts in with the line: below nothing where that is outside the contour.
            Side a = _sides[j], b = _sides[i];
            var shut = Cross(p, a.To) + b.Swept - a.Swept - Cross(a.From, a.To) + Cross(b.From, q) + Cross(q, p);
            if (Point(shut, way, d, side) || Point(_swept - shut, _around - way, d, side)) return;
            Spot from = new Spot(p.X + wx * d * 0.05, p.Y + wy * d * 0.05), to = new Spot(p.X + wx * d * 0.95, p.Y + wy * d * 0.95);
            _grid.Near(from, to, 0, _between);
            foreach (var n in _between)
            {
                var other = _sides[n];
                double one = (from.X - other.From.X) * other.Uy - (from.Y - other.From.Y) * other.Ux;
                double two = (to.X - other.From.X) * other.Uy - (to.Y - other.From.Y) * other.Ux;
                if (one > 0 == two > 0) continue;
                var part = one / (one - two);
                var along = (from.X + (to.X - from.X) * part - other.From.X) * other.Ux +
                            (from.Y + (to.Y - from.Y) * part - other.From.Y) * other.Uy;
                if (along >= 0 && along <= other.Length) return;
            }
            _size[side] = d;
            _place[side] = new Spot(p.X + wx * d / 2, p.Y + wy * d / 2);
        }

        /// <summary>Whether what a line cuts off, so long around and with twice that area, is a mere point.</summary>
        private bool Point(double area, double way, double d, int side)
        {
            if (way >= _long - 1e-6 || side == 1 && area >= 0) return false;
            return _convex || Math.Abs(area) < Full * d * (way - d);
        }

        private static double Cross(Spot one, Spot other)
        {
            return one.X * other.Y - other.X * one.Y;
        }
    }
}
