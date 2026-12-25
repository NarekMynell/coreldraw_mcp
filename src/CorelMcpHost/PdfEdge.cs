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

        /// <summary>Any of these, where it is the edge of one of many things in a pattern that goes on past the cut line.</summary>
        Pattern,

        /// <summary>It goes on past the cut line and ends before the bleed does; and that for long, short of what was asked for.</summary>
        Stops, Short
    }

    /// <summary>One place of it, mm along the side from the left or the bottom, and how far past the cut line that is.</summary>
    internal sealed class PdfPlace
    {
        public PdfTrouble Kind;
        public double From, To;

        /// <summary>Where it is least and where it is most; below nothing: before the cut line.</summary>
        public double Past, Most;

        /// <summary>How much of it, from end to end, is really so, as far as that is sure; and how far past the cut line that was last.</summary>
        internal double Real, Last;
    }

    /// <summary>
    /// The things of a page by how large they are from the left to the right, and from below to above. Several of one size, one
    /// behind the other, are a pattern: where one of them ends is no matter of where the page is cut, as long as the next one follows.
    /// Several as large as the page that lie on each other, a hair aside, are none.
    /// </summary>
    internal sealed class PdfPatterns
    {
        /// <summary>
        /// In so many places one behind the other, so many mm apart; or in so many when none of them lies past where the page is
        /// cut: fewer may be a row of things put there, and what is thinner than so many tenths of a mm the lines of a table. Of
        /// more than so many no more is known.
        /// </summary>
        private const int Several = 3, Many = 5, Thin = 6, MostPlaces = 100, MostKinds = 10000;
        private const double Apart = 0.5;

        private sealed class Things
        {
            /// <summary>Where they begin, mm: one of those that begin in the same half mm. And where the first begins and the last ends.</summary>
            public readonly Dictionary<int, double> Places = new Dictionary<int, double>();
            public double First = double.MaxValue, Last = double.MinValue;

            /// <summary>From where one of them begins to where the next one does, mm, and in how many places they do.</summary>
            public double? Step;
            public int Count;
        }

        private readonly Dictionary<int, Things>[] _kinds = { new Dictionary<int, Things>(), new Dictionary<int, Things>() };

        /// <summary>One number for all things that are as large but for a hair: tenths of a mm.</summary>
        public static int Kind(double size)
        {
            return (int)Math.Min(1e9, Math.Round(size * 10));
        }

        public void Take(PdfMark mark)
        {
            if (mark.Photo != null || mark.Outline == null || mark.IsTile || !mark.IsSeen) return;
            foreach (var box in mark.Whole)
            {
                Take(_kinds[0], box.X0 * PdfPage.Mm, box.X1 * PdfPage.Mm);
                Take(_kinds[1], box.Y0 * PdfPage.Mm, box.Y1 * PdfPage.Mm);
            }
        }

        private static void Take(Dictionary<int, Things> kinds, double from, double to)
        {
            var kind = Kind(to - from);
            if (!kinds.TryGetValue(kind, out var things))
                if (kinds.Count < MostKinds) kinds[kind] = things = new Things();
                else return;
            if (things.Places.Count < MostPlaces) things.Places[(int)Math.Floor(from / Apart)] = from;
            (things.First, things.Last) = (Math.Min(things.First, from), Math.Max(things.Last, to));
        }

        /// <summary>
        /// From where one of a kind begins to where the next one does, mm, as it is seen from the left and the right (0) or from
        /// below and above (1); no number: it is no pattern. To be asked once everything is taken.
        /// </summary>
        public double Step(int way, int kind)
        {
            if (!_kinds[way].TryGetValue(kind, out var things)) return double.NaN;
            if (things.Step is double known) return known;
            double least = double.MaxValue, first = double.NaN, last = double.NaN;
            var count = 0;
            foreach (var at in Alike(way, kind).SelectMany(one => one.Places.Values).OrderBy(at => at))
            {
                if (at - last < Apart) continue;
                if (count++ > 0) least = Math.Min(least, at - last);
                else first = at;
                last = at;
            }
            things.Count = count;
            things.Step = count < Several || last - first < kind / 10.0 - Apart ? double.NaN : least;
            return things.Step.Value;
        }

        /// <summary>Whether that pattern would go on past what it is cut to: it does on either side, or there is much of it.</summary>
        public bool GoesOn(int way, int kind, double first, double last)
        {
            return kind >= Thin && _kinds[way][kind].Count >= Many ||
                   Alike(way, kind).Any(one => one.First < first - Apart || one.Last > last + Apart);
        }

        /// <summary>One a hair larger or smaller is of the same kind.</summary>
        private IEnumerable<Things> Alike(int way, int kind)
        {
            return new[] { kind - 1, kind, kind + 1 }.Where(_kinds[way].ContainsKey).Select(one => _kinds[way][one]);
        }
    }

    /// <summary>
    /// A side of a page: what is seen along lines beside its cut, whatever lies over what. A cut is never quite where it should
    /// be, so what is seen inside should go on past it. What runs aslant goes on a little aside from one line to the next; what
    /// ends along the cut doesn't go on at all.
    /// </summary>
    internal sealed class PdfEdge
    {
        /// <summary>
        /// From one line to the next an edge may shift by so many times what is between them: 3 degrees beside the cut, 10
        /// farther out. One that shifts more runs along it.
        /// </summary>
        private const double Aslant = 19, AslantFar = 5.7;

        /// <summary>
        /// From this length on a place is told, and two with less between them are one, mm. Where two pictures meet and one is uneven
        /// there, a square of them may differ by chance: that counts only so much.
        /// </summary>
        private const double Long = 1, Between = 2, Chance = 0.25;

        /// <summary>
        /// Where a bend only touches a line, nothing of it ends there: a circle that comes to the cut is a circle by the cut. Only
        /// what goes along the line for so long, mm, as one of nearly 200 mm to its middle does, is as good as straight.
        /// </summary>
        private const double LongBend = 20;

        /// <summary>How far past the cut line print shops ask for as a rule, mm.</summary>
        public const double Usual = 3;

        /// <summary>
        /// What goes past the cut should go out to the bleed's edge: as far as was asked for, or, when the file alone says that it has
        /// a bleed, as far as is usual, but for so much. It is wrong when so much of it, mm, ends as far out.
        /// </summary>
        private const double Enough = 0.2, LongShort = 10;

        /// <summary>What ends this near the cut line, mm, was put there; and one farther out than that lies past it.</summary>
        private const double There = 0.05, Past = 0.5;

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

        private readonly PdfSide _side;
        private readonly PdfLines _lines;
        private readonly PdfPatterns _patterns;
        private readonly Looking _looking;

        /// <summary>The bleed that was asked for, mm; how far what goes past the cut has to go, when anything says so.</summary>
        private readonly double? _asked, _enough;

        /// <summary>Where a picture turns white by the cut, how far past it, what the picture looks like by itself, and how dark it is before.</summary>
        private struct Faded
        {
            public double From, To, Past, Full;
            public PdfLook Look;

            /// <summary>The next line, half a mm past the cut at least, and how dark the picture is there.</summary>
            public int Next;
            public double Dark;
        }

        private readonly List<Faded> _faded = new List<Faded>();

        public PdfEdge(int number, PdfPage page, PdfPatterns patterns, double? asked, Looking looking)
        {
            _side = new PdfSide(number, page);
            _lines = new PdfLines(_side, looking);
            _patterns = patterns;
            _looking = looking;
            _asked = asked;
            _enough = asked ?? (page.Bled ? Math.Min(Usual, _side.Bleed) : (double?)null);
        }

        // ------------------------------------------------------------ what is painted

        /// <summary>One thing the page paints, over all that came before it.</summary>
        public void Take(PdfMark mark)
        {
            if (!_lines.Has(mark) || mark.IsLost) return;
            if (mark.What == "line" && mark.Ink.Kind == "spot" && mark.Width * PdfPage.Mm <= Guide) return;

            var (look, on) = _lines.Take(mark);
            if (_side.Near > 0 && mark.Photo?.Colours != null && mark.Photo.Ink != null)
                foreach (var (from, to) in on[0]) Within(mark, look, on, from, to);
        }

        /// <summary>
        /// Looks in a picture for where its ground turns white by the cut. Only the means of its squares are known, but the one
        /// it ends in is as light as much of it is white.
        /// </summary>
        private void Within(PdfMark mark, PdfLook look, List<(double from, double to)>[] on, double from, double to)
        {
            var photo = mark.Photo.Colours;
            var aside = _side.To;
            double square = photo.Reach(mark.At.A * aside.B + mark.At.B * aside.D, mark.At.C * aside.B + mark.At.D * aside.D);
            double step = Math.Max(square / 16, 0.01), nearest = _side.Depths[0];
            // How dark it is there, 0 to 1; no number: the picture doesn't reach so far, or hides itself there.
            double Dark(double along, double past)
            {
                _looking.GoOn();
                if (!(aside.Back(new Spot(along, past)) is Spot page && mark.At.Back(page) is Spot place) ||
                    place.X < 0 || place.X > 1 || place.Y < 0 || place.Y > 1 || mark.Photo.Mask?.Covers(place) < PdfPicture.Least) return double.NaN;
                var at = photo.At(place);
                return 1 - Math.Min(photo.Means[at], Math.Min(photo.Means[at + 1], photo.Means[at + 2])) / 255.0;
            }
            var count = (int)Math.Ceiling((to - from) / Often);
            for (var i = 0; i < count; i++)
            {
                double a = from + (to - from) * i / count, b = from + (to - from) * (i + 1) / count, along = (a + b) / 2, past = _side.Bleed;
                while (past > nearest && double.IsNaN(Dark(along, past))) past -= step;
                if (!(Dark(along, past) <= White)) continue; // it isn't its own white that lies there
                while (past > nearest && Dark(along, past) <= White) past -= step;
                for (var part = step / 2; part > step / 100; part /= 2) // to where the square begins, a hair before it
                    if (Dark(along, past + part) > White) past += part;
                double last = Dark(along, past - square / 2), full = Dark(along, past - 1.5 * square), before = Dark(along, past - 2.5 * square);
                past -= square * Math.Max(0, 1 - last / full);
                if (!(last > White && full >= Ground && full >= Fades * before && past >= nearest)) continue;
                // Unless a frame cuts it off there: then its own white isn't seen.
                var white = Array.FindLastIndex(_side.Depths, depth => depth > past && depth <= Math.Max(past + square, past + Often));
                if (white < 0 || !on[white].Any(one => one.from <= along && one.to >= along)) continue;
                var next = Math.Max(Array.FindIndex(_side.Depths, depth => depth > past), _side.Near - 1);
                _faded.Add(new Faded { From = a, To = b, Past = past, Look = look, Full = full, Next = next, Dark = Dark(along, _side.Depths[next]) });
            }
        }

        // ------------------------------------------------------------ what doesn't go on

        /// <summary>Where what is seen on one line doesn't go on on the next, straight on or aslant.</summary>
        private IEnumerable<(double from, double to, PdfLook here, PdfLook next)> Breaks(List<PdfSpan> line, List<PdfSpan> next, double aside)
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
        private bool GoesOn(PdfLook look, List<PdfSpan> next, int at, double from, double to, double aside)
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

        /// <summary>
        /// Something that breaks off between two lines: where, how far past the cut, whether paper follows; and how sure it is that
        /// this is a pattern's edge (<see cref="Follows"/>).
        /// </summary>
        private struct Break
        {
            public double From, To, Past;
            public bool IsEnd, IsUnsure;
            public int Pattern, Line;

            /// <summary>What breaks off, and what follows.</summary>
            public PdfLook Here, Next;

            /// <summary>Nobody can tell whether what follows looks the same.</summary>
            public bool IsUntold => PdfLook.Alike(Here, Next) == 0;

            /// <summary>Of neither side of it the colour is one that nobody knows: where it is, nothing may be seen at all.</summary>
            public bool AreKnown => Here.IsKnown && Next.IsKnown;

            /// <summary>How much of it counts.</summary>
            public double Counts => PdfLook.AreTwoPictures(Here, Next) && (Here.IsUneven || Next.IsUneven) ? Chance : 1;

            /// <summary>
            /// Something thin lies between what is seen on both sides and is alike; or these two meet in it, pictures that are
            /// alike there only for being rough.
            /// </summary>
            public bool IsThin(PdfLook inside, PdfLook past) =>
                !(PdfLook.AreOne(Here, inside) && PdfLook.AreOne(Next, past)) || PdfLook.Alike(inside.Even, past.Even) == 1;

            /// <summary>Most of what follows as far as the bleed goes is paper: whatever else lies there is no more of this.</summary>
            public bool IsLast;
        }

        /// <summary>
        /// The stretches where something breaks off between two lines: there where paper follows, the farthest out of these, and
        /// where no pattern does. Or only where paper follows, the first after which there is no more than a thing or two.
        /// </summary>
        private IEnumerable<Break> Broken(List<PdfSpan>[] seen, int first, int last, double aslant, bool ends = false)
        {
            List<Break> breaks = new List<Break>(), touched = new List<Break>();
            for (var line = first; line < last; line++)
            {
                List<(double from, double to)> bends = null, sure = null, perhaps = null;
                double past = 0;
                foreach (var (from, to, here, next) in Breaks(seen[line], seen[line + 1], aslant * (_side.Depths[line + 1] - _side.Depths[line])))
                {
                    var isEnd = next.IsPaper && !here.IsPaper && !here.Unsure;
                    if (!isEnd && ends) continue;
                    if (bends == null)
                    {
                        past = _lines.Exactly(line);
                        bends = _lines.Bends(line);
                        sure = _lines.Straight(line, (kind, begins) => Follows(kind, begins, past) == 2);
                        perhaps = _lines.Straight(line, (kind, begins) => Follows(kind, begins, past) == 1);
                    }
                    foreach (var (a, b, isBent) in Parted(from, to, bends))
                        foreach (var (c, d, isSure) in Parted(a, b, sure))
                            foreach (var (e, f, isOne) in Parted(c, d, perhaps))
                                foreach (var (g, h, isLast) in ends ? Emptied(seen, line, e, f) : new[] { (e, f, false) })
                                    (isBent ? touched : breaks).Add(new Break
                                    {
                                        From = g, To = h, Past = past, IsEnd = isEnd, IsUnsure = here.Unsure || next.Unsure,
                                        Pattern = isSure ? 2 : isOne ? 1 : 0, IsLast = isLast, Here = here, Next = next, Line = line
                                    });
                }
            }
            breaks.AddRange(Lasting(touched));
            breaks = Hidden(seen, first, last).Concat(
                breaks.OrderBy(one => one.Pattern == 0).ThenBy(one => one.IsEnd).ThenBy(one => one.IsLast ? 1000 - one.Past : one.Past)).ToList();
            // Each in a colour that says which it is; none of them is the paper's.
            var laid = breaks.Select((one, i) => new PdfSpan { From = one.From, To = one.To, Look = new PdfLook { R = i, Cover = 1, Part = 1 } }).ToList();
            foreach (var span in _lines.Seen(laid))
            {
                if (span.Look.IsPaper) continue;
                var one = breaks[(int)span.Look.R];
                (one.From, one.To) = (span.From, span.To);
                yield return one;
            }
        }

        /// <summary>
        /// Where something ends on the last line but one before a picture turns white: nobody saw that in the dark of the picture,
        /// and that this turns white is no end by itself.
        /// </summary>
        private IEnumerable<Break> Hidden(List<PdfSpan>[] seen, int first, int last)
        {
            foreach (var one in _faded)
            {
                var line = Array.FindLastIndex(_side.Depths, depth => depth <= one.Past + PdfLines.Crack);
                if (line < Math.Max(first, 1) || line >= last) continue;
                foreach (var (a, b, here) in Along(seen[line - 1], one.From, one.To).Where(part => !PdfLook.AreOne(part.look, one.Look)))
                    foreach (var (c, d, _) in Along(seen[line], a, b).Where(part => PdfLook.AreOne(part.look, one.Look)))
                        foreach (var (e, f, next) in Along(seen[one.Next], c, d))
                            if (PdfLook.AreOne(next, one.Look) && next.IsPaper && here.Dark >= one.Full - Ground && PdfLook.Alike(here, next) < 1)
                                foreach (var (from, to, isBent) in Parted(e, f, _lines.Bends(line - 1)))
                                    if (!isBent) yield return new Break { From = from, To = to, Past = one.Past, IsEnd = true };
            }
        }

        /// <summary>A stretch in parts, and whether of the lines after that one at least half are bare in each.</summary>
        private IEnumerable<(double from, double to, bool isEmpty)> Emptied(List<PdfSpan>[] seen, int line, double from, double to)
        {
            var parts = new List<(double from, double to, int bare)> { (from, to, 0) };
            for (var next = line + 1; next < seen.Length; next++)
            {
                var finer = new List<(double from, double to, int bare)>();
                foreach (var part in parts)
                    foreach (var (a, b, look) in Along(seen[next], part.from, part.to))
                    {
                        _looking.GoOn();
                        var bare = part.bare + (look.IsPaper ? 1 : 0);
                        var last = finer.Count - 1;
                        if (last >= 0 && finer[last].bare == bare) finer[last] = (finer[last].from, b, bare);
                        else finer.Add((a, b, bare));
                    }
                parts = finer;
            }
            return parts.Select(part => (part.from, part.to, 2 * part.bare >= seen.Length - 1 - line));
        }

        /// <summary>
        /// Whether a thing of a pattern that begins and ends so far past the cut is followed by the next one: 2 yes, one like it
        /// lies farther out; 1 perhaps, for as they lie the next one would begin only past the bleed; 0 no, or it is no pattern.
        /// </summary>
        private int Follows(int kind, double begins, double past)
        {
            var way = _side.Number / 2;
            double step = _patterns.Step(way, kind), last = _side.Depths[_side.Depths.Length - 1];
            if (double.IsNaN(step)) return 0;
            if (_lines.Farthest(kind) > Math.Min(past + Past, last)) return 2;
            return Math.Abs(past) > There && begins + step > last && _patterns.GoesOn(way, kind, _side.First, _side.Last) ? 1 : 0;
        }

        /// <summary>A stretch in parts: those that lie in some others, and those that don't.</summary>
        private static IEnumerable<(double from, double to, bool isIn)> Parted(double from, double to, List<(double from, double to)> others)
        {
            foreach (var other in others)
            {
                if (other.to <= from) continue;
                if (other.from >= to) break;
                if (other.from - from > PdfLines.Crack) yield return (from, other.from, false);
                yield return (Math.Max(from, other.from), Math.Min(to, other.to), true);
                from = other.to;
            }
            if (to - from > PdfLines.Crack) yield return (from, to, false);
        }

        /// <summary>Of the places where bends touch a line those that go along it for long, one with the others beside it.</summary>
        private static IEnumerable<Break> Lasting(List<Break> touched)
        {
            touched = touched.OrderBy(one => one.From).ToList();
            for (var i = 0; i < touched.Count;)
            {
                var first = i;
                double to = touched[i].From, real = 0;
                for (; i < touched.Count && touched[i].From - to <= Between; i++)
                {
                    real += Math.Max(0, touched[i].To - Math.Max(to, touched[i].From));
                    to = Math.Max(to, touched[i].To);
                }
                if (real <= LongBend) continue;
                foreach (var one in touched.GetRange(first, i - first)) yield return one;
            }
        }

        // ------------------------------------------------------------ what is told

        /// <summary>Stretches put together to the places they are told as.</summary>
        private sealed class Joined
        {
            private readonly List<PdfPlace> _open = new List<PdfPlace>();
            public readonly List<PdfPlace> Places = new List<PdfPlace>();

            /// <summary>One more; it goes on with one of its kind that ended just before and is as far past the cut, but for so much.</summary>
            public void Add(PdfTrouble kind, double from, double to, double past, double farther = double.MaxValue, double counts = 1)
            {
                _open.RemoveAll(one => from - one.To > Between);
                var place = _open.Where(one => one.Kind == kind && Math.Abs(past - one.Last) <= farther).OrderBy(one => Math.Abs(past - one.Last)).FirstOrDefault();
                if (place == null)
                {
                    place = new PdfPlace { Kind = kind, From = from, To = from, Past = past, Most = past };
                    _open.Add(place);
                    Places.Add(place);
                }
                place.Real += Math.Max(0, to - Math.Max(from, place.To)) * counts;
                place.To = Math.Max(place.To, to);
                (place.Past, place.Most, place.Last) = (Math.Min(place.Past, past), Math.Max(place.Most, past), past);
            }
        }

        /// <summary>Something is printed past the cut line here; known once its places are asked for.</summary>
        public bool Passes { get; private set; }

        /// <summary>All that a print shop would call about here, once everything is painted.</summary>
        public List<PdfPlace> Places()
        {
            var seen = _lines.Seen();
            Joined told = new Joined(), within = new Joined();
            if (_side.Near == 0)
            {
                foreach (var span in seen[0])
                    if (!span.Look.IsPaper && !span.Look.Unsure) told.Add(PdfTrouble.Bare, span.From, span.To, 0);
                return told.Places.Where(place => place.Real > Long).ToList();
            }

            // By the cut: what is seen half a mm inside it, and half a mm past it.
            var depths = _side.Depths;
            List<PdfSpan> inside = seen[0], past = seen[_side.Near - 1], last = seen[seen.Length - 1];
            Passes = past.Where(span => !span.Look.IsPaper).Sum(span => span.To - span.From) > Long;
            foreach (var broken in Broken(seen, 0, _side.Near - 1, Aslant))
                foreach (var (a, b, one) in Along(inside, broken.From, broken.To))
                    foreach (var (c, d, other) in Along(past, a, b))
                    {
                        var alike = PdfLook.Alike(one, other);
                        var isUntold = broken.IsUntold && (alike == 1 ? !broken.AreKnown : Turns(one, broken.Here, seen, 0, broken.Line, c, d) ||
                                                           Turns(other, broken.Next, seen, _side.Near - 1, broken.Line + 1, c, d));
                        told.Add(broken.Pattern > 0 ? PdfTrouble.Pattern : alike == 0 || broken.IsUnsure || isUntold ? PdfTrouble.MayChange
                            : alike == 1 && broken.IsThin(one, other) ? PdfTrouble.Line : other.IsPaper ? PdfTrouble.Ends : PdfTrouble.Changes,
                            c, d, broken.Past, counts: broken.Counts);
                    }
            // Farther out: what ends of all that went on past the cut, with nothing after it. A mark for the press begins there. What
            // ends aslant ends a line farther each time, or two when a contour does.
            var farther = 1.5 * (depths[depths.Length - 1] - depths[depths.Length - 2]);
            foreach (var broken in Broken(seen, _side.Near - 1, seen.Length - 1, AslantFar, true).Where(one => one.Pattern < 2))
                foreach (var (a, b, look) in Along(past, broken.From, broken.To))
                    if (!look.IsPaper)
                        foreach (var (c, d, after) in Along(last, a, b))
                            if (after.IsPaper) told.Add(broken.Pattern == 0 ? PdfTrouble.Short : PdfTrouble.Stops, c, d, broken.Past, farther);
            // In a picture, where it is seen, or something as dark, and its white past it: nothing darker lies over that or shows through.
            foreach (var one in _faded.OrderBy(one => one.From))
                foreach (var (a, b, look) in Along(inside, one.From, one.To))
                    if ((PdfLook.AreOne(look, one.Look) || look.Dark >= one.Full - Ground) && Along(last, a, b).All(other => other.look.IsPaper) &&
                        Along(seen[one.Next], a, b).Sum(other => (other.to - other.from) * other.look.Dark) <= (b - a) * (one.Dark + Ground))
                        within.Add(one.Past < -depths[0] ? PdfTrouble.Ends : PdfTrouble.Short, a, b, one.Past, Even);
            bool AreAsFar(PdfPlace one, PdfPlace other) => one.Past <= other.Most + Enough && other.Past <= one.Most + Enough;
            var places = within.Places.Where(place => place.Real > Math.Max(LongInPicture, Whole * (place.To - place.From))).ToList();
            places.AddRange(told.Places.Where(place => place.Real > Long && !places.Any(one =>
                one.Kind == place.Kind && one.From <= place.From && one.To >= place.To && AreAsFar(one, place))).ToList());
            // What falls short of the bleed is wrong only where enough of it does, all as far out; what falls short of nothing isn't told.
            bool IsStop(PdfPlace place) => place.Kind == PdfTrouble.Short || place.Kind == PdfTrouble.Stops;
            places.RemoveAll(place => IsStop(place) && place.Past >= _asked - Enough);
            var shorts = places.Where(place => place.Kind == PdfTrouble.Short).ToList();
            foreach (var place in shorts.Where(one => !(one.Past < _enough - Enough) || shorts.Where(other => AreAsFar(one, other))
                         .Sum(other => other.Real) < LongShort - PdfLines.Crack).ToList()) place.Kind = PdfTrouble.Stops;
            return places.OrderBy(place => place.From).ToList();
        }

        /// <summary>Whether what is seen on one line is another thing on that one only because an edge runs aslant between them.</summary>
        private bool Turns(PdfLook look, PdfLook other, List<PdfSpan>[] seen, int line, int next, double from, double to)
        {
            return PdfLook.Alike(look, other) < 1 &&
                   GoesOn(look, seen[next], PdfLines.First(seen[next], from), from, to, Aslant * Math.Abs(_side.Depths[next] - _side.Depths[line]));
        }

        /// <summary>The parts of a stretch, each with what is seen there.</summary>
        private static IEnumerable<(double from, double to, PdfLook look)> Along(List<PdfSpan> line, double from, double to)
        {
            for (var i = PdfLines.First(line, from); i < line.Count && line[i].From < to; i++)
                if (Math.Min(to, line[i].To) > Math.Max(from, line[i].From))
                    yield return (Math.Max(from, line[i].From), Math.Min(to, line[i].To), line[i].Look);
        }
    }
}
