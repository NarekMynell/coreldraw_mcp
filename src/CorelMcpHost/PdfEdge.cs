using System;
using System.Collections.Generic;
using System.Linq;

namespace CorelMcp.Host
{
    /// <summary>What a print shop calls about along a side of a page.</summary>
    internal enum PdfTrouble
    {
        /// <summary>What is printed reaches an edge that has no bleed.</summary>
        Bare,

        /// <summary>It ends at the cut line, and paper follows.</summary>
        Ends,

        /// <summary>What lies past the cut line isn't what lies inside it; perhaps it isn't.</summary>
        Changes, MayChange,

        /// <summary>Something thin lies along the cut line.</summary>
        Line,

        /// <summary>It goes on past the cut line, and ends before the bleed does.</summary>
        Stops
    }

    /// <summary>One place of it, mm along the side from the left or the bottom, and how far past the cut line that is.</summary>
    internal sealed class PdfPlace
    {
        public PdfTrouble Kind;
        public double From, To;

        /// <summary>Where it is least and where it is most; below nothing: before the cut line.</summary>
        public double Past, Most;

        /// <summary>How much of it, from end to end, is really so; and how far past the cut line that was last.</summary>
        internal double Real, Last;
    }

    /// <summary>
    /// A side of a page: what is seen along lines beside its cut, from half a mm inside it to the bleed's edge, whatever lies
    /// over what. A cut is never quite where it should be, so what is seen inside should go on past it. What runs aslant goes
    /// on a little aside from one line to the next; what ends along the cut doesn't go on at all.
    /// </summary>
    internal sealed class PdfEdge
    {
        public static readonly string[] Sides = { "left", "right", "bottom", "top" };

        /// <summary>The lines by the cut, mm past it, closer together than the thinnest line is thick.</summary>
        private static readonly double[] Near = Enumerable.Range(-10, 21).Select(step => step / 20.0).ToArray();

        /// <summary>Farther out one so often, but not more than so many; what is this near the bleed's edge is at it, mm.</summary>
        private const double Step = 0.25, AtEdge = 0.2;
        private const int MostSteps = 40;

        /// <summary>
        /// From one line to the next an edge may shift by so many times what is between them: 3 degrees beside the cut, 10
        /// farther out. One that shifts more runs along it.
        /// </summary>
        private const double Aslant = 19, AslantFar = 5.7;

        /// <summary>
        /// From this length on a place is told, and two with less between them are one, mm; what is no longer than a crack
        /// between two things that touch isn't seen.
        /// </summary>
        private const double Long = 1, Between = 2, Crack = 0.01;

        /// <summary>
        /// What is in a picture may end anywhere. Only where it does so for long, nearly without a gap and as far from the cut
        /// all the way, as the ground of a page that was made one picture does, is that told; it is looked for so often, mm.
        /// </summary>
        private const double LongInPicture = 10, Whole = 0.9, Even = 0.3, Often = 0.5;

        /// <summary>
        /// How dark a ground is at least that is missed, of 1, and white at most. One that is less than so much as dark where it
        /// ends as a bit before that fades away.
        /// </summary>
        private const double Ground = 0.05, White = 0.02, Fades = 0.7;

        /// <summary>
        /// A line in an ink of its own is for a plotter or a die, not for the press, unless it is thicker than a mm, which a file
        /// may have a hair more of.
        /// </summary>
        private const double Guide = 1.01;

        /// <summary>What was laid on a line is gone through when there is so much of it, and only what is seen is kept.</summary>
        private const int MostLaid = 20000;

        private struct Span
        {
            public double From, To;
            public PdfLook Look;
            public PdfGroup Group;
        }

        private readonly int _number;
        private readonly double _long, _bleed, _mm;
        private readonly Looking _looking;

        /// <summary>Where on the page all the lines lie.</summary>
        private readonly Box _here;

        /// <summary>From the page's points to mm along the side and past the cut line.</summary>
        private readonly Turn _to;

        /// <summary>The lines, how many of them are by the cut, and what is laid on each, in the order it is painted.</summary>
        private readonly double[] _depths;
        private readonly int _near;
        private readonly List<Span>[] _laid;
        private readonly int[] _most;

        /// <summary>How far past the cut the contours end, all that end here.</summary>
        private readonly SortedSet<double> _ends = new SortedSet<double>();

        /// <summary>Where a picture turns white by the cut, how far past it, and what the picture looks like by itself.</summary>
        private readonly List<(double from, double to, double past, PdfLook look)> _faded = new List<(double, double, double, PdfLook)>();
        private int _marks;

        public PdfEdge(int number, PdfPage page, Looking looking)
        {
            _number = number;
            _looking = looking;
            _mm = page.Mm;
            Box trim = page.Trim, bleed = page.Bleed;
            var upright = number < 2;
            _long = (upright ? trim.Height : trim.Width) * _mm;
            _bleed = new[] { trim.X0 - bleed.X0, bleed.X1 - trim.X1, trim.Y0 - bleed.Y0, bleed.Y1 - trim.Y1 }[number] * _mm;
            // Out is to the left and down, or to the right and up.
            var out_ = number % 2 == 0 ? -_mm : _mm;
            var cut = new[] { trim.X0, trim.X1, trim.Y0, trim.Y1 }[number];
            _to = upright ? new Turn { C = _mm, E = -trim.Y0 * _mm, B = out_, F = -cut * out_ }
                : new Turn { A = _mm, E = -trim.X0 * _mm, D = out_, F = -cut * out_ };
            var depths = Near.Take(1).ToList();
            if (_bleed > Near[Near.Length - 1])
            {
                depths.AddRange(Near.Skip(1).Where(depth => depth <= _bleed - AtEdge));
                var rest = _bleed - AtEdge - Near[Near.Length - 1];
                _near = depths.Count;
                var steps = rest <= 0 ? 0 : (int)Math.Min(MostSteps, Math.Ceiling(rest / Step));
                for (var i = 1; i <= steps; i++) depths.Add(Near[Near.Length - 1] + rest * i / steps);
            }
            _depths = depths.ToArray();
            _here = Box.Of(new[] { new Spot(0, _depths[0]), new Spot(_long, _depths[_depths.Length - 1]) }.Select(at => _to.Back(at).Value));
            _laid = _depths.Select(_ => new List<Span>()).ToArray();
            _most = _depths.Select(_ => MostLaid).ToArray();
        }

        // ------------------------------------------------------------ what is painted

        /// <summary>One thing the page paints, over all that came before it.</summary>
        public void Take(PdfMark mark)
        {
            // Text is no background: nobody expects a letter to go on into the bleed.
            if (mark.Outline == null || mark.IsTile || mark.IsLost || !mark.IsSeen) return;
            if (mark.What == "line" && mark.Ink.Kind == "spot" && mark.Width * _mm <= Guide) return;
            if (!IsHere(mark.Frame) || !mark.Boxes.Any(IsHere)) return;

            var frame = _to.On(mark.Frame);
            var look = PdfLook.Of(mark, ++_marks);
            var spans = Through(mark.Outline(), mark.Odd);
            var let = Let(mark.Clip);
            End(frame);
            for (var line = 0; line < _depths.Length; line++)
            {
                if (spans[line] == null || _depths[line] < frame.Y0 || _depths[line] >= frame.Y1) continue;
                foreach (var (from, to) in let == null ? spans[line] : Shared(spans[line], let[line]))
                {
                    double a = Math.Max(0, Math.Max(from, frame.X0)), b = Math.Min(_long, Math.Min(to, frame.X1));
                    if (!(b > a)) continue; // nor when they are no numbers
                    if (mark.Photo == null) Lay(mark, line, a, b, look);
                    else Photo(mark, look, line, a, b);
                    if (line == 0 && _near > 0 && mark.Photo?.Colours != null && mark.Photo.Ink != null) Within(mark, look, a, b);
                }
            }
        }

        private bool IsHere(Box box)
        {
            return box.X1 >= _here.X0 && box.X0 <= _here.X1 && box.Y1 >= _here.Y0 && box.Y0 <= _here.Y1;
        }

        private void Lay(PdfMark mark, int line, double from, double to, PdfLook look)
        {
            _looking.GoOn();
            var laid = _laid[line];
            _looking.Put(laid, new Span { From = from, To = to, Look = look, Group = mark.Group }, 80);
            if (laid.Count <= _most[line]) return;
            _laid[line] = Seen(laid).Where(span => !span.Look.IsPaper).ToList();
            _most[line] = MostLaid + 2 * _laid[line].Count;
        }

        /// <summary>A picture is laid square by square, each as it looks there.</summary>
        private void Photo(PdfMark mark, PdfLook look, int line, double from, double to)
        {
            Spot? Place(double along) => _to.Back(new Spot(along, _depths[line])) is Spot page ? mark.At.Back(page) : null;
            var photo = mark.Photo;
            if (!(Place(from) is Spot first && Place(to) is Spot last))
            {
                look.Unsure = true; // it has no height or no width
                Lay(mark, line, from, to, look);
                return;
            }
            var ends = new List<double> { 0, 1 };
            photo.Colours?.Meets(first, last, ends);
            photo.Mask?.Colours?.Meets(first, last, ends);
            ends.Sort();
            for (var i = 1; i < ends.Count; i++)
            {
                double middle = (ends[i - 1] + ends[i]) / 2, a = from + (to - from) * ends[i - 1], b = from + (to - from) * ends[i];
                if (!(b > a)) continue;
                var place = new Spot(first.X + (last.X - first.X) * middle, first.Y + (last.Y - first.Y) * middle);
                var piece = look;
                var covers = photo.Unsure ? double.NaN : photo.Ink == null ? photo.Covers(place) : photo.Mask?.Covers(place) ?? 1;
                if (double.IsNaN(covers)) piece.Unsure = true;
                else if (covers < 0.03) continue;
                else if (covers < 0.97) (piece.Part, piece.Rough) = ((float)covers, true);
                if (photo.Ink != null && photo.Colours != null)
                {
                    var at = photo.Colours.At(place);
                    var means = photo.Colours.Means;
                    (piece.R, piece.G, piece.B, piece.Rough) = (means[at] / 255f, means[at + 1] / 255f, means[at + 2] / 255f, true);
                }
                Lay(mark, line, a, b, piece);
            }
        }

        /// <summary>
        /// Looks in a picture for where its ground turns white by the cut. Only the means of its squares are known, but the one
        /// it ends in is as light as much of it is white.
        /// </summary>
        private void Within(PdfMark mark, PdfLook look, double from, double to)
        {
            var photo = mark.Photo.Colours;
            double square = photo.Reach(mark.At.A * _to.B + mark.At.B * _to.D, mark.At.C * _to.B + mark.At.D * _to.D), step = Math.Max(square / 16, 0.01);
            // How dark it is there, 0 to 1; no number: the picture doesn't reach so far.
            double Dark(double along, double past)
            {
                _looking.GoOn();
                if (!(_to.Back(new Spot(along, past)) is Spot page && mark.At.Back(page) is Spot place) ||
                    place.X < 0 || place.X > 1 || place.Y < 0 || place.Y > 1) return double.NaN;
                var at = photo.At(place);
                return 1 - (0.299 * photo.Means[at] + 0.587 * photo.Means[at + 1] + 0.114 * photo.Means[at + 2]) / 255;
            }
            var count = (int)Math.Ceiling((to - from) / Often);
            for (var i = 0; i < count; i++)
            {
                double a = from + (to - from) * i / count, b = from + (to - from) * (i + 1) / count, along = (a + b) / 2, past = _bleed;
                while (past > Near[0] && double.IsNaN(Dark(along, past))) past -= step;
                if (!(Dark(along, past) <= White)) continue; // it isn't its own white that lies there
                while (past > Near[0] && Dark(along, past) <= White) past -= step;
                for (var part = step / 2; part > step / 100; part /= 2) // to where the square begins, a hair before it
                    if (Dark(along, past + part) > White) past += part;
                double last = Dark(along, past - square / 2), full = Dark(along, past - 1.5 * square), before = Dark(along, past - 2.5 * square);
                past -= square * Math.Max(0, 1 - last / full);
                if (last > White && full >= Ground && full >= Fades * before && past >= Near[0]) _faded.Add((a, b, past, look));
            }
        }

        /// <summary>Which stretches of each line lie in those contours; null: none.</summary>
        private List<(double from, double to)>[] Through(List<Spot[]> contours, bool odd)
        {
            List<double>[] out_ = new List<double>[_depths.Length], in_ = new List<double>[_depths.Length];
            foreach (var contour in contours)
            {
                var before = _to.On(contour[contour.Length - 1].X, contour[contour.Length - 1].Y);
                double least = before.Y, most = before.Y;
                foreach (var spot in contour)
                {
                    _looking.GoOn();
                    var here = _to.On(spot.X, spot.Y);
                    double low = Math.Min(before.Y, here.Y), high = Math.Max(before.Y, here.Y);
                    (least, most) = (Math.Min(least, low), Math.Max(most, high));
                    var crossed = here.Y > before.Y ? out_ : in_;
                    if (high > _depths[0] && low <= _depths[_depths.Length - 1])
                        for (var line = 0; line < _depths.Length && _depths[line] < high; line++)
                        {
                            if (_depths[line] < low) continue;
                            var at = before.X + (here.X - before.X) * (_depths[line] - before.Y) / (here.Y - before.Y);
                            _looking.Put(crossed[line] ?? (crossed[line] = new List<double>()), at, 8);
                        }
                    before = here;
                }
                End(least);
                End(most);
            }
            return _depths.Select((_, line) => out_[line] == null || in_[line] == null ? null : Inside(out_[line], in_[line], odd)).ToArray();
        }

        private void End(Box box)
        {
            End(box.Y0);
            End(box.Y1);
        }

        private void End(double depth)
        {
            if (depth > _depths[0] && depth <= _bleed) _ends.Add(Math.Round(depth, 3));
        }

        /// <summary>The stretches of a line that lie in contours, which cross it there on their way out and there on their way in.</summary>
        private static List<(double from, double to)> Inside(List<double> out_, List<double> in_, bool odd)
        {
            var spans = new List<(double from, double to)>();
            out_.Sort();
            in_.Sort();
            int i = 0, j = 0;
            double from = 0;
            bool IsIn() => odd ? (i + j) % 2 != 0 : i != j;
            while (i < out_.Count || j < in_.Count)
            {
                var before = IsIn();
                var at = j == in_.Count || i < out_.Count && out_[i] <= in_[j] ? out_[i++] : in_[j++];
                if (IsIn() == before) continue;
                if (!before) from = at;
                else if (at > from) spans.Add((from, at));
            }
            return spans;
        }

        /// <summary>What a clip lets through on each line, and those it is in; null: all.</summary>
        private List<(double from, double to)>[] Let(PdfClip clip)
        {
            var ahead = new Stack<PdfClip>();
            for (; clip != null && clip.Known[_number] == null; clip = clip.Outer) ahead.Push(clip);
            var let = clip?.Known[_number];
            while (ahead.Count > 0)
            {
                clip = ahead.Pop();
                var own = Through(clip.Path.Contours(), clip.Odd);
                for (var line = 0; line < own.Length; line++)
                {
                    own[line] = own[line] ?? new List<(double, double)>();
                    if (let != null) own[line] = Shared(own[line], let[line]);
                }
                let = clip.Known[_number] = own;
            }
            return let;
        }

        /// <summary>What lies in both of two rows of stretches.</summary>
        private static List<(double from, double to)> Shared(List<(double from, double to)> one, List<(double from, double to)> other)
        {
            var shared = new List<(double from, double to)>();
            for (int i = 0, j = 0; i < one.Count && j < other.Count;)
            {
                double from = Math.Max(one[i].from, other[j].from), to = Math.Min(one[i].to, other[j].to);
                if (to > from) shared.Add((from, to));
                if (one[i].to < other[j].to) i++;
                else j++;
            }
            return shared;
        }

        // ------------------------------------------------------------ what is seen

        /// <summary>What is seen along a line where one thing was laid over the other: stretch after stretch, the paper too.</summary>
        private List<Span> Seen(List<Span> laid)
        {
            // Where each begins and ends, and which it is: numbers of one kind, which are sorted quickly side by side.
            double[] ends = new double[2 * laid.Count], whose = new double[2 * laid.Count];
            for (var i = 0; i < laid.Count; i++)
            {
                (ends[2 * i], ends[2 * i + 1]) = (laid[i].From, laid[i].To);
                (whose[2 * i], whose[2 * i + 1]) = (i, ~i);
            }
            Array.Sort(ends, whose);
            var seen = new List<Span>();
            var here = new SortedSet<int>();
            double from = 0;
            void Until(double to)
            {
                if (to <= from) return;
                var last = seen.Count - 1;
                var look = last >= 0 && to - from < Crack ? seen[last].Look : Top(laid, here);
                if (last >= 0 && seen[last].Look.Is(look)) seen[last] = new Span { From = seen[last].From, To = to, Look = look };
                else seen.Add(new Span { From = from, To = to, Look = look });
                from = to;
            }
            for (var i = 0; i < ends.Length; i++)
            {
                _looking.GoOn();
                Until(ends[i]);
                var which = (int)whose[i];
                if (which >= 0) here.Add(which);
                else here.Remove(~which);
            }
            Until(_long);
            return seen;
        }

        private PdfLook Top(List<Span> laid, SortedSet<int> here)
        {
            bool Hides(Span span) => span.Look.Hides && (span.Group == null || span.Group.IsPlain);
            if (here.Count == 0) return PdfLook.Paper;
            if (Hides(laid[here.Max])) return laid[here.Max].Look;
            var over = new Stack<Span>();
            foreach (var which in here.Reverse())
            {
                _looking.GoOn();
                over.Push(laid[which]);
                if (Hides(laid[which])) break;
            }
            // From the bottom up; what is a part of something is laid on the rest of that, and all of it as one on the page.
            var open = new Stack<(PdfGroup group, PdfLook look)>();
            open.Push((null, PdfLook.Paper));
            void Add(PdfLook look)
            {
                var (group, under) = open.Pop();
                open.Push((group, group != null && group.Knocks ? look : look.On(under)));
            }
            void Leave()
            {
                var (group, look) = open.Pop();
                Add(look.As(group));
            }
            void Enter(PdfGroup group)
            {
                bool IsIn(PdfGroup outer)
                {
                    var one = group;
                    while (one != outer && one != null) one = one.Outer;
                    return one == outer;
                }
                while (!IsIn(open.Peek().group)) Leave();
                if (open.Peek().group == group) return;
                Enter(group.Outer);
                open.Push((group, PdfLook.Nothing));
            }
            foreach (var span in over)
            {
                Enter(span.Group);
                Add(span.Look);
            }
            while (open.Count > 1) Leave();
            return open.Peek().look;
        }

        /// <summary>Where what is seen on one line doesn't go on on the next, straight on or aslant.</summary>
        private IEnumerable<(double from, double to, PdfLook here, PdfLook next)> Breaks(List<Span> line, List<Span> next, double aside)
        {
            for (int i = 0, j = 0; i < line.Count && j < next.Count;)
            {
                _looking.GoOn();
                double from = Math.Max(line[i].From, next[j].From), to = Math.Min(line[i].To, next[j].To);
                if (to > from && PdfLook.Alike(line[i].Look, next[j].Look) < 1 && !GoesOn(line[i].Look, next, j, from, to, aside))
                    yield return (from, to, line[i].Look, next[j].Look);
                if (line[i].To < next[j].To) i++;
                else j++;
            }
        }

        /// <summary>Whether the same is seen on both sides of a stretch, or on one, so near that it is an edge that runs aslant.</summary>
        private bool GoesOn(PdfLook look, List<Span> next, int at, double from, double to, double aside)
        {
            for (var i = at - 1; i >= 0 && next[i].To > from - aside; i--)
            {
                _looking.GoOn();
                if (PdfLook.Alike(look, next[i].Look) != 1) continue;
                from = next[i].To + aside;
                break;
            }
            for (var i = at + 1; i < next.Count && next[i].From < to + aside; i++)
            {
                _looking.GoOn();
                if (PdfLook.Alike(look, next[i].Look) != 1) continue;
                to = next[i].From - aside;
                break;
            }
            return from >= to;
        }

        // ------------------------------------------------------------ what is told

        /// <summary>Stretches put together to the places they are told as.</summary>
        private sealed class Joined
        {
            private readonly Dictionary<PdfTrouble, PdfPlace> _open = new Dictionary<PdfTrouble, PdfPlace>();
            public readonly List<PdfPlace> Places = new List<PdfPlace>();

            /// <summary>One more; it goes on with the last of its kind when it is as far past the cut, but for so much.</summary>
            public void Add(PdfTrouble kind, double from, double to, double past, double farther = double.MaxValue)
            {
                if (_open.TryGetValue(kind, out var place) && from - place.To <= Between && Math.Abs(past - place.Last) <= farther)
                {
                    place.To = to;
                    place.Real += to - from;
                    (place.Past, place.Most, place.Last) = (Math.Min(place.Past, past), Math.Max(place.Most, past), past);
                    return;
                }
                Places.Add(_open[kind] = new PdfPlace { Kind = kind, From = from, To = to, Past = past, Most = past, Last = past, Real = to - from });
            }
        }

        /// <summary>All that a print shop would call about here, once everything is painted.</summary>
        public List<PdfPlace> Places()
        {
            var lines = _laid.Select(Seen).ToArray();
            Joined told = new Joined(), within = new Joined();
            if (_near == 0)
            {
                foreach (var span in lines[0])
                    if (!span.Look.IsPaper && !span.Look.Unsure) told.Add(PdfTrouble.Bare, span.From, span.To, 0);
                return told.Places.Where(place => place.Real > Long).ToList();
            }

            // By the cut: what is seen half a mm inside it, and half a mm past it.
            List<Span> inside = lines[0], past = lines[_near - 1], last = lines[lines.Length - 1];
            foreach (var (from, to, at) in Broken(lines, 0, _near - 1, Aslant))
                foreach (var (a, b, one) in Along(inside, from, to))
                    foreach (var (c, d, other) in Along(past, a, b))
                    {
                        var alike = PdfLook.Alike(one, other);
                        told.Add(alike == 1 ? PdfTrouble.Line : alike == 0 ? PdfTrouble.MayChange : other.IsPaper ? PdfTrouble.Ends : PdfTrouble.Changes, c, d, at);
                    }
            // Farther out: what ends of all that went on past the cut. A mark for the press begins there. What ends aslant ends a
            // line farther each time, or two when a contour does.
            var farther = 1.5 * (_depths[_depths.Length - 1] - _depths[_depths.Length - 2]);
            foreach (var (from, to, at) in Broken(lines, _near - 1, lines.Length - 1, AslantFar, true))
                foreach (var (a, b, look) in Along(past, from, to))
                    if (!look.IsPaper) told.Add(PdfTrouble.Stops, a, b, at, farther);
            // In a picture, where it is seen.
            foreach (var (from, to, at, look) in _faded.OrderBy(one => one.from))
                foreach (var (a, b, seen) in Along(inside, from, to))
                    if (PdfLook.AreOne(seen, look) && Along(last, a, b).All(one => one.look.IsPaper))
                        within.Add(at < -Near[0] ? PdfTrouble.Ends : PdfTrouble.Stops, a, b, at, Even);
            return told.Places.Where(place => place.Real > Long)
                .Concat(within.Places.Where(place => place.Real > Math.Max(LongInPicture, Whole * (place.To - place.From))))
                .OrderBy(place => place.From).ToList();
        }

        /// <summary>
        /// The stretches where something breaks off between two lines, and how far past the cut: there where paper follows, the
        /// farthest out of these. Or only these.
        /// </summary>
        private IEnumerable<(double from, double to, double past)> Broken(List<Span>[] lines, int first, int last, double aslant, bool ends = false)
        {
            var breaks = new List<(Span span, double past, bool ends)>();
            for (var line = first; line < last; line++)
                foreach (var (from, to, here, next) in Breaks(lines[line], lines[line + 1], aslant * (_depths[line + 1] - _depths[line])))
                {
                    var isEnd = next.IsPaper && !here.IsPaper && !here.Unsure;
                    if (isEnd || !ends) breaks.Add((new Span { From = from, To = to }, Exactly(line), isEnd));
                }
            breaks = breaks.OrderBy(one => one.ends).ToList();
            // Each in a colour that says which it is; none of them is the paper's.
            var laid = breaks.Select((one, i) => new Span { From = one.span.From, To = one.span.To, Look = new PdfLook { R = i, Cover = 1, Part = 1 } }).ToList();
            foreach (var span in Seen(laid))
                if (!span.Look.IsPaper) yield return (span.From, span.To, breaks[(int)span.Look.R].past);
        }

        /// <summary>How far past the cut what ends between a line and the next ends: where a contour does.</summary>
        private double Exactly(int line)
        {
            var here = _ends.GetViewBetween(_depths[line] + 0.0005, _depths[line + 1] + 0.0005);
            return here.Count > 0 ? here.Max : (_depths[line] + _depths[line + 1]) / 2;
        }

        /// <summary>The parts of a stretch, each with what is seen there.</summary>
        private static IEnumerable<(double from, double to, PdfLook look)> Along(List<Span> line, double from, double to)
        {
            int low = 0, high = line.Count - 1;
            while (low < high)
            {
                var middle = (low + high) / 2;
                if (line[middle].To <= from) low = middle + 1;
                else high = middle;
            }
            for (var i = low; i < line.Count && line[i].From < to; i++)
                if (Math.Min(to, line[i].To) > Math.Max(from, line[i].From))
                    yield return (Math.Max(from, line[i].From), Math.Min(to, line[i].To), line[i].Look);
        }
    }
}
