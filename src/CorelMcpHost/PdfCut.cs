using System;
using System.Collections.Generic;
using System.Linq;

namespace CorelMcp.Host
{
    /// <summary>
    /// The lines on a page that a plotter or a die cuts along, drawn in an ink that is called so (CutContour, Dieline). Such a cut is
    /// no truer than the page's own: what is seen inside a line has to go on past it. The page is gone through twice, to find them and
    /// to see what lies on both sides of each, in places all along it.
    /// </summary>
    internal sealed class PdfCuts
    {
        /// <summary>How far inside a line it is looked, and how far past it, mm; a ground drawn on by a mm, that comes a hair short, does.</summary>
        private static readonly double[] Depths = { -0.4, 0.95 };

        /// <summary>
        /// So far from one place to the next along a line, mm, but no more places than that on a page, nor fewer than that on a line;
        /// each is a piece so long. What is smaller than so much isn't looked at.
        /// </summary>
        private const double Step = 1.5, Piece = 0.4, Small = 3;
        private const int Most = 1500, Least = 8;

        /// <summary>
        /// Something is wrong where for so many mm, or for half of the line when that is less, and in so many places at least one after
        /// another, the same lies past it, and something else inside.
        /// </summary>
        private const double Long = 10;
        private const int Several = 4;

        /// <summary>So many sides of what lies by them are gone through for all of a page's.</summary>
        private const long MostSides = 50000000;

        private sealed class Cut
        {
            public string What;
            public Spot[] Spots;
            public double Length;
            public Box Room;

            /// <summary>From one place to the next, mm; and what is seen there. One on the page's own cut is none.</summary>
            public double Step;
            public PdfLines[] Places;
        }

        private readonly PdfPage _page;
        private readonly Looking _looking;
        private readonly List<Cut> _cuts = new List<Cut>();
        private long _sides;

        public PdfCuts(PdfPage page, Looking looking)
        {
            _page = page;
            _looking = looking;
        }

        /// <summary>Whether there is anything the page is to be gone through again for.</summary>
        public bool IsAny => _cuts.Count > 0;

        /// <summary>There is so much round them that it wasn't looked at.</summary>
        public bool IsTooMuch => _sides > MostSides;

        /// <summary>One line for a plotter or a die, the first time; and how each contour of it is told.</summary>
        public void Find(PdfMark mark, Func<Box, string> what)
        {
            if (mark.IsTile || !mark.Ink.IsCut) return;
            foreach (var ring in mark.Path.Rings())
            {
                var box = Box.Of(ring.Spots);
                if (Math.Min(box.Width, box.Height) * PdfPage.Mm < Small || !_page.Trim.Has(box.Middle)) continue;
                var called = what(box);
                if (_cuts.Any(cut => cut.What == called)) continue; // the same line, drawn twice
                var length = ring.Spots.Select((spot, i) => ring.Spots[(i + ring.Spots.Length - 1) % ring.Spots.Length].To(spot)).Sum();
                _looking.Put(_cuts, new Cut { What = called, Spots = ring.Spots, Length = length }, 100);
            }
        }

        /// <summary>To be told once all of them are found.</summary>
        public void Begin()
        {
            // Of more lines than there are places for some are looked at, one in so many.
            var every = (int)Math.Ceiling(_cuts.Count * (double)Least / Most);
            if (every > 1) _cuts.RemoveAll(cut => _cuts.IndexOf(cut) % every != 0);
            double Wanted(Cut cut) => Math.Max(Least, cut.Length * PdfPage.Mm / Step);
            var share = Math.Min(1, (Most - Least * _cuts.Count) / Math.Max(1, _cuts.Sum(Wanted)));
            var number = 4;
            foreach (var cut in _cuts)
            {
                var count = Math.Max(Least, (int)(Wanted(cut) * share));
                cut.Step = cut.Length * PdfPage.Mm / count;
                // On the left of a way that goes round with the clock lies what is outside.
                var isLeft = cut.Spots.Select((spot, i) => Area(cut.Spots[(i + cut.Spots.Length - 1) % cut.Spots.Length], spot)).Sum() < 0;
                cut.Places = Pieces(cut, count).Select(piece => Place(number++, piece.from, piece.to, isLeft)).ToArray();
                double by = 2 / PdfPage.Mm;
                var box = Box.Of(cut.Spots);
                cut.Room = new Box { X0 = box.X0 - by, Y0 = box.Y0 - by, X1 = box.X1 + by, Y1 = box.Y1 + by };
            }
        }

        private static double Area(Spot one, Spot other)
        {
            return one.X * other.Y - other.X * one.Y;
        }

        private PdfLines Place(int number, Spot from, Spot to, bool isLeft)
        {
            if (from.Equals(to)) return null;
            var side = new PdfSide(number, from, to, isLeft, Depths);
            return side.To.Back(new Spot(side.Long / 2, Depths[1])) is Spot past && _page.Trim.Has(past) ? new PdfLines(side, _looking) : null;
        }

        /// <summary>So many short pieces of a contour, as far from one another.</summary>
        private IEnumerable<(Spot from, Spot to)> Pieces(Cut cut, int count)
        {
            var spots = cut.Spots;
            double begun = 0, half = Piece / 2 / PdfPage.Mm;
            var ends = new List<Spot>();
            // Where each begins and ends, one after another along the contour.
            var places = Enumerable.Range(0, count).SelectMany(i => new[] { (i + 0.5) / count * cut.Length - half, (i + 0.5) / count * cut.Length + half })
                .Select((far, i) => (far: Math.Max(0, Math.Min(cut.Length, far)), i)).OrderBy(one => one.far).ToList();
            var found = new Spot[places.Count];
            var next = 0;
            for (var i = 0; i < spots.Length && next < places.Count; i++)
            {
                _looking.GoOn();
                Spot from = spots[(i + spots.Length - 1) % spots.Length], to = spots[i];
                var far = from.To(to);
                for (; next < places.Count && (places[next].far <= begun + far || i == spots.Length - 1); next++)
                {
                    var part = far > 0 ? Math.Min(1, (places[next].far - begun) / far) : 0;
                    found[places[next].i] = new Spot(from.X + part * (to.X - from.X), from.Y + part * (to.Y - from.Y));
                }
                begun += far;
            }
            return Enumerable.Range(0, count).Select(i => (found[2 * i], found[2 * i + 1]));
        }

        /// <summary>One thing of the page the second time; no line for a plotter.</summary>
        public void Take(PdfMark mark)
        {
            if (mark.IsMask || mark.IsTile || mark.IsLost || mark.Outline == null || !mark.IsSeen) return;
            foreach (var cut in _cuts)
            {
                _looking.GoOn();
                if (!mark.Boxes.Any(box => box.X0 < cut.Room.X1 && cut.Room.X0 < box.X1 && box.Y0 < cut.Room.Y1 && cut.Room.Y0 < box.Y1)) continue;
                foreach (var place in cut.Places)
                {
                    if (place == null || IsTooMuch || !place.Has(mark)) continue;
                    _sides += mark.Outline().Sum(contour => (long)contour.Spots.Length);
                    place.Take(mark);
                }
            }
        }

        /// <summary>Those by which what is seen inside doesn't go on, in words.</summary>
        public IEnumerable<string> Bad()
        {
            return IsTooMuch ? Enumerable.Empty<string>() : _cuts.Where(IsBad).Select(cut => cut.What);
        }

        private static bool IsBad(Cut cut)
        {
            var seen = cut.Places.Select(place => place?.Middle()).ToArray();
            bool IsOff(PdfLook[] looks) => looks != null && PdfLook.Alike(looks[0], looks[1]) < 0;
            // From a place on where nothing is wrong, or where the same goes on all round.
            var first = Math.Max(0, Array.FindIndex(seen, looks => !IsOff(looks)));
            var least = Math.Max(Several, Math.Min(Long, cut.Length * PdfPage.Mm / 2) / cut.Step);
            var count = 0;
            PdfLook past = default;
            for (var i = 0; i < seen.Length; i++)
            {
                var here = seen[(first + i) % seen.Length];
                if (!IsOff(here)) count = 0;
                else if (count > 0 && PdfLook.Alike(past, here[1]) == 1) count++;
                else (count, past) = (1, here[1]);
                if (count >= least - 1e-6) return true;
            }
            return false;
        }
    }
}
