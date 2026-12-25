using System;
using System.Collections.Generic;
using System.Linq;

namespace CorelMcp.Host
{
    /// <summary>From a place in a drawing to the page's points.</summary>
    internal struct Turn
    {
        public double A, B, C, D, E, F;

        public static readonly Turn None = new Turn { A = 1, D = 1 };

        public static Turn Of(double[] n)
        {
            return n == null || n.Length < 6 ? None : new Turn { A = n[0], B = n[1], C = n[2], D = n[3], E = n[4], F = n[5] };
        }

        /// <summary>This one first, then the other.</summary>
        public Turn Then(Turn o)
        {
            return new Turn
            {
                A = A * o.A + B * o.C, B = A * o.B + B * o.D, C = C * o.A + D * o.C, D = C * o.B + D * o.D,
                E = E * o.A + F * o.C + o.E, F = E * o.B + F * o.D + o.F
            };
        }

        public Spot On(double x, double y)
        {
            return new Spot(x * A + y * C + E, x * B + y * D + F);
        }

        /// <summary>From the page back to the drawing; null when nothing of it is left on the page.</summary>
        public Spot? Back(Spot at)
        {
            var size = A * D - B * C;
            double x = at.X - E, y = at.Y - F;
            return size == 0 ? (Spot?)null : new Spot((x * D - y * C) / size, (y * A - x * B) / size);
        }

        /// <summary>How much larger it makes things, one way with the other.</summary>
        public double Scale => Math.Sqrt(Math.Abs(A * D - B * C));

        /// <summary>The corners of a box, one after another.</summary>
        public Spot[] Corners(Box box)
        {
            return new[] { On(box.X0, box.Y0), On(box.X1, box.Y0), On(box.X1, box.Y1), On(box.X0, box.Y1) };
        }

        public Box On(Box box)
        {
            return Box.Of(Corners(box));
        }
    }

    /// <summary>What a line is drawn with.</summary>
    internal struct PdfPen
    {
        public double Width;

        /// <summary>What it adds at a line's open ends: 1 a round, 2 half its width.</summary>
        public int Cap;

        /// <summary>
        /// What fills the corner where a line turns: 0 a tip, unless that is longer than so many times the width; 1 a round; 2 no
        /// more than a straight edge.
        /// </summary>
        public int Join;
        public double Limit;
    }

    /// <summary>A contour in straight pieces.</summary>
    internal sealed class PdfContour
    {
        /// <summary>Where each piece ends; the first of them begins where the last one ends.</summary>
        public readonly Spot[] Spots;

        /// <summary>Of each piece whether it is a part of a bend; null: none is. There may be more of these than pieces.</summary>
        public readonly bool[] Bent;

        public PdfContour(Spot[] spots, bool[] bent = null)
        {
            Spots = spots;
            Bent = bent;
        }
    }

    /// <summary>
    /// An outline on the page: the box round each of its contours, its bends by where they really go, and the contours in
    /// straight pieces for whoever needs them.
    /// </summary>
    internal sealed class PdfPath
    {
        /// <summary>How far, in points, a straight piece may lie from the bend it is a part of; and the most pieces of one.</summary>
        private const double Off = 0.05;
        private const int MostPieces = 500;

        /// <summary>
        /// Many programs write a bend as drawn lines. One of these is a part of a bend when it turns the same way at both its
        /// ends, by a hair at least and 30 degrees at most (as sines), when those beside it are as long but for so many times,
        /// and when it lies as near to a true bend as a tenth of a mm, in points.
        /// </summary>
        private const double Straight = 0.0003, Corner = 0.5, AsLong = 3, Near = 0.28;

        /// <summary>A gap this small between two pieces of a line isn't seen, points.</summary>
        private const double Crack = 0.01;

        /// <summary>What a spot of it is: where a contour begins, where a line or a bend ends, a bend's handle.</summary>
        private const byte Begins = 0, Ends = 1, Handle = 2;

        public readonly List<Box> Boxes = new List<Box>();

        /// <summary>How much lies in each contour, less than nothing when it goes round with the clock, and about how long it is.</summary>
        public readonly List<(double area, double length)> Sizes = new List<(double area, double length)>();

        /// <summary>Whether each of its contours was closed: a line round one has a corner where it began, not two ends.</summary>
        private readonly List<bool> _closed = new List<bool>();

        private double _area, _length;
        private readonly Looking _looking;
        private readonly List<Spot> _spots = new List<Spot>();
        private readonly List<byte> _kinds = new List<byte>();
        private List<PdfContour> _contours;
        private Box _box;
        private bool _any;
        private Spot _first;

        public PdfPath(Looking looking)
        {
            _looking = looking;
        }

        public Spot Here { get; private set; }

        public Box Whole => Boxes.Count == 0 ? new Box { X0 = 1, X1 = -1 } : new Box
        {
            X0 = Boxes.Min(box => box.X0), Y0 = Boxes.Min(box => box.Y0),
            X1 = Boxes.Max(box => box.X1), Y1 = Boxes.Max(box => box.Y1)
        };

        /// <summary>Whether it is no more than a rectangle that lies straight: its box says all of it.</summary>
        public bool IsBox
        {
            get
            {
                var count = _spots.Count;
                if (Boxes.Count != 1 || count < 4 || count > 5 || _kinds.Contains(Handle)) return false;
                double hair = 1e-6 * (1 + Boxes[0].Width + Boxes[0].Height);
                bool Near(double one, double other) => Math.Abs(one - other) <= hair;
                if (count == 5 && !(Near(_spots[4].X, _spots[0].X) && Near(_spots[4].Y, _spots[0].Y))) return false;
                for (var i = 0; i < 4; i++)
                {
                    Spot a = _spots[i], b = _spots[(i + 1) % 4], c = _spots[(i + 2) % 4];
                    if (!(Near(a.X, b.X) && Near(b.Y, c.Y) || Near(a.Y, b.Y) && Near(b.X, c.X))) return false;
                }
                return true;
            }
        }

        public void Begin(Spot at)
        {
            End();
            _first = Here = at;
        }

        public void To(Spot at)
        {
            Start();
            Put(at, Ends);
            Take(at);
            Size(Here, at);
            Here = at;
        }

        public void Bend(Spot one, Spot two, Spot at)
        {
            var from = Here;
            Start();
            Put(one, Handle);
            Put(two, Handle);
            Put(at, Ends);
            Take(at);
            Size(from, at);
            double x1 = one.X - from.X, y1 = one.Y - from.Y, x2 = two.X - from.X, y2 = two.Y - from.Y, x3 = at.X - from.X, y3 = at.Y - from.Y;
            _area += 0.15 * (x1 * (y2 + y3) - x2 * (y1 - 2 * y3) - x3 * (y1 + 2 * y2));
            _length += (from.To(one) + one.To(two) + two.To(at) - from.To(at)) / 2;
            Here = at;
            if (_box.Has(one) && _box.Has(two)) return;
            foreach (var t in Turns(from.X, one.X, two.X, at.X).Concat(Turns(from.Y, one.Y, two.Y, at.Y)))
                Take(On(from, one, two, at, t));
        }

        /// <summary>One contour with those corners.</summary>
        public void Add(params Spot[] corners)
        {
            Begin(corners[0]);
            foreach (var corner in corners.Skip(1)) To(corner);
            Close();
        }

        /// <summary>Back to where the contour began; what is drawn on is another one that begins there.</summary>
        public void Close()
        {
            if (_any && !Here.Equals(_first)) To(_first);
            End(true);
            Here = _first;
        }

        /// <summary>That contour is whole; one of a single place is none.</summary>
        public void End(bool closed = false)
        {
            if (!_any) return;
            if (!closed) Size(Here, _first);
            Boxes.Add(_box);
            _closed.Add(closed);
            Sizes.Add((_area, _length));
            _any = false;
        }

        private void Start()
        {
            if (_any) return;
            _any = true;
            (_area, _length) = (0, 0);
            Put(Here, Begins);
            _box = new Box { X0 = Here.X, Y0 = Here.Y, X1 = Here.X, Y1 = Here.Y };
        }

        private void Put(Spot at, byte kind)
        {
            _looking.Put(_spots, at, 16);
            _kinds.Add(kind);
        }

        private void Size(Spot from, Spot to)
        {
            _area += (from.X * to.Y - to.X * from.Y) / 2;
            _length += from.To(to);
        }

        private void Take(Spot at)
        {
            _box.X0 = Math.Min(_box.X0, at.X);
            _box.Y0 = Math.Min(_box.Y0, at.Y);
            _box.X1 = Math.Max(_box.X1, at.X);
            _box.Y1 = Math.Max(_box.Y1, at.Y);
        }

        /// <summary>Those of its contours that come back to where they began, in straight pieces.</summary>
        public List<PdfContour> Rings()
        {
            return Contours().Where((one, i) => _closed[i] || one.Spots[0].To(one.Spots[one.Spots.Length - 1]) <= Off).ToList();
        }

        /// <summary>Its contours in straight pieces, each as its corners one after another.</summary>
        public List<PdfContour> Contours()
        {
            if (_contours != null) return _contours;
            var contours = new List<PdfContour>();
            var legs = new List<Leg>();
            for (var i = 0; i < _spots.Count; i++)
            {
                _looking.GoOn();
                if (_kinds[i] == Begins) End();
                var isBent = false;
                if (_kinds[i] == Handle)
                {
                    foreach (var spot in Pieces(i))
                    {
                        Go(spot, true);
                        isBent = true;
                    }
                    i += 2; // past both handles, to its end
                }
                Go(_spots[i], isBent);
            }
            End();
            return _contours = contours;

            void Go(Spot to, bool isBent)
            {
                var from = legs.Count == 0 ? to : legs[legs.Count - 1].End;
                _looking.Put(legs, new Leg(from, to) { IsBent = isBent }, LegSize);
            }

            void End()
            {
                if (legs.Count == 0) return;
                legs[0] = new Leg(legs[legs.Count - 1].End, legs[0].End);
                Round(legs, true);
                _looking.Room(17L * legs.Count);
                contours.Add(new PdfContour(legs.Select(leg => leg.End).ToArray(), legs.Any(leg => leg.IsBent) ? legs.Select(leg => leg.IsBent).ToArray() : null));
                legs.Clear();
            }
        }

        /// <summary>Finds of the drawn lines among those pieces the parts of a bend; in a ring the first comes after the last.</summary>
        private void Round(List<Leg> legs, bool ring)
        {
            for (var i = 0; i < legs.Count; i++)
            {
                _looking.GoOn();
                var leg = legs[i];
                if (leg.IsBent || !(leg.Size > 0) || !(Beside(i, -1) is Leg before) || !(Beside(i, 1) is Leg after)) continue;
                if (Math.Max(before.Size, after.Size) > AsLong * leg.Size || leg.Size > AsLong * Math.Min(before.Size, after.Size)) continue;
                double one = Turned(before.Way, leg.Way), other = Turned(leg.Way, after.Way), most = Math.Max(Math.Abs(one), Math.Abs(other));
                if (!(one * other > 0) || Math.Min(Math.Abs(one), Math.Abs(other)) < Straight || most > Corner || leg.Size * most / 8 > Near) continue;
                leg.IsBent = true;
                legs[i] = leg;
            }

            // The nearest that has a length, that way.
            Leg? Beside(int i, int step)
            {
                for (var j = i + step; ring || j >= 0 && j < legs.Count; j += step)
                {
                    j = (j + legs.Count) % legs.Count;
                    if (j == i) break;
                    _looking.GoOn();
                    if (legs[j].Size > 0) return legs[j];
                }
                return null;
            }

            // By how much it turns, as a sine; back: by more than any bend.
            double Turned(Spot way, Spot next) => way.X * next.X + way.Y * next.Y > 0 ? way.X * next.Y - way.Y * next.X : 1;
        }

        /// <summary>Where the straight pieces of a bend meet, by the place of its first handle; none: it is as good as a straight line.</summary>
        private IEnumerable<Spot> Pieces(int handle)
        {
            Spot from = _spots[handle - 1], one = _spots[handle], two = _spots[handle + 1], to = _spots[handle + 2];
            if (IsOn(from, to, one) && IsOn(from, to, two)) return new Spot[0];
            var bent = Math.Max(Bent(from, one, two), Bent(one, two, to));
            var pieces = Math.Max(1, Math.Min(MostPieces, (int)Math.Ceiling(Math.Sqrt(0.75 * bent / Off))));
            _looking.GoOn(pieces);
            return Enumerable.Range(1, pieces - 1).Select(n => On(from, one, two, to, (double)n / pieces));
        }

        /// <summary>
        /// One straight piece of a line: where it begins and ends, which way it goes and how far, whether the line has a corner
        /// where it begins, and whether it is a part of a bend.
        /// </summary>
        private struct Leg
        {
            public readonly Spot At, End, Way;
            public readonly double Size;
            public bool IsCorner, IsBent;

            public Leg(Spot from, Spot to)
            {
                (At, End, Way, Size) = (from, to, PdfPath.Way(from, to), from.To(to));
            }

            /// <summary>One without a length, that only says which way it goes there.</summary>
            public Leg(Spot at, Spot from, Spot to)
            {
                (At, End, Way, Size) = (at, at, PdfPath.Way(from, to), 0);
            }
        }

        /// <summary>Whether a handle lies on the way from one end to the other: with both there the bend is none, wherever on it they are.</summary>
        private static bool IsOn(Spot from, Spot to, Spot handle)
        {
            double x = to.X - from.X, y = to.Y - from.Y, far = from.To(to);
            double along = (handle.X - from.X) * x + (handle.Y - from.Y) * y, aside = (handle.X - from.X) * y - (handle.Y - from.Y) * x;
            return far > 0 && Math.Abs(aside) <= Off * far && along >= -Off * far && along <= (far + Off) * far;
        }

        private const int LegSize = 64;

        /// <summary>
        /// The pieces of each contour, and where it ends. A bend begins and ends the way its handles say, which its first and its
        /// last piece don't quite: a piece without a length stands for that.
        /// </summary>
        private IEnumerable<(List<Leg> legs, Spot end, bool ring)> Lines()
        {
            var which = 0;
            for (var i = 0; i < _spots.Count;)
            {
                var legs = new List<Leg>();
                var here = _spots[i++];
                void Go(Spot to, bool isCorner, bool isBent = false)
                {
                    if (to.Equals(here)) return;
                    Put(new Leg(here, to) { IsCorner = isCorner, IsBent = isBent });
                    here = to;
                }
                void Put(Leg leg) => _looking.Put(legs, leg, LegSize);
                for (; i < _spots.Count && _kinds[i] != Begins; i++)
                {
                    _looking.GoOn();
                    if (_kinds[i] == Ends)
                    {
                        Go(_spots[i], true);
                        continue;
                    }
                    Spot[] bend = { here, _spots[i], _spots[i + 1], _spots[i + 2] };
                    if (bend.All(spot => spot.Equals(here)))
                    {
                        i += 2;
                        continue;
                    }
                    Put(new Leg(here, here, bend.First(spot => !spot.Equals(bend[0]))) { IsCorner = true });
                    var isBent = false;
                    foreach (var spot in Pieces(i))
                    {
                        Go(spot, false, true);
                        isBent = true;
                    }
                    Go(bend[3], false, isBent);
                    Put(new Leg(here, bend.Last(spot => !spot.Equals(bend[3])), bend[3]));
                    i += 2;
                }
                var ring = _closed[which++];
                Round(legs, ring);
                yield return (legs, here, ring);
            }
        }

        /// <summary>
        /// Of the four pieces round a strip along a bend the long ones are parts of it; round an arc all but the two that go to
        /// its middle.
        /// </summary>
        private static readonly bool[] LongOnes = { false, true, false, true }, RoundOnes = Enumerable.Range(0, 100).Select(i => i > 1).ToArray();

        /// <summary>
        /// What that pen leaves along it: a strip for each straight piece, and what the pen adds where it has a corner and at its
        /// ends. All run the same way round. The box round each contour's is added to <paramref name="boxes"/>.
        /// </summary>
        public List<PdfContour> Strips(PdfPen pen, List<Box> boxes = null)
        {
            var strips = new List<PdfContour>();
            var half = pen.Width / 2;
            // A round in so many pieces is as good as a bend.
            var piece = 2 * Math.PI / Math.Max(8, Math.Min(90, Math.Ceiling(Math.PI / Math.Sqrt(2 * Off / half))));
            void Lay(bool[] bent, params Spot[] strip)
            {
                _looking.GoOn(strip.Length);
                _looking.Put(strips, new PdfContour(strip, bent), 32);
            }
            foreach (var (legs, end, ring) in Lines())
            {
                var before = strips.Count;
                if (legs.Count == 0)
                {
                    if (pen.Cap != 1) continue;
                    Lay(RoundOnes, Arc(end, new Spot(half, 0), 2 * Math.PI, piece)); // a dot
                }
                for (var i = 0; i < legs.Count; i++)
                {
                    var leg = legs[i];
                    if (i > 0 || ring) Turn(leg.At, legs[(i + legs.Count - 1) % legs.Count].Way, leg.Way, leg.IsCorner ? pen.Join : 1);
                    if (leg.Size > 0) Strip(leg.At, leg.End, leg.Way, leg.IsBent ? LongOnes : null);
                }
                if (!ring && legs.Count > 0)
                {
                    End(legs[0].At, new Spot(-legs[0].Way.X, -legs[0].Way.Y));
                    End(end, legs[legs.Count - 1].Way);
                }
                if (boxes != null) boxes.Add(Box.Of(strips.GetRange(before, strips.Count - before).SelectMany(strip => strip.Spots)));
            }
            return strips;

            void Strip(Spot a, Spot b, Spot way, bool[] bent = null)
            {
                double nx = -way.Y * half, ny = way.X * half;
                Lay(bent, new Spot(a.X + nx, a.Y + ny), new Spot(b.X + nx, b.Y + ny), new Spot(b.X - nx, b.Y - ny), new Spot(a.X - nx, a.Y - ny));
            }

            // What is added where it ends going that way.
            void End(Spot at, Spot way)
            {
                if (pen.Cap == 1) Lay(RoundOnes, Arc(at, new Spot(-way.Y * half, way.X * half), Math.PI, piece));
                if (pen.Cap == 2) Strip(at, new Spot(at.X + way.X * half, at.Y + way.Y * half), way);
            }

            // Where it turns a gap stays between two strips on the outer side.
            void Turn(Spot at, Spot one, Spot next, int join)
            {
                double along = one.X * next.X + one.Y * next.Y, aside = one.X * next.Y - one.Y * next.X;
                if ((along > 0 ? half * Math.Abs(aside) : pen.Width) <= Crack) return;
                // To the outer side of both strips, and what lies between: the tip is where their edges meet.
                var out_ = aside > 0 ? half : -half;
                Spot from = new Spot(one.Y * out_, -one.X * out_), to = new Spot(next.Y * out_, -next.X * out_);
                if (aside > 0) (from, to) = (to, from);
                Spot a = new Spot(at.X + from.X, at.Y + from.Y), b = new Spot(at.X + to.X, at.Y + to.Y);
                if (join == 1) Lay(RoundOnes, Arc(at, from, Math.Atan2(Math.Abs(aside), along), piece));
                else if (join == 0 && 2 <= pen.Limit * pen.Limit * (1 + along))
                    Lay(null, at, a, new Spot(at.X + (from.X + to.X) / (1 + along), at.Y + (from.Y + to.Y) / (1 + along)), b);
                else Lay(null, at, a, b);
            }
        }

        /// <summary>A spot, and those round it with the clock, the first of them that far from it, on to so far round.</summary>
        private static Spot[] Arc(Spot at, Spot first, double round, double piece)
        {
            var pieces = (int)Math.Max(1, Math.Ceiling(round / piece - 1e-6));
            return new[] { at }.Concat(Enumerable.Range(0, pieces + 1).Select(n => n * round / pieces).Select(angle => new Spot(
                at.X + first.X * Math.Cos(angle) + first.Y * Math.Sin(angle), at.Y + first.Y * Math.Cos(angle) - first.X * Math.Sin(angle))))
                .ToArray();
        }

        /// <summary>Which way it is from one spot to the other, as long as one.</summary>
        private static Spot Way(Spot from, Spot to)
        {
            var size = from.To(to);
            return new Spot((to.X - from.X) / size, (to.Y - from.Y) / size);
        }

        /// <summary>How far the middle of three spots is from lying evenly between the others.</summary>
        private static double Bent(Spot a, Spot b, Spot c)
        {
            double x = a.X - 2 * b.X + c.X, y = a.Y - 2 * b.Y + c.Y;
            return Math.Sqrt(x * x + y * y);
        }

        private static Spot On(Spot a, Spot b, Spot c, Spot d, double t)
        {
            return new Spot(On(a.X, b.X, c.X, d.X, t), On(a.Y, b.Y, c.Y, d.Y, t));
        }

        private static double On(double a, double b, double c, double d, double t)
        {
            var s = 1 - t;
            return s * s * s * a + 3 * s * s * t * b + 3 * s * t * t * c + t * t * t * d;
        }

        /// <summary>Where along a bend it turns back in one direction.</summary>
        private static IEnumerable<double> Turns(double a, double b, double c, double d)
        {
            double p = d - a + 3 * (b - c), q = 2 * (a - 2 * b + c), r = b - a;
            if (Math.Abs(p) < 1e-12) return new[] { -r / q }.Where(t => t > 0 && t < 1);
            var root = Math.Sqrt(q * q - 4 * p * r);
            return new[] { (-q + root) / (2 * p), (-q - root) / (2 * p) }.Where(t => t > 0 && t < 1);
        }
    }

    /// <summary>An outline that lets through only what lies in it, and in the one it was set in.</summary>
    internal sealed class PdfClip
    {
        public readonly PdfClip Outer;
        public readonly PdfPath Path;

        /// <summary>What lies in two of its contours is out of it.</summary>
        public readonly bool Odd;

        /// <summary>For whoever looks along the page's sides, or other lines: what it lets through there.</summary>
        public readonly PdfLets Known = new PdfLets();

        public PdfClip(PdfClip outer, PdfPath path, bool odd)
        {
            Outer = outer;
            Path = path;
            Odd = odd;
        }
    }

    /// <summary>What a clip or a mask lets through beside each side that is looked along, by its number, once that is found.</summary>
    internal sealed class PdfLets
    {
        /// <summary>The page's own sides; and any others.</summary>
        private readonly PdfLet[] _sides = new PdfLet[4];
        private Dictionary<int, PdfLet> _others;

        public PdfLet this[int number]
        {
            get => number < _sides.Length ? _sides[number] : _others != null && _others.TryGetValue(number, out var let) ? let : null;
            set
            {
                if (number < _sides.Length) _sides[number] = value;
                else (_others = _others ?? new Dictionary<int, PdfLet>())[number] = value;
            }
        }
    }

    /// <summary>What a clip, and all it is in, lets through along the lines beside a side of the page; or a mask.</summary>
    internal sealed class PdfLet
    {
        /// <summary>The stretches of each line; and where the clip's own bends pass between that and the next one.</summary>
        public List<(double from, double to)>[] On, Bends;

        /// <summary>Of a mask: how much it lets through all along each line; and how far past the cut its contours end, all that end here.</summary>
        public List<PdfSpan>[] Through;
        public SortedSet<double> Ends;

        /// <summary>From where to where on each line there is anything that is seen through it; null: nowhere yet.</summary>
        private (double from, double to)[] _shown;

        /// <summary>Nothing: from beyond its end to before its beginning.</summary>
        public static readonly (double from, double to) None = (double.MaxValue, double.MinValue);

        /// <summary>Something more is seen through it. Returns whether nothing was, or not so far.</summary>
        public bool Show((double from, double to)[] shown)
        {
            _shown = _shown ?? shown.Select(_ => None).ToArray();
            var isMore = false;
            for (var line = 0; line < shown.Length; line++)
            {
                if (shown[line].from >= _shown[line].from && shown[line].to <= _shown[line].to) continue;
                _shown[line] = Both(_shown[line], shown[line]);
                isMore = true;
            }
            return isMore;
        }

        private static (double from, double to) Both((double from, double to) one, (double from, double to) other)
        {
            return (Math.Min(one.from, other.from), Math.Max(one.to, other.to));
        }

        /// <summary>Where a bend of it passes between a line and the next, and there is something to be cut off.</summary>
        public IEnumerable<(double from, double to)> Passing(int line)
        {
            var (from, to) = _shown == null ? None : Both(_shown[line], _shown[line + 1]);
            return Bends[line].Where(one => one.to > from && one.from < to).Select(one => (Math.Max(one.from, from), Math.Min(one.to, to)));
        }
    }
}
