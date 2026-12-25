using System;
using System.Collections.Generic;
using System.Linq;

namespace CorelMcp.Host
{
    /// <summary>
    /// The lines of a page that are drawn as shapes, as many programs do it: each that is thinner than that is told, with how thick
    /// it is and where. What lies beside another shape of about its colour that was drawn right before or after it is none: it is a
    /// strip of something wider.
    /// </summary>
    internal sealed class PdfHairs
    {
        /// <summary>
        /// In so many places along its edge a line is measured; so many contours are looked at together; and what lies under the next
        /// shape is only looked for among so many.
        /// </summary>
        private const int Places = 24, MostTogether = 64, MostUnder = 1000000;

        /// <summary>Edges as near as this, points, are one; and colours as near as this are those of one field.</summary>
        private const double Crack = 0.06, Step = 0.25;

        /// <summary>
        /// What is thinner than that, points, was meant as a line only when it is drawn as one or as a box: drawings that were
        /// traced or blended are full of rests that have a length and nothing else.
        /// </summary>
        private const double Nothing = 0.015;

        private readonly double _thick, _long;
        private readonly Looking _looking;
        private readonly Action<double, Box, string> _tell;

        /// <summary>Those of the last shape, and the field before it that went on with it.</summary>
        private readonly List<Field> _fields = new List<Field>();

        /// <summary>The last shape, the line drawn since, and the field that may go on with the next one.</summary>
        private PdfPath _path;
        private PdfLook _look;
        private PdfMark _line;
        private Field _open;

        /// <summary>One line: a contour by itself, or what lies between that and others.</summary>
        private sealed class Hair
        {
            public PdfPath Path;
            public int At;
            public bool IsBetween;
            public double Width;
            public Spot[] Edge;

            /// <summary>What of it is seen; null: nothing.</summary>
            public Box? Seen;
            public string Colour;
        }

        /// <summary>What lies side by side, one drawn after the other, and how wide all of it is.</summary>
        private sealed class Field
        {
            public readonly List<Hair> Hairs = new List<Hair>();
            public double Width;
        }

        /// <summary>For lines thinner than that and at least so long, points. What is told: how thick, where, and in what colour.</summary>
        public PdfHairs(double thick, double far, Looking looking, Action<double, Box, string> tell)
        {
            _thick = thick;
            _long = far;
            _looking = looking;
            _tell = tell;
        }

        /// <summary>One thing the page paints; of a box on it, what is seen there.</summary>
        public void Take(PdfMark mark, string colour, Func<Box, Box?> seen)
        {
            if (mark.What == "line")
            {
                foreach (var field in _fields) field.Hairs.RemoveAll(hair => hair.Path == _path && IsRound(mark, hair));
                _line = mark;
                return;
            }
            if (mark.What != "shape" || mark.Path == null) return;
            var path = mark.Path;
            var look = PdfLook.Of(mark.Ink, mark.Parts);
            var goesOn = _path != null && AreNear(_look, look);
            var hairs = Find(path, mark.Odd).Where(hair => _line == null || !IsRound(_line, hair)).OrderBy(hair => hair.At).ToList();
            var strips = hairs.Where(hair => !hair.IsBetween).ToList();
            var isFirst = strips.Count > 0 && strips[0].At == 0;
            if (_open != null && goesOn && !isFirst && AreBeside(_open.Hairs.LastOrDefault(), path, 0)) _open.Width = _thick;
            // An outline that is drawn as a shape hides what is thinner under it.
            if (!mark.Clear && _fields.Sum(field => (long)field.Hairs.Count) * path.Boxes.Count <= MostUnder)
                foreach (var field in _fields) field.Hairs.RemoveAll(hair => hair.Path == _path && IsUnder(hair, path));
            Tell(isFirst ? _open : null);
            for (var i = 0; i < strips.Count; i++)
            {
                var hair = strips[i];
                var isStrip = hair.At > 0 ? AreBeside(hair, path, hair.At - 1) : goesOn && AreBeside(hair, _path, _path.Boxes.Count - 1);
                var isNext = i > 0 ? strips[i - 1].At == hair.At - 1 : isFirst && _open != null;
                // The one before it is as thin, and both are parts of one; or it is thicker.
                if (!(isStrip && isNext)) _fields.Add(_open = new Field { Width = isStrip ? _thick : 0 });
                _open.Hairs.Add(hair);
                _open.Width += hair.Width;
                var isLast = i + 1 == strips.Count || strips[i + 1].At > hair.At + 1;
                if (isLast && hair.At + 1 < path.Boxes.Count && AreBeside(hair, path, hair.At + 1)) _open.Width = _thick;
            }
            if (strips.Count == 0 || strips[strips.Count - 1].At < path.Boxes.Count - 1) _open = null;
            foreach (var hair in hairs)
            {
                (hair.Seen, hair.Colour) = (seen(path.Boxes[hair.At]), colour);
                if (hair.IsBetween) _fields.Insert(0, new Field { Hairs = { hair }, Width = hair.Width });
            }
            (_path, _look, _line) = (path, look, null);
        }

        /// <summary>Nothing more is painted.</summary>
        public void End()
        {
            Tell(null);
            (_path, _line, _open) = (null, null, null);
        }

        private void Tell(Field but)
        {
            foreach (var hair in _fields.Where(field => field != but && field.Width < _thick).SelectMany(field => field.Hairs))
                if (hair.Seen is Box box) _tell(hair.Width, box, hair.Colour);
            _fields.RemoveAll(field => field != but);
        }

        /// <summary>Colours nobody can tell may be near.</summary>
        private static bool AreNear(PdfLook one, PdfLook other)
        {
            return !(Math.Max(Math.Abs(one.R - other.R), Math.Max(Math.Abs(one.G - other.G), Math.Abs(one.B - other.B))) > Step);
        }

        /// <summary>Whether that line is drawn round it, which makes it as much thicker.</summary>
        private bool IsRound(PdfMark line, Hair hair)
        {
            if (line.Width + hair.Width < _thick || hair.At >= line.Whole.Count) return false;
            Box box = hair.Path.Boxes[hair.At], round = line.Whole[hair.At];
            return new[] { box.X0 - round.X0, box.Y0 - round.Y0, round.X1 - box.X1, round.Y1 - box.Y1 }
                .All(off => off > -Crack && off < 3 * line.Width + Crack);
        }

        private static bool AreNear(Box one, Box other)
        {
            return one.X0 <= other.X1 + Crack && one.X1 >= other.X0 - Crack && one.Y0 <= other.Y1 + Crack && one.Y1 >= other.Y0 - Crack;
        }

        /// <summary>Whether all of it lies in what that shape paints.</summary>
        private bool IsUnder(Hair hair, PdfPath path)
        {
            var box = hair.Path.Boxes[hair.At];
            var near = Enumerable.Range(0, path.Boxes.Count).Where(i => AreNear(path.Boxes[i], box)).Take(MostTogether).ToList();
            return near.Count > 0 && near.Count < MostTogether && hair.Edge.All(spot => near.Count(i => IsIn(path.Contours()[i].Spots, spot, 0)) % 2 == 1);
        }

        /// <summary>Whether that contour goes on where the line has one of its sides: it doesn't lie in the middle of it.</summary>
        private bool AreBeside(Hair hair, PdfPath path, int at)
        {
            if (hair == null || !AreNear(path.Boxes[at], hair.Path.Boxes[hair.At])) return false;
            var spots = path.Contours()[at].Spots;
            var count = hair.Edge.Count(spot => IsIn(spots, spot, Crack));
            return count >= 0.35 * Places && hair.Edge.Count(spot => IsIn(spots, spot, -Crack)) <= 0.75 * Places;
        }

        /// <summary>Whether a spot lies in a contour, or as near to it; less than nothing: in it and no nearer to its edge.</summary>
        private bool IsIn(Spot[] spots, Spot spot, double near)
        {
            var isIn = false;
            for (var i = 0; i < spots.Length; i++)
            {
                _looking.GoOn();
                Spot a = spots[(i + spots.Length - 1) % spots.Length], b = spots[i];
                if (near != 0 && Contours.Off(spot, a, b) <= Math.Abs(near)) return near > 0;
                if (a.Y > spot.Y != b.Y > spot.Y && spot.X < a.X + (spot.Y - a.Y) / (b.Y - a.Y) * (b.X - a.X)) isIn = !isIn;
            }
            return isIn;
        }

        // ------------------------------------------------------------ in one shape

        /// <summary>What of a shape is as thin all along: a contour of its own, what lies between two of them, or between all there are.</summary>
        private List<Hair> Find(PdfPath path, bool odd)
        {
            var found = new List<Hair>();
            var known = new Dictionary<(double x, double y), List<int>>();
            for (var i = 0; i < path.Boxes.Count; i++)
            {
                _looking.GoOn();
                if (path.Sizes[i].length < 2 * _long || Math.Max(path.Boxes[i].Width, path.Boxes[i].Height) < _long) continue; // a crumb, however rugged
                if (IsThin(Math.Abs(path.Sizes[i].area), path.Sizes[i].length)) Try(i);
                else if (path.Boxes.Count > 1) Ring(i);
            }
            if (found.Count == 0 && path.Boxes.Count > 2 && path.Boxes.Count <= MostTogether) Net();
            return found;

            // Two that lie one in the other, as near on every side.
            void Ring(int i)
            {
                var box = path.Boxes[i];
                double x = Math.Round(box.Middle.X), y = Math.Round(box.Middle.Y);
                for (var near = 0; near < 9; near++)
                {
                    if (!known.TryGetValue((x + near / 3 - 1, y + near % 3 - 1), out var others)) continue;
                    foreach (var other in others)
                    {
                        _looking.GoOn();
                        var of = path.Boxes[other];
                        var off = new[] { box.X0 - of.X0, box.Y0 - of.Y0, of.X1 - box.X1, of.Y1 - box.Y1 };
                        double least = off.Min(), most = off.Max(), farthest = Math.Max(-least, most);
                        if (farthest > 5 * _thick || farthest < 1e-3 || least < 0 && most > 0) continue;
                        var (one, two) = (path.Sizes[i], path.Sizes[other]);
                        // Where both go the same way round, all that lies in the outer one is painted.
                        if (!odd && one.area * two.area > 0 || !IsThin(Math.Abs(Math.Abs(one.area) - Math.Abs(two.area)), one.length + two.length)) continue;
                        Try(least < 0 ? i : other, least < 0 ? other : i);
                        break;
                    }
                }
                if (!known.TryGetValue((x, y), out var here)) known[(x, y)] = here = new List<int>();
                if (here.Count < MostTogether) here.Add(i);
            }

            // A frame with more openings than one: what lies in an odd number of the contours, or in more that go one way than the other.
            void Net()
            {
                double area = 0;
                for (var i = 0; i < path.Boxes.Count; i++)
                {
                    var box = path.Boxes[i];
                    var isHole = odd && path.Boxes.Where((other, j) => j != i && other.X0 <= box.X0 && other.Y0 <= box.Y0 && other.X1 >= box.X1 && other.Y1 >= box.Y1)
                        .Count() % 2 == 1;
                    area += odd ? Math.Abs(path.Sizes[i].area) * (isHole ? -1 : 1) : path.Sizes[i].area;
                }
                if (IsThin(Math.Abs(area), path.Sizes.Sum(one => one.length)))
                    Try(Enumerable.Range(0, path.Boxes.Count).OrderByDescending(i => path.Boxes[i].Width + path.Boxes[i].Height).ToArray());
            }

            // How thick it is in so many places all along its edge; the first of the contours is the outer one.
            void Try(params int[] which)
            {
                var pieces = new List<(Spot from, Spot to)>();
                foreach (var one in which)
                {
                    var spots = path.Contours()[one].Spots;
                    for (var i = 0; i < spots.Length; i++)
                    {
                        var from = spots[(i + spots.Length - 1) % spots.Length];
                        if (!from.Equals(spots[i])) _looking.Put(pieces, (from, spots[i]), 32);
                    }
                }
                double all = pieces.Sum(piece => piece.from.To(piece.to)), gone = 0;
                var edge = new List<Spot>();
                var across = new List<double>();
                for (var i = 0; i < pieces.Count; i++)
                {
                    var (from, to) = pieces[i];
                    var size = from.To(to);
                    while (edge.Count < Places && (edge.Count + 0.5) / Places * all <= gone + size)
                    {
                        var part = ((edge.Count + 0.5) / Places * all - gone) / size;
                        var at = new Spot(from.X + (to.X - from.X) * part, from.Y + (to.Y - from.Y) * part);
                        edge.Add(at);
                        across.Add(Across(pieces, i, at, new Spot((from.Y - to.Y) / size, (to.X - from.X) / size)));
                    }
                    gone += size;
                }
                if (edge.Count < Places) return;
                var width = across.OrderBy(one => one).ElementAt(Places / 2);
                if (!(width < _thick) || across.Count(one => Math.Abs(one - width) <= Math.Max(0.4 * width, 1e-6)) < 0.75 * Places) return;
                if (width < Nothing && !which.All(one => IsPlain(path.Contours()[one].Spots))) return;
                found.Add(new Hair { Path = path, At = which[0], IsBetween = which.Length > 1, Width = width, Edge = edge.ToArray() });
            }
        }

        /// <summary>Whether it goes from one place to another and back, or is a box: its sides across from each other are the same.</summary>
        private static bool IsPlain(Spot[] spots)
        {
            if (spots.Length <= 3) return true;
            double x = spots[0].X - spots[1].X + spots[2].X - spots[3].X, y = spots[0].Y - spots[1].Y + spots[2].Y - spots[3].Y;
            return spots.Length <= 5 && Math.Abs(x) + Math.Abs(y) < 1e-3 && (spots.Length == 4 || spots[4].To(spots[0]) < 1e-3);
        }

        /// <summary>Whether that much with an edge that long may be as thin.</summary>
        private bool IsThin(double area, double length)
        {
            return 2 * area < 1.2 * _thick * length;
        }

        /// <summary>How far it is from a place on one piece of an edge to the nearest other one straight across, whichever way.</summary>
        private double Across(List<(Spot from, Spot to)> pieces, int own, Spot at, Spot way)
        {
            var nearest = double.MaxValue;
            for (var i = 0; i < pieces.Count; i++)
            {
                _looking.GoOn();
                if (i == own) continue;
                var (from, to) = pieces[i];
                // Where the piece crosses the way across: how far aside of it both its ends are.
                double one = (from.X - at.X) * way.Y - (from.Y - at.Y) * way.X, other = (to.X - at.X) * way.Y - (to.Y - at.Y) * way.X;
                if (one > 0 == other > 0) continue;
                var part = one / (one - other);
                var far = Math.Abs((from.X + (to.X - from.X) * part - at.X) * way.X + (from.Y + (to.Y - from.Y) * part - at.Y) * way.Y);
                nearest = Math.Min(nearest, far);
            }
            return nearest;
        }
    }
}
