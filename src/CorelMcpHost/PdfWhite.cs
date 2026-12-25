using System;
using System.Collections.Generic;
using System.Linq;

namespace CorelMcp.Host
{
    /// <summary>
    /// What is white on a page and set to print over what lies under it. It takes out only the inks its colour speaks of, so what has
    /// others stays there and is seen instead of it. On bare paper nothing is lost, and nor is it where there is nothing it leaves. The page
    /// is gone through twice: to find them, and to see what lies under each. The same of any other colour, which such inks make another.
    /// </summary>
    internal sealed class PdfWhites
    {
        /// <summary>So many of a page are looked at, each in so many rows, in so many stretches of each and so many places of these.</summary>
        private const int Most = 200, Rows = 5, Stretches = 3, Each = 3;

        /// <summary>So many places of one in all, with those where something small lies in it; such a one is looked for along so many of its sides.</summary>
        private const int MostPlaces = 100, Tries = 50;

        /// <summary>So many sides of what lies under them are gone through for all of a page's.</summary>
        private const long MostSides = 50000000;

        private sealed class White
        {
            public int Number;
            public PdfMark Mark;
            public string What;
            public Box Room;
            public Lazy<List<(List<PdfContour> contours, bool odd)>> Ways;

            /// <summary>The innermost of the groups it is in that are apart, or 0: only what lies in that one is under it.</summary>
            public int Apart;

            /// <summary>Places in it, and the inks that lie there.</summary>
            public readonly List<(Spot at, HashSet<string> inks)> Under = new List<(Spot at, HashSet<string> inks)>();
        }

        private readonly Looking _looking;
        private readonly List<White> _whites = new List<White>();
        private readonly List<string> _lost = new List<string>(), _rest = new List<string>(), _mixed = new List<string>();
        private int _count, _met, _again, _judged;
        private long _sides;

        public PdfWhites(Looking looking)
        {
            _looking = looking;
        }

        /// <summary>Whether there is anything the page is to be gone through again for.</summary>
        public bool IsAny => _whites.Count > 0;

        /// <summary>Those that aren't seen as white, in words. What wasn't looked at is taken to be as the others are.</summary>
        public IEnumerable<string> Lost => _lost.Count > 0 || _judged == 0 ? _lost.Concat(_rest) : _lost;

        /// <summary>Those of another colour that something shows through.</summary>
        public IEnumerable<string> Mixed => _mixed;

        /// <summary>One thing of the page, the first time.</summary>
        /// <param name="mark">What it is.</param>
        /// <param name="what">The same in words when it is on the page, set to overprint, and may not be; else null.</param>
        public void Find(PdfMark mark, string what)
        {
            if (mark.IsMask) return; // it isn't gone through again
            _count++;
            if (what == null) return;
            if (mark.IsTile || _whites.Count >= Most)
            {
                if (mark.IsLost) _rest.Add(what);
                return;
            }
            var apart = mark.Group;
            while (apart != null && !apart.IsApart) apart = apart.Outer;
            var white = new White { Number = _count, Mark = mark, What = what, Room = Round(mark), Apart = apart?.Number ?? 0, Ways = Late(mark) };
            white.Under.AddRange(Places(white).Select(at => (at, new HashSet<string>())));
            _whites.Add(white);
        }

        /// <summary>The same thing the second time.</summary>
        public void Take(PdfMark mark)
        {
            if (mark.IsMask) return;
            _again++;
            if (_met < _whites.Count && _whites[_met].Number == _again) Judge(_whites[_met++]);
            if (_met == _whites.Count || mark.What == "pattern" || !mark.IsSeen) return; // what a pattern is made of comes by itself
            var room = Round(mark);
            var ways = Late(mark);
            var inks = new Lazy<ILookup<bool, string>>(() =>
                mark.Ink.Speaks(mark.Parts, mark.Over, mark.OverMode).ToLookup(one => !(one.much <= Little), one => one.ink));
            for (var i = _met; i < _whites.Count && _sides <= MostSides; i++)
            {
                Step(1);
                if (Meets(room, _whites[i].Room) && IsIn(mark.Group, _whites[i].Apart)) Lay(mark, ways, inks.Value, _whites[i]);
            }
        }

        /// <summary>So much of an ink nobody sees.</summary>
        private const double Little = 0.02;

        private void Lay(PdfMark mark, Lazy<List<(List<PdfContour> contours, bool odd)>> ways, ILookup<bool, string> inks, White white)
        {
            var hides = ways.Value != null && !mark.Over && mark.Cover >= 1 && mark.Blend == PdfBlend.Normal &&
                        (mark.Photo == null || mark.Photo.Ink != null && mark.Photo.Mask == null);
            for (var group = mark.Group; (group?.Number ?? 0) != white.Apart; group = group.Outer)
                hides &= group.Cover >= 1 && group.Blend == PdfBlend.Normal && group.Mask == null;
            var isMet = false;
            var row = (y: double.NaN, lies: (List<(double from, double to)>)null);
            foreach (var (at, under) in white.Under)
            {
                if (!mark.Boxes.Any(box => box.Has(at))) continue;
                if (ways.Value != null && row.y != at.Y) row = (at.Y, Row(ways.Value, at.Y));
                if (ways.Value != null && !IsOn(row.lies, at.X)) continue;
                isMet = true;
                if (hides) under.Clear();
                else if (mark.Over) under.ExceptWith(inks[false]);
                under.UnionWith(inks[true]);
            }
            // What is too small for these places, or lies between them, gets one of its own.
            if (!isMet && inks[true].Any() && white.Under.Count < MostPlaces && Shared(mark, ways.Value, white) is Spot place)
                white.Under.Add((place, new HashSet<string>(inks[true])));
        }

        private void Judge(White white)
        {
            if (_sides > MostSides)
            {
                if (white.Mark.IsLost) _rest.Add(white.What);
                return;
            }
            var mark = white.Mark;
            if (mark.IsBare) _judged++;
            var taken = new HashSet<string>(mark.Ink.Speaks(mark.Parts, true, mark.OverMode).Select(one => one.ink));
            bool Stays(string ink) => !taken.Contains(PdfInk.Every) && !taken.Contains(ink) && (mark.IsBare || PdfInk.IsColour(ink));
            if (white.Under.Any(one => one.inks.Any(Stays))) (mark.IsBare ? _lost : _mixed).Add(white.What);
        }

        private static bool IsIn(PdfGroup group, int outer)
        {
            while (group != null && group.Number != outer) group = group.Outer;
            return (group?.Number ?? 0) == outer;
        }

        // ------------------------------------------------------------ where it is

        private void Step(int sides)
        {
            _sides += sides;
            _looking.GoOn(sides);
        }

        private static Box Round(PdfMark mark)
        {
            return Box.Of(mark.Boxes.SelectMany(box => new[] { new Spot(box.X0, box.Y0), new Spot(box.X1, box.Y1) }));
        }

        private static bool Meets(Box one, Box other)
        {
            return one.X0 < other.X1 && other.X0 < one.X1 && one.Y0 < other.Y1 && other.Y0 < one.Y1;
        }

        /// <summary>
        /// Its contours, and those of all that lets only a part of it be seen, once somebody asks; null for a text and a part of a pattern,
        /// which are somewhere in their boxes.
        /// </summary>
        private static Lazy<List<(List<PdfContour> contours, bool odd)>> Late(PdfMark mark)
        {
            return new Lazy<List<(List<PdfContour>, bool)>>(() =>
            {
                if (mark.IsTile || mark.Outline == null) return null;
                var ways = new List<(List<PdfContour>, bool)> { (mark.Outline(), mark.Odd) };
                for (var clip = mark.Clip; clip != null; clip = clip.Outer) ways.Add((clip.Path.Contours(), clip.Odd));
                return ways;
            });
        }

        /// <summary>Places all over it, each surely in it.</summary>
        private IEnumerable<Spot> Places(White white)
        {
            var (mark, ways) = (white.Mark, white.Ways.Value);
            var boxes = mark.Boxes.OrderByDescending(box => box.Width * box.Height).Take(Rows).ToList();
            if (ways == null) return boxes.SelectMany(box => Along(box.X0, box.X1, Rows).Select(x => new Spot(x, box.Middle.Y)));
            var found = new List<Spot>();
            foreach (var y in boxes.SelectMany(box => Along(box.Y0, box.Y1, Rows)))
            {
                var row = PdfLines.Shared(Row(ways, y), new List<(double, double)> { (mark.Frame.X0, mark.Frame.X1) });
                found.AddRange(row.OrderByDescending(one => one.to - one.from).Take(Stretches).SelectMany(one => Along(one.from, one.to, Each)).Select(x => new Spot(x, y)));
            }
            return found.Count > 0 ? found : boxes.Select(box => box.Middle);
        }

        /// <summary>The middles of so many parts of a stretch.</summary>
        private static IEnumerable<double> Along(double from, double to, int count)
        {
            return Enumerable.Range(0, count).Select(i => from + (i + 0.5) / count * (to - from));
        }

        /// <summary>The stretches as high as that which lie in all of those.</summary>
        private List<(double from, double to)> Row(List<(List<PdfContour> contours, bool odd)> ways, double y)
        {
            List<(double, double)> row = null;
            foreach (var (contours, odd) in ways)
            {
                List<double> up = new List<double>(), down = new List<double>();
                foreach (var spots in contours.Select(contour => contour.Spots))
                {
                    Step(spots.Length);
                    var before = spots[spots.Length - 1];
                    foreach (var here in spots)
                    {
                        if (before.Y <= y != here.Y <= y)
                            (here.Y > before.Y ? up : down).Add(before.X + (here.X - before.X) * (y - before.Y) / (here.Y - before.Y));
                        before = here;
                    }
                }
                var own = PdfLines.Inside(up, down, odd);
                row = row == null ? own : PdfLines.Shared(row, own);
            }
            return row;
        }

        private static bool IsOn(List<(double from, double to)> row, double x)
        {
            return row.Any(one => one.from <= x && x <= one.to);
        }

        /// <summary>A place where something lies in what is white: right beside one of its sides; null when none is found.</summary>
        private Spot? Shared(PdfMark mark, List<(List<PdfContour> contours, bool odd)> ways, White white)
        {
            bool Has(PdfMark one, List<(List<PdfContour> contours, bool odd)> own, Spot at) =>
                one.Boxes.Any(box => box.Has(at)) && (own == null || IsOn(Row(own, at.Y), at.X));
            if (ways == null)
                return mark.Boxes.Select(box => PdfPaint.Cut(box, white.Room)?.Middle).FirstOrDefault(at => at is Spot spot && Has(white.Mark, white.Ways.Value, spot));
            var tries = 0;
            foreach (var spots in ways.SelectMany(way => way.contours).Select(contour => contour.Spots))
            {
                Step(spots.Length);
                var from = spots[spots.Length - 1];
                foreach (var to in spots)
                {
                    if (from.To(to) > 0 && Within(from, to, white.Room) is Spot at && white.Mark.Boxes.Any(box => box.Has(at)))
                    {
                        if (++tries > Tries || _sides > MostSides) return null;
                        double off = Beside / from.To(to), dx = (from.Y - to.Y) * off, dy = (to.X - from.X) * off;
                        foreach (var spot in new[] { new Spot(at.X + dx, at.Y + dy), new Spot(at.X - dx, at.Y - dy) })
                            if (Has(mark, ways, spot) && Has(white.Mark, white.Ways.Value, spot)) return spot;
                    }
                    from = to;
                }
            }
            return null;
        }

        /// <summary>Points: so far beside a side a place in it is looked for.</summary>
        private const double Beside = 0.05;

        /// <summary>The middle of what of a side lies in a box; null: nothing does.</summary>
        private static Spot? Within(Spot a, Spot b, Box box)
        {
            double from = 0, to = 1;
            if (!Cuts(a.X, b.X - a.X, box.X0, box.X1, ref from, ref to) || !Cuts(a.Y, b.Y - a.Y, box.Y0, box.Y1, ref from, ref to)) return null;
            var at = (from + to) / 2;
            return new Spot(a.X + at * (b.X - a.X), a.Y + at * (b.Y - a.Y));
        }

        /// <summary>Leaves of a side only what lies between two lines; whether that is anything.</summary>
        private static bool Cuts(double at, double way, double least, double most, ref double from, ref double to)
        {
            if (way == 0) return at >= least && at <= most;
            from = Math.Max(from, Math.Min((least - at) / way, (most - at) / way));
            to = Math.Min(to, Math.Max((least - at) / way, (most - at) / way));
            return from <= to;
        }
    }
}
