using System;
using System.Collections.Generic;
using System.Linq;

namespace CorelMcp.Host
{
    /// <summary>
    /// A side of a page, and the lines beside its cut that are looked along: from half a mm inside it to the bleed's edge. Or a piece
    /// of any other line that something is cut along.
    /// </summary>
    internal sealed class PdfSide
    {
        public static readonly string[] Names = { "left", "right", "bottom", "top" };

        /// <summary>The lines by the cut, mm past it, closer together than the thinnest line is thick.</summary>
        private static readonly double[] ByTheCut = Enumerable.Range(-10, 21).Select(step => step / 20.0).ToArray();

        /// <summary>
        /// Farther out one so often, but not more than so many; what is this near the bleed's edge is at it, mm, or a quarter of
        /// a small one. Less than so much is no bleed.
        /// </summary>
        private const double Step = 0.25, AtEdge = 0.2, Least = 0.1;
        private const int MostSteps = 40;

        /// <summary>
        /// Which of them it is, how long it is and how far the bleed goes past it, mm; and where on the page, mm, this cut line and
        /// the one across from it are, the first of them first.
        /// </summary>
        public readonly int Number;
        public readonly double Long, Bleed, First, Last;

        /// <summary>What is nearer than this to the bleed's edge, mm, reaches it.</summary>
        public readonly double Hair;

        /// <summary>From the page's points to mm along the side and past the cut line; and where on the page all the lines lie.</summary>
        public readonly Turn To;
        public readonly Box Here;

        /// <summary>How far past the cut each line lies, and how many of them are by it. Without a bleed there is but one line.</summary>
        public readonly double[] Depths;
        public readonly int Near;

        public PdfSide(int number, PdfPage page)
        {
            const double mm = PdfPage.Mm;
            Number = number;
            Box trim = page.Trim, bleed = page.Bleed;
            var upright = number < 2;
            Long = (upright ? trim.Height : trim.Width) * mm;
            (First, Last) = upright ? (trim.X0 * mm, trim.X1 * mm) : (trim.Y0 * mm, trim.Y1 * mm);
            Bleed = new[] { trim.X0 - bleed.X0, bleed.X1 - trim.X1, trim.Y0 - bleed.Y0, bleed.Y1 - trim.Y1 }[number] * mm;
            // Out is to the left and down, or to the right and up.
            var out_ = number % 2 == 0 ? -mm : mm;
            var cut = new[] { trim.X0, trim.X1, trim.Y0, trim.Y1 }[number];
            To = upright ? new Turn { C = mm, E = -trim.Y0 * mm, B = out_, F = -cut * out_ }
                : new Turn { A = mm, E = -trim.X0 * mm, D = out_, F = -cut * out_ };
            Hair = Math.Min(AtEdge, Bleed / 4);
            double last = ByTheCut[ByTheCut.Length - 1], rest = Bleed - Hair - last;
            var depths = ByTheCut.Take(1).ToList();
            if (Bleed > Least)
            {
                depths.AddRange(ByTheCut.Skip(1).Where(depth => depth <= Bleed - Hair));
                Near = depths.Count;
                var steps = rest <= 0 ? 0 : (int)Math.Min(MostSteps, Math.Ceiling(rest / Step));
                for (var i = 1; i <= steps; i++) depths.Add(last + rest * i / steps);
            }
            Depths = depths.ToArray();
            Here = Room();
        }

        /// <summary>A straight piece of a line from one spot to another, in points, and lines so far past it, mm.</summary>
        /// <param name="number">Another one for each, from 4 on.</param>
        /// <param name="isLeft">What lies on the left on the way is outside of what is cut out.</param>
        public PdfSide(int number, Spot from, Spot to, bool isLeft, double[] depths)
        {
            Number = number;
            double far = from.To(to), x = (to.X - from.X) / far * PdfPage.Mm, y = (to.Y - from.Y) / far * PdfPage.Mm, out_ = isLeft ? 1 : -1;
            Long = far * PdfPage.Mm;
            To = new Turn
            {
                A = x, C = y, E = -(from.X * x + from.Y * y),
                B = -y * out_, D = x * out_, F = (from.X * y - from.Y * x) * out_
            };
            (Depths, Near, Bleed) = (depths, depths.Length, depths[depths.Length - 1]);
            IsAslant = x != 0 && y != 0;
            Here = Room();
        }

        /// <summary>It doesn't run as the page's sides do: a box on the page is none beside it.</summary>
        public readonly bool IsAslant;

        private Box Room()
        {
            double first = Depths[0], last = Depths[Depths.Length - 1];
            return Box.Of(new[] { new Spot(0, first), new Spot(Long, first), new Spot(0, last), new Spot(Long, last) }.Select(at => To.Back(at).Value));
        }

        public bool Has(Box box)
        {
            return box.X1 >= Here.X0 && box.X0 <= Here.X1 && box.Y1 >= Here.Y0 && box.Y0 <= Here.Y1;
        }
    }

    /// <summary>A stretch of a line and what is laid there, or seen, and what that is a part of.</summary>
    internal struct PdfSpan
    {
        public double From, To;
        public PdfLook Look;
        public PdfGroup Group;
    }

    /// <summary>What is laid along the lines beside a side of a page, one thing over the other, and what is seen there of it all.</summary>
    internal sealed class PdfLines
    {
        /// <summary>What is no longer than a crack between two things that touch isn't seen, mm.</summary>
        public const double Crack = 0.01;

        /// <summary>What was laid on a line is gone through when there is so much of it, and only what is seen is kept.</summary>
        private const int MostLaid = 20000;

        /// <summary>An outline runs along a line when it goes so many times as far that way as across it.</summary>
        private const double Flat = 5;

        /// <summary>A gradient's colour is asked for so often, mm, but not more than so many times along a stretch.</summary>
        private const double Often = 0.5;
        private const int MostAsked = 512;

        private readonly PdfSide _side;
        private readonly Looking _looking;

        /// <summary>The mask whose drawing is looked at; null: the page. And what all of it lies on.</summary>
        private readonly PdfMask _mask;
        private readonly PdfLook _ground;

        /// <summary>What is laid on each line, in the order it is painted.</summary>
        private readonly List<PdfSpan>[] _laid;
        private readonly int[] _most;

        /// <summary>How far past the cut the contours end, all that end here.</summary>
        private readonly SortedSet<double> _ends = new SortedSet<double>();

        /// <summary>
        /// Where bends pass between each line and the next one; and where straight outlines run along there, of what kind of thing
        /// each is (<see cref="PdfPatterns.Kind"/>) and where that begins, how far past the cut, seen from inside the page.
        /// </summary>
        private readonly List<(double from, double to)>[] _bends;
        private readonly List<(double from, double to, int kind, double begins)>[] _straight;

        /// <summary>What the clips let through, and the masks, whose bends count too.</summary>
        private readonly List<PdfLet> _lets = new List<PdfLet>();
        private readonly HashSet<PdfMask> _masks = new HashSet<PdfMask>();

        /// <summary>How far past the cut the farthest thing of each kind reaches.</summary>
        private readonly Dictionary<int, double> _farthest = new Dictionary<int, double>();
        private int _marks;

        public PdfLines(PdfSide side, Looking looking, PdfMask mask = null)
        {
            _side = side;
            _looking = looking;
            _mask = mask;
            _ground = mask == null ? PdfLook.Paper : mask.Ground;
            _marks = mask == null ? 0 : unchecked(mask.Number * 16777619);
            _laid = side.Depths.Select(_ => new List<PdfSpan>()).ToArray();
            _most = side.Depths.Select(_ => MostLaid).ToArray();
            _bends = Gaps();
            _straight = side.Depths.Skip(1).Select(_ => new List<(double, double, int, double)>()).ToArray();
        }

        /// <summary>A row of stretches for each line and the next one.</summary>
        private List<(double from, double to)>[] Gaps()
        {
            return _side.Depths.Skip(1).Select(_ => new List<(double, double)>()).ToArray();
        }

        // ------------------------------------------------------------ what is painted

        /// <summary>
        /// Whether something may be seen here. Text is no background: nobody expects a letter to go on into the bleed. Nor do things
        /// that are seen only through letters.
        /// </summary>
        public bool Has(PdfMark mark)
        {
            return mark.Outline != null && !mark.IsTile && mark.IsSeen && _side.Has(mark.Frame) && mark.Boxes.Any(_side.Has);
        }

        /// <summary>One thing, over all that came before it. Returns what it looks like by itself, and where it lies on each line if that is kept.</summary>
        public (PdfLook look, List<(double from, double to)>[] on) Take(PdfMark mark, bool isKept = false)
        {
            var look = PdfLook.Of(mark, ++_marks);
            var depths = _side.Depths;
            var on = isKept ? depths.Select(_ => new List<(double, double)>()).ToArray() : null;
            var frame = _side.To.On(mark.Frame);
            var spans = Through(mark.Outline(), mark.Odd, _bends, mark.Photo == null ? frame.Y1 : double.NaN, frame);
            if (_side.IsAslant && !(mark.Frame.Has(new Spot(_side.Here.X0, _side.Here.Y0)) && mark.Frame.Has(new Spot(_side.Here.X1, _side.Here.Y1))))
            {
                var room = Through(new List<PdfContour> { new PdfContour(Turn.None.Corners(mark.Frame)) }, false, Gaps());
                spans = spans.Select((one, line) => one == null || room[line] == null ? null : Shared(one, room[line])).ToArray();
            }
            var let = Let(mark.Clip)?.On;
            var shown = depths.Select(_ => PdfLet.None).ToArray();
            End(frame.Y0);
            End(frame.Y1);
            for (var line = 0; line < depths.Length; line++)
            {
                if (spans[line] == null || depths[line] < frame.Y0 || depths[line] >= frame.Y1) continue;
                foreach (var (from, to) in let == null ? spans[line] : Shared(spans[line], let[line]))
                {
                    double a = Math.Max(0, Math.Max(from, frame.X0)), b = Math.Min(_side.Long, Math.Min(to, frame.X1));
                    if (!(b > a)) continue; // nor when they are no numbers
                    shown[line] = (Math.Min(shown[line].from, a), Math.Max(shown[line].to, b));
                    on?[line].Add((a, b));
                    if (mark.Photo != null) Photo(mark, look, line, a, b);
                    else if (mark.Shade != null) Shade(mark, look, line, a, b);
                    else Lay(mark, line, a, b, look);
                }
            }
            // What is seen through a clip is seen through those that this is in; and through each mask that is put on it.
            for (var clip = mark.Clip; clip != null && clip.Known[_side.Number].Show(shown);) clip = clip.Outer;
            for (var group = mark.Group; group != null && !group.IsPlain; group = group.Outer)
                if (group.Mask != null) Let(group.Mask).Show(shown);
            return (look, on);
        }

        private void Lay(PdfMark mark, int line, double from, double to, PdfLook look)
        {
            _looking.GoOn();
            var laid = _laid[line];
            _looking.Put(laid, new PdfSpan { From = from, To = to, Look = look, Group = mark.Group }, 80);
            if (laid.Count <= _most[line]) return;
            _laid[line] = Seen(laid, line, false).Where(span => span.Look.Cover > 0).ToList();
            _most[line] = MostLaid + 2 * _laid[line].Count;
        }

        /// <summary>Where a place on a line is in a picture's own square or a gradient's own space; null: that has no height or no width.</summary>
        private Spot? Place(PdfMark mark, int line, double along)
        {
            return _side.To.Back(new Spot(along, _side.Depths[line])) is Spot page ? mark.At.Back(page) : null;
        }

        /// <summary>A gradient is laid in pieces, each as long as it goes on in one colour; where it is bare there is none.</summary>
        private void Shade(PdfMark mark, PdfLook look, int line, double from, double to)
        {
            if (!(Place(mark, line, from) is Spot first && Place(mark, line, to) is Spot last)) return;
            PdfLook? At(double far) => mark.Shade.At(new Spot(first.X + (last.X - first.X) * far, first.Y + (last.Y - first.Y) * far));
            var steps = (int)Math.Max(1, Math.Min(MostAsked, Math.Ceiling((to - from) / Often)));
            double begun = 0;
            var now = At(0.5 / steps);
            for (var i = 1; i <= steps; i++)
            {
                _looking.GoOn();
                var next = i < steps ? At((i + 0.5) / steps) : null;
                double end = (double)i / steps;
                if (i < steps)
                {
                    if (PdfLook.AreNear(now, next)) continue;
                    // Where it turns into another is found to a hair.
                    for (var part = 0.25 / steps; part * (to - from) > Crack / 4; part /= 2) end += PdfLook.AreNear(now, At(end)) ? part : -part;
                }
                if (now is PdfLook colour) Lay(mark, line, from + (to - from) * begun, from + (to - from) * end, look.In(At((begun + end) / 2) ?? colour));
                (begun, now) = (end, next);
            }
        }

        /// <summary>A picture is laid square by square, each as it looks there.</summary>
        private void Photo(PdfMark mark, PdfLook look, int line, double from, double to)
        {
            var photo = mark.Photo;
            if (!(Place(mark, line, from) is Spot first && Place(mark, line, to) is Spot last))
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
                else if (covers < PdfPicture.Least) continue;
                else if (covers < 0.97) (piece.Part, piece.Rough) = ((float)covers, PdfLook.Mingled);
                if (photo.Ink != null && photo.Colours != null)
                {
                    var at = photo.Colours.At(place);
                    var means = photo.Colours.Means;
                    (piece.R, piece.G, piece.B) = (means[at] / 255f, means[at + 1] / 255f, means[at + 2] / 255f);
                    piece.Rough = Math.Max(piece.Rough, Math.Max(PdfLook.Least, photo.Colours.Rough(at)));
                }
                Lay(mark, line, a, b, piece);
            }
        }

        // ------------------------------------------------------------ where it is

        /// <summary>
        /// Which stretches of each line lie in those contours; null: none. Where they run along the lines is kept when they are
        /// those of things, that are seen no farther out than so much; and where bends pass always, there where a frame leaves them.
        /// </summary>
        private List<(double from, double to)>[] Through(List<PdfContour> contours, bool odd, List<(double from, double to)>[] bends,
            double seen = double.NaN, Box? frame = null)
        {
            var left = frame ?? new Box { X0 = double.MinValue, Y0 = double.MinValue, X1 = double.MaxValue, Y1 = double.MaxValue };
            var depths = _side.Depths;
            List<double>[] out_ = new List<double>[depths.Length], in_ = new List<double>[depths.Length];
            var along = new List<(int line, double from, double to)>();
            foreach (var contour in contours)
            {
                var spots = contour.Spots;
                var before = _side.To.On(spots[spots.Length - 1].X, spots[spots.Length - 1].Y);
                double least = before.Y, most = before.Y;
                var isHere = false;
                along.Clear();
                for (var i = 0; i < spots.Length; i++)
                {
                    _looking.GoOn();
                    var here = _side.To.On(spots[i].X, spots[i].Y);
                    double low = Math.Min(before.Y, here.Y), high = Math.Max(before.Y, here.Y);
                    (least, most) = (Math.Min(least, low), Math.Max(most, high));
                    var crossed = here.Y > before.Y ? out_ : in_;
                    if (high > depths[0] && low <= depths[depths.Length - 1])
                    {
                        for (var line = 0; line < depths.Length && depths[line] < high; line++)
                            if (depths[line] >= low)
                                _looking.Put(crossed[line] ?? (crossed[line] = new List<double>()), At(before, here, depths[line]), 8);
                        isHere |= Math.Max(before.X, here.X) > 0 && Math.Min(before.X, here.X) < _side.Long;
                        var isBent = contour.Bent != null && contour.Bent[i];
                        if (isBent || !double.IsNaN(seen) && Math.Abs(here.X - before.X) > Flat * (high - low))
                            foreach (var (line, from, to) in Between(before, here))
                                if (!isBent) along.Add((line, from, to));
                                else if (depths[line] < left.Y1 && depths[line + 1] > left.Y0 && from < left.X1 && to > left.X0)
                                    Bend(bends[line], Math.Max(from, left.X0), Math.Min(to, left.X1));
                    }
                    before = here;
                }
                End(least);
                End(most);
                if (double.IsNaN(seen) || !isHere) continue;
                var kind = PdfPatterns.Kind(most - least);
                foreach (var (line, from, to) in along) _looking.Put(_straight[line], (from, to, kind, least), 32);
                most = Math.Min(most, seen);
                if (!_farthest.TryGetValue(kind, out var farthest) || most > farthest) _farthest[kind] = most;
            }
            return depths.Select((_, line) => out_[line] == null || in_[line] == null ? null : Inside(out_[line], in_[line], odd)).ToArray();
        }

        /// <summary>How far along the side a straight piece is where it is that far past the cut.</summary>
        private static double At(Spot from, Spot to, double depth)
        {
            return from.X + (to.X - from.X) * (depth - from.Y) / (to.Y - from.Y);
        }

        /// <summary>Where a straight piece lies between a line and the next one, between all that it touches.</summary>
        private IEnumerable<(int line, double from, double to)> Between(Spot from, Spot to)
        {
            var depths = _side.Depths;
            var (low, high) = from.Y <= to.Y ? (from, to) : (to, from);
            for (var line = 0; line + 1 < depths.Length && depths[line] <= high.Y; line++)
            {
                if (depths[line + 1] < low.Y) continue;
                double one = depths[line] <= low.Y ? low.X : At(from, to, depths[line]);
                double other = depths[line + 1] >= high.Y ? high.X : At(from, to, depths[line + 1]);
                yield return (line, Math.Min(one, other), Math.Max(one, other));
            }
        }

        /// <summary>One more stretch where a bend passes, mostly beside the last one.</summary>
        private void Bend(List<(double from, double to)> bends, double from, double to)
        {
            var last = bends.Count > 0 ? bends[bends.Count - 1] : (from: double.NaN, to: double.NaN);
            if (from <= last.to + Crack && to >= last.from - Crack) bends[bends.Count - 1] = (Math.Min(last.from, from), Math.Max(last.to, to));
            else _looking.Put(bends, (from, to), 16);
        }

        private void End(double depth)
        {
            if (depth > _side.Depths[0] && depth <= _side.Bleed) _ends.Add(Math.Round(depth, 3));
        }

        /// <summary>The stretches of a line that lie in contours, which cross it there on their way out and there on their way in.</summary>
        public static List<(double from, double to)> Inside(List<double> out_, List<double> in_, bool odd)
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
        private PdfLet Let(PdfClip clip)
        {
            var ahead = new Stack<PdfClip>();
            for (; clip != null && clip.Known[_side.Number] == null; clip = clip.Outer) ahead.Push(clip);
            var let = clip?.Known[_side.Number];
            while (ahead.Count > 0)
            {
                clip = ahead.Pop();
                var own = new PdfLet { Bends = Gaps() };
                own.On = Through(clip.Path.Contours(), clip.Odd, own.Bends);
                for (var line = 0; line < own.On.Length; line++)
                {
                    own.On[line] = own.On[line] ?? new List<(double, double)>();
                    if (let != null) own.On[line] = Shared(own.On[line], let.On[line]);
                }
                _lets.Add(let = clip.Known[_side.Number] = own);
            }
            return let;
        }

        /// <summary>How much a mask lets through on each line.</summary>
        private PdfLet Let(PdfMask mask)
        {
            var let = mask.Known[_side.Number];
            if (let == null)
            {
                // Until that is known it is all: a thing in it may be seen through the same one.
                PdfSpan All(PdfLook look) => new PdfSpan { To = _side.Long, Look = look };
                mask.Known[_side.Number] = new PdfLet
                {
                    Bends = Gaps(), Ends = new SortedSet<double>(), Through = _laid.Select(_ => new List<PdfSpan> { All(PdfLook.Paper) }).ToArray()
                };
                var lines = new PdfLines(_side, _looking, mask);
                foreach (var mark in mask.Marks)
                    if (lines.Has(mark)) lines.Take(mark);
                List<PdfSpan> Through(List<PdfSpan> seen)
                {
                    var through = new List<PdfSpan>();
                    foreach (var span in seen)
                    {
                        _looking.GoOn();
                        var one = new PdfSpan { From = span.From, To = span.To, Look = span.Look.Let(mask) };
                        var last = through.Count - 1;
                        if (last >= 0 && through[last].Look.Is(one.Look)) through[last] = new PdfSpan { From = through[last].From, To = one.To, Look = one.Look };
                        else _looking.Put(through, one, 80);
                    }
                    return through;
                }
                let = mask.Known[_side.Number] = new PdfLet
                {
                    Bends = lines._bends.Select((_, line) => lines.Bends(line)).ToArray(), Ends = lines._ends, Through = lines.Seen().Select(Through).ToArray()
                };
            }
            if (_masks.Add(mask))
            {
                _lets.Add(let);
                _ends.UnionWith(let.Ends);
            }
            return let;
        }

        /// <summary>What lies in both of two rows of stretches.</summary>
        public static List<(double from, double to)> Shared(List<(double from, double to)> one, List<(double from, double to)> other)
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

        /// <summary>How far past the cut what ends between a line and the next ends: where a contour does.</summary>
        public double Exactly(int line)
        {
            var depths = _side.Depths;
            var here = _ends.GetViewBetween(depths[line] + 0.0005, depths[line + 1] + 0.0005);
            return here.Count > 0 ? here.Max : (depths[line] + depths[line + 1]) / 2;
        }

        /// <summary>Where bends pass between a line and the next, one stretch after another.</summary>
        public List<(double from, double to)> Bends(int line)
        {
            return Whole(_bends[line].Concat(_lets.SelectMany(let => let.Passing(line))));
        }

        /// <summary>The same of the straight outlines that run along there, of those that are asked for by their kind and where they begin.</summary>
        public List<(double from, double to)> Straight(int line, Func<int, double, bool> which)
        {
            return Whole(_straight[line].Where(one => which(one.kind, one.begins)).Select(one => (one.from, one.to)));
        }

        /// <summary>How far past the cut the farthest thing of a kind reaches; one a hair larger or smaller is of the same.</summary>
        public double Farthest(int kind)
        {
            return new[] { kind - 1, kind, kind + 1 }.Max(one => _farthest.TryGetValue(one, out var farthest) ? farthest : double.MinValue);
        }

        private List<(double from, double to)> Whole(IEnumerable<(double from, double to)> stretches)
        {
            var whole = new List<(double from, double to)>();
            foreach (var (from, to) in stretches.OrderBy(one => one.from))
            {
                _looking.GoOn();
                var last = whole.Count - 1;
                if (last >= 0 && from <= whole[last].to + Crack) whole[last] = (whole[last].from, Math.Max(whole[last].to, to));
                else whole.Add((from, to));
            }
            return whole;
        }

        // ------------------------------------------------------------ what is seen

        /// <summary>What is seen along each line in the end: stretch after stretch, the paper too.</summary>
        public List<PdfSpan>[] Seen()
        {
            return _laid.Select((laid, line) => Seen(laid, line)).ToArray();
        }

        /// <summary>And what is seen on each in its middle.</summary>
        public PdfLook[] Middle()
        {
            return Seen().Select(line => line[First(line, _side.Long / 2)].Look).ToArray();
        }

        /// <summary>The same where one thing was laid over the other on one of them, or on none; all of it on the paper, or on nothing.</summary>
        public List<PdfSpan> Seen(List<PdfSpan> laid, int line = -1, bool isOnGround = true)
        {
            // Where each begins and ends, and which it is: numbers of one kind, which are sorted quickly side by side.
            var turns = Turns(laid, line);
            double[] ends = new double[2 * laid.Count + turns.Count], whose = new double[ends.Length];
            for (var i = 0; i < laid.Count; i++)
            {
                (ends[2 * i], ends[2 * i + 1]) = (laid[i].From, laid[i].To);
                (whose[2 * i], whose[2 * i + 1]) = (i, ~i);
            }
            for (var i = 0; i < turns.Count; i++) (ends[2 * laid.Count + i], whose[2 * laid.Count + i]) = (turns[i], double.NaN);
            Array.Sort(ends, whose);
            var seen = new List<PdfSpan>();
            var here = new SortedSet<int>();
            double from = 0;
            void Until(double to)
            {
                if (to <= from) return;
                var last = seen.Count - 1;
                var look = last >= 0 && to - from < Crack ? seen[last].Look : Top(laid, here, line, (from + to) / 2);
                if (isOnGround) look = look.On(_ground);
                if (last >= 0 && seen[last].Look.Is(look)) seen[last] = new PdfSpan { From = seen[last].From, To = to, Look = look };
                else seen.Add(new PdfSpan { From = from, To = to, Look = look });
                from = to;
            }
            for (var i = 0; i < ends.Length; i++)
            {
                _looking.GoOn();
                Until(ends[i]);
                if (double.IsNaN(whose[i])) continue;
                var which = (int)whose[i];
                if (which >= 0) here.Add(which);
                else here.Remove(~which);
            }
            Until(_side.Long);
            return seen;
        }

        /// <summary>Where on a line the masks let more or less through than before, as far as something is seen through them.</summary>
        private List<double> Turns(List<PdfSpan> laid, int line)
        {
            var masks = new Dictionary<PdfMask, (double from, double to)>();
            foreach (var span in laid)
                for (var group = span.Group; group != null && !group.IsPlain; group = group.Outer)
                    if (group.Mask != null)
                    {
                        var (from, to) = masks.TryGetValue(group.Mask, out var known) ? known : (span.From, span.To);
                        masks[group.Mask] = (Math.Min(from, span.From), Math.Max(to, span.To));
                    }
            return masks.SelectMany(one => Let(one.Key).Through[line].Select(let => let.From).Where(at => at > one.Value.from && at < one.Value.to)).ToList();
        }

        /// <summary>Which of a row of stretches, one after another, is the first that ends past there.</summary>
        public static int First(List<PdfSpan> line, double from)
        {
            int low = 0, high = line.Count - 1;
            while (low < high)
            {
                var middle = (low + high) / 2;
                if (line[middle].To <= from) low = middle + 1;
                else high = middle;
            }
            return low;
        }

        /// <summary>What is seen in one place of a line, where these are of all that was laid there, as if they lay on nothing.</summary>
        private PdfLook Top(List<PdfSpan> laid, SortedSet<int> here, int line, double along)
        {
            bool Hides(PdfSpan span) => span.Look.Hides && (span.Group == null || span.Group.IsPlain);
            if (here.Count == 0) return PdfLook.Nothing;
            if (Hides(laid[here.Max])) return laid[here.Max].Look;
            var over = new Stack<PdfSpan>();
            foreach (var which in here.Reverse())
            {
                _looking.GoOn();
                over.Push(laid[which]);
                if (Hides(laid[which])) break;
            }
            // From the bottom up; what is a part of something is laid on the rest of that, and all of it as one on the page. Its
            // colour may mix with those of all that lies under it: what lies beneath that something too.
            var open = new Stack<(PdfGroup group, PdfLook look, PdfLook beneath)>();
            open.Push((null, PdfLook.Nothing, PdfLook.Nothing));
            void Add(PdfLook look)
            {
                if (_mask != null && _mask.IsLight && look.Unsure) (look.Unsure, look.R) = (false, float.NaN); // then nobody can tell how light it is
                var (group, under, beneath) = open.Pop();
                var isAlone = group != null && group.Knocks;
                look = look.Mixed(look.Blend == PdfBlend.Normal || isAlone ? beneath : under.On(beneath));
                open.Push((group, isAlone ? look : look.On(under), beneath));
            }
            void Leave()
            {
                var (group, look, _) = open.Pop();
                var let = PdfLook.Paper;
                if (group.Mask != null)
                {
                    var through = Let(group.Mask).Through[line];
                    let = through[First(through, along)].Look;
                }
                Add(look.As(group, let));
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
                var (_, look, beneath) = open.Peek();
                open.Push((group, PdfLook.Nothing, group.IsApart ? PdfLook.Nothing : look.On(beneath)));
            }
            foreach (var span in over)
            {
                Enter(span.Group);
                Add(span.Look);
            }
            while (open.Count > 1) Leave();
            return open.Peek().look;
        }
    }
}
