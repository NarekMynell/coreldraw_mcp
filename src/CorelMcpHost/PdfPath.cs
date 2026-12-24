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

    /// <summary>
    /// An outline on the page: the box round each of its contours, its bends by where they really go, and the contours in
    /// straight pieces for whoever needs them.
    /// </summary>
    internal sealed class PdfPath
    {
        /// <summary>How far, in points, a straight piece may lie from the bend it is a part of; and the most pieces of one.</summary>
        private const double Off = 0.05;
        private const int MostPieces = 500;

        /// <summary>A gap this small between two pieces of a line isn't seen, points.</summary>
        private const double Crack = 0.01;

        /// <summary>What a spot of it is: where a contour begins, where a line or a bend ends, a bend's handle.</summary>
        private const byte Begins = 0, Ends = 1, Handle = 2;

        public readonly List<Box> Boxes = new List<Box>();

        /// <summary>Whether each of its contours was closed: a line round one has a corner where it began, not two ends.</summary>
        private readonly List<bool> _closed = new List<bool>();
        private readonly Looking _looking;
        private readonly List<Spot> _spots = new List<Spot>();
        private readonly List<byte> _kinds = new List<byte>();
        private List<Spot[]> _contours;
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
            Boxes.Add(_box);
            _closed.Add(closed);
            _any = false;
        }

        private void Start()
        {
            if (_any) return;
            _any = true;
            Put(Here, Begins);
            _box = new Box { X0 = Here.X, Y0 = Here.Y, X1 = Here.X, Y1 = Here.Y };
        }

        private void Put(Spot at, byte kind)
        {
            _looking.Put(_spots, at, 16);
            _kinds.Add(kind);
        }

        private void Take(Spot at)
        {
            _box.X0 = Math.Min(_box.X0, at.X);
            _box.Y0 = Math.Min(_box.Y0, at.Y);
            _box.X1 = Math.Max(_box.X1, at.X);
            _box.Y1 = Math.Max(_box.Y1, at.Y);
        }

        /// <summary>Its contours in straight pieces, each as its corners one after another.</summary>
        public List<Spot[]> Contours()
        {
            if (_contours != null) return _contours;
            var contours = new List<Spot[]>();
            var contour = new List<Spot>();
            for (var i = 0; i < _spots.Count; i++)
            {
                _looking.GoOn();
                if (_kinds[i] == Begins) End();
                if (_kinds[i] != Handle)
                {
                    _looking.Put(contour, _spots[i], 16);
                    continue;
                }
                foreach (var spot in Pieces(i)) _looking.Put(contour, spot, 16);
                i++; // past the other handle: its end comes next
            }
            End();
            return _contours = contours;

            void End()
            {
                if (contour.Count == 0) return;
                _looking.Room(16L * contour.Count);
                contours.Add(contour.ToArray());
                contour.Clear();
            }
        }

        /// <summary>Where the straight pieces of a bend meet, by the place of its first handle.</summary>
        private IEnumerable<Spot> Pieces(int handle)
        {
            Spot from = _spots[handle - 1], one = _spots[handle], two = _spots[handle + 1], to = _spots[handle + 2];
            var bent = Math.Max(Bent(from, one, two), Bent(one, two, to));
            var pieces = Math.Max(1, Math.Min(MostPieces, (int)Math.Ceiling(Math.Sqrt(0.75 * bent / Off))));
            _looking.GoOn(pieces);
            return Enumerable.Range(1, pieces - 1).Select(n => On(from, one, two, to, (double)n / pieces));
        }

        /// <summary>One straight piece of a line: where it begins, which way it goes, and whether the line has a corner there.</summary>
        private struct Leg
        {
            public Spot At, Way;
            public bool IsCorner;
        }

        /// <summary>
        /// The pieces of each contour, and where it ends. A bend begins and ends the way its handles say, which its first and its
        /// last piece don't quite: a piece without a length stands for that.
        /// </summary>
        private IEnumerable<(List<Leg> legs, Spot end)> Lines()
        {
            for (var i = 0; i < _spots.Count;)
            {
                var legs = new List<Leg>();
                var here = _spots[i++];
                void Go(Spot to, bool isCorner)
                {
                    if (to.Equals(here)) return;
                    Put(new Leg { At = here, Way = Way(here, to), IsCorner = isCorner });
                    here = to;
                }
                void Put(Leg leg) => _looking.Put(legs, leg, 40);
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
                    Put(new Leg { At = here, Way = Way(here, bend.First(spot => !spot.Equals(bend[0]))), IsCorner = true });
                    foreach (var spot in Pieces(i)) Go(spot, false);
                    Go(bend[3], false);
                    Put(new Leg { At = here, Way = Way(bend.Last(spot => !spot.Equals(bend[3])), bend[3]) });
                    i += 2;
                }
                yield return (legs, here);
            }
        }

        /// <summary>
        /// What that pen leaves along it: a strip for each straight piece, and what the pen adds where it has a corner and at its
        /// ends. All run the same way round. The box round each contour's is added to <paramref name="boxes"/>.
        /// </summary>
        public List<Spot[]> Strips(PdfPen pen, List<Box> boxes = null)
        {
            var strips = new List<Spot[]>();
            var half = pen.Width / 2;
            // A round in so many pieces is as good as a bend.
            var piece = 2 * Math.PI / Math.Max(8, Math.Min(90, Math.Ceiling(Math.PI / Math.Sqrt(2 * Off / half))));
            void Lay(params Spot[] strip)
            {
                _looking.GoOn(strip.Length);
                _looking.Put(strips, strip, 8);
            }
            var which = 0;
            foreach (var (legs, end) in Lines())
            {
                var before = strips.Count;
                var ring = _closed[which++];
                if (legs.Count == 0)
                {
                    if (pen.Cap != 1) continue;
                    Lay(Arc(end, new Spot(half, 0), 2 * Math.PI, piece)); // a dot
                }
                for (var i = 0; i < legs.Count; i++)
                {
                    Spot a = legs[i].At, b = i + 1 < legs.Count ? legs[i + 1].At : end, way = legs[i].Way;
                    if (i > 0 || ring) Turn(a, legs[(i + legs.Count - 1) % legs.Count].Way, way, legs[i].IsCorner ? pen.Join : 1);
                    if (!a.Equals(b)) Strip(a, b, way);
                }
                if (!ring && legs.Count > 0)
                {
                    End(legs[0].At, new Spot(-legs[0].Way.X, -legs[0].Way.Y));
                    End(end, legs[legs.Count - 1].Way);
                }
                if (boxes != null) boxes.Add(Box.Of(strips.GetRange(before, strips.Count - before).SelectMany(strip => strip)));
            }
            return strips;

            void Strip(Spot a, Spot b, Spot way)
            {
                double nx = -way.Y * half, ny = way.X * half;
                Lay(new Spot(a.X + nx, a.Y + ny), new Spot(b.X + nx, b.Y + ny), new Spot(b.X - nx, b.Y - ny), new Spot(a.X - nx, a.Y - ny));
            }

            // What is added where it ends going that way.
            void End(Spot at, Spot way)
            {
                if (pen.Cap == 1) Lay(Arc(at, new Spot(-way.Y * half, way.X * half), Math.PI, piece));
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
                if (join == 1) Lay(Arc(at, from, Math.Atan2(Math.Abs(aside), along), piece));
                else if (join == 0 && 2 <= pen.Limit * pen.Limit * (1 + along))
                    Lay(at, a, new Spot(at.X + (from.X + to.X) / (1 + along), at.Y + (from.Y + to.Y) / (1 + along)), b);
                else Lay(at, a, b);
            }
        }

        /// <summary>What lies between a spot and those round it with the clock, the first of them that far from it, on to so far round.</summary>
        private static Spot[] Arc(Spot at, Spot first, double round, double piece)
        {
            var pieces = (int)Math.Max(1, Math.Ceiling(round / piece - 1e-6));
            return Enumerable.Range(0, pieces + 1).Select(n => n * round / pieces).Select(angle => new Spot(
                at.X + first.X * Math.Cos(angle) + first.Y * Math.Sin(angle), at.Y + first.Y * Math.Cos(angle) - first.X * Math.Sin(angle)))
                .Concat(new[] { at }).ToArray();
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

        /// <summary>For whoever looks along the page's sides: what it lets through there, each side found once.</summary>
        public readonly List<(double from, double to)>[][] Known = new List<(double from, double to)>[4][];

        public PdfClip(PdfClip outer, PdfPath path, bool odd)
        {
            Outer = outer;
            Path = path;
            Odd = odd;
        }
    }
}
