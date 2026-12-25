using System;
using System.Collections.Generic;
using System.Linq;

namespace CorelMcp.Host
{
    /// <summary>
    /// Whether how much ink there is on a page can't be told of each thing by itself: where one may lay ink on ink, or has much of it
    /// and is seen only in part. Where that is, and whether it can come to too much.
    /// </summary>
    internal sealed class PdfOver
    {
        /// <summary>What is smaller than this, mm, dries all the same; and on a page with more things than that nothing is added up.</summary>
        private const double Least = 3;
        private const int MostThings = 200000;

        /// <summary>The most there is of each of the four inks: of anything that hides what lies under it, and of all the rest together.</summary>
        private readonly double[] _own = new double[4], _more = new double[4];
        private readonly Box _trim;
        private readonly double _much;
        private int _things;

        /// <param name="page">The page.</param>
        /// <param name="much">What is too much, %.</param>
        public PdfOver(PdfPage page, double much)
        {
            _trim = page.Trim;
            _much = much;
        }

        /// <summary>All of the page where it may be; null: nowhere.</summary>
        public Box? Room { get; private set; }

        /// <summary>Whether too much, and more than there is somewhere else, may come together there.</summary>
        public bool Is(double known)
        {
            return Room != null && _own.Select((one, i) => Math.Min(1, one + _more[i])).Sum() * 100 > Math.Max(_much, known);
        }

        public bool IsTooMuch => _things > MostThings;

        public void Take(PdfMark mark)
        {
            if (mark.IsMask || mark.IsTile || mark.Outline == null || !mark.IsSeen) return;
            _things++;
            var inks = new float[4];
            mark.Ink.Press(mark.Parts, inks);
            var isLaid = IsLaid(mark, inks);
            // What it leaves of the others it darkens too, by what they are themselves.
            var leaves = inks.Select(ink => mark.Blend != PdfBlend.Normal && Leaves(mark, ink)).ToArray();
            // Of a picture or a gradient it is known how much ink there is at most, not of which.
            var most = mark.Photo?.Ink != null ? mark.Photo.MostInk : mark.Shade?.MostInk;
            for (var i = 0; i < 4; i++)
                if (float.IsNaN(inks[i])) inks[i] = 0;
                else if (most is double all) inks[i] = mark.Ink.Kind == "gray" ? i / 3 : mark.Ink.IsInks ? (float)all / 100 : 0;
            if (isLaid || mark.Stays < 1 && (most ?? inks.Sum() * 100) > _much)
            {
                var large = mark.Boxes.Select(box => PdfPaint.Cut(box, _trim)).OfType<Box>()
                    .Where(box => Math.Min(box.Width, box.Height) * PdfPage.Mm >= Least).ToList();
                if (large.Count == 0) return;
                if (Room is Box room) large.Add(room);
                Room = Box.Of(large.SelectMany(box => new[] { new Spot(box.X0, box.Y0), new Spot(box.X1, box.Y1) }));
            }
            for (var i = 0; i < 4; i++)
                if (isLaid) _more[i] += leaves[i] ? 1 : inks[i];
                else _own[i] = Math.Max(_own[i], inks[i]);
        }

        /// <summary>Whether it leaves ink that lies under it, and adds its own.</summary>
        private static bool IsLaid(PdfMark mark, float[] inks)
        {
            if (Darkens(mark.Blend) || mark.Over && Enumerable.Range(0, 4).Any(i => Leaves(mark, inks[i]))) return true;
            for (var group = mark.Group; group != null; group = group.Outer)
                if (Darkens(group.Blend)) return true;
            return false;
        }

        private static bool Darkens(PdfBlend way)
        {
            return way == PdfBlend.Multiply || way == PdfBlend.Darken || way == PdfBlend.ColorBurn || way == PdfBlend.Overlay ||
                   way == PdfBlend.HardLight || way == PdfBlend.SoftLight;
        }

        /// <summary>
        /// Whether something that is set to print over what lies under it leaves one of the four inks there as it is, of which it has so
        /// much: one it says nothing of; and in one of the two ways to do that also one it has nothing of, unless it is a picture or a
        /// gradient, or its colours go by a profile.
        /// </summary>
        public static bool Leaves(PdfMark mark, float ink)
        {
            return mark.Over && (float.IsNaN(ink) || ink <= 0 && mark.OverMode == 1 && mark.Ink == PdfInk.Cmyk && mark.Parts != null);
        }
    }

    /// <summary>
    /// How much ink comes together where things are printed over one another: in places all over a part of the page each thing is laid
    /// as a press lays it, in its four inks. What nobody can tell counts as none, so there may be more ink than is told, never less.
    /// Letters are passed over. The same for a mask, in three lights: how much it lets through in each place.
    /// </summary>
    internal sealed class PdfSum
    {
        /// <summary>The places are so far apart, mm, and farther where there would be more of them than that.</summary>
        private const double Step = 1;
        private const int MostPlaces = 40000;

        /// <summary>So often something is laid in one of them at most: a page on which more lies one over the other is given up.</summary>
        private const long MostLaid = 50000000;

        /// <summary>What so many clips and masks let through is kept for the next thing that is seen through them.</summary>
        private const int MostClips = 1000, MostMasks = 50;

        /// <summary>What is put together by itself, place by place: its inks, how much it hides of what lies under it, and where there is any of it.</summary>
        private sealed class Layer
        {
            public PdfGroup Group;
            public float[] Inks, Hides;
            public int Left, Right, Low, High;

            public void Clear()
            {
                (Left, Right, Low, High) = (int.MaxValue, -1, int.MaxValue, -1);
            }
        }

        /// <summary>How much a mask lets through in a part of the places, from a first row and column on; no number: nobody can tell.</summary>
        private sealed class Seen
        {
            public int Left, Low, Wide, High;
            public float[] Through;

            public bool Has(Layer layer)
            {
                return layer.Left >= Left && layer.Right < Left + Wide && layer.Low >= Low && layer.High < Low + High;
            }
        }

        /// <summary>What a page and the masks on it have together: how much was laid, and which masks are gone through now, one in another.</summary>
        private sealed class All
        {
            public long Laid;
            public readonly HashSet<PdfMask> Masks = new HashSet<PdfMask>();
        }

        private readonly Looking _looking;
        private readonly PdfMask _mask;
        private readonly Spot _first;
        private readonly double _step;
        private readonly int _wide, _high;
        private readonly List<Layer> _open = new List<Layer>();
        private readonly Stack<Layer> _spare = new Stack<Layer>();
        private readonly Dictionary<PdfClip, List<(double from, double to)>[]> _lets = new Dictionary<PdfClip, List<(double from, double to)>[]>();
        private readonly Dictionary<PdfMask, Seen> _masks = new Dictionary<PdfMask, Seen>();
        private readonly All _all;
        private readonly float[] _under = new float[4];

        /// <summary>Of a mask: where nobody can tell what is laid.</summary>
        private readonly bool[] _unsure;

        public PdfSum(Box room, Looking looking)
        {
            _looking = looking;
            _all = new All();
            _step = Math.Max(Step / PdfPage.Mm, Math.Sqrt(room.Width * room.Height / MostPlaces));
            (_wide, _high) = ((int)Math.Ceiling(room.Width / _step), (int)Math.Ceiling(room.Height / _step));
            _first = new Spot(room.X0 + _step / 2, room.Y0 + _step / 2);
            Open(null);
        }

        /// <summary>For a mask, in that part of the places.</summary>
        private PdfSum(PdfSum page, PdfMask mask, Seen part)
        {
            (_looking, _all, _step, _mask) = (page._looking, page._all, page._step, mask);
            (_wide, _high) = (part.Wide, part.High);
            _first = new Spot(page._first.X + part.Left * _step, page._first.Y + part.Low * _step);
            _unsure = new bool[_wide * _high];
            Open(null);
        }

        public bool IsTooMuch => _all.Laid > MostLaid;

        /// <summary>One thing, over all that came before it.</summary>
        public void Take(PdfMark mark)
        {
            if (mark.IsMask != (_mask != null) || mark.IsTile || mark.Outline == null || !mark.IsSeen || IsTooMuch) return;
            var room = Box.Of(mark.Boxes.SelectMany(box => new[] { new Spot(box.X0, box.Y0), new Spot(box.X1, box.Y1) }));
            int low = Place(room.Y0, _first.Y, _high), high = Place(room.Y1, _first.Y, _high);
            if (low == high || Place(room.X0, _first.X, _wide) == Place(room.X1, _first.X, _wide)) return;
            Enter(mark.Group);
            var own = new float[4];
            var isKnown = Inks(mark.Ink, mark.Parts, own);
            var leaves = _mask != null || !mark.Over ? null : own.Select(ink => PdfOver.Leaves(mark, ink)).ToArray();
            var spans = Through(mark.Outline(), mark.Odd, low, high);
            var let = Let(mark.Clip);
            for (var row = low; row < high; row++)
            {
                if (spans[row - low] == null) continue;
                foreach (var (from, to) in let == null ? spans[row - low] : PdfLines.Shared(spans[row - low], let[row]))
                {
                    double a = Math.Max(from, mark.Frame.X0), b = Math.Min(to, mark.Frame.X1);
                    if (!(b > a)) continue; // nor when they are no numbers
                    for (int column = Place(a, _first.X, _wide), last = Place(b, _first.X, _wide); column < last; column++)
                    {
                        _looking.GoOn();
                        var covers = 1.0;
                        if (mark.Photo != null || mark.Shade != null)
                        {
                            Array.Clear(own, 0, 4);
                            var at = mark.At.Back(new Spot(_first.X + column * _step, _first.Y + row * _step));
                            isKnown = at is Spot place && (mark.Shade != null ? Inks(mark.Ink, mark.Shade.Parts(place), own) : Photo(mark, place, own, out covers));
                        }
                        Lay(row, column, own, leaves, isKnown ? (float)(mark.Cover * covers) : _mask != null ? float.NaN : 1, mark.Blend);
                    }
                }
            }
        }

        /// <summary>The first of so many places a step apart that isn't before there.</summary>
        private int Place(double at, double first, int many)
        {
            return (int)Math.Max(0, Math.Min(many, Math.Ceiling((at - first) / _step)));
        }

        // ------------------------------------------------------------ what it is

        /// <summary>A colour in the four inks, or in a mask how far from white it is in each light. Returns whether that is known.</summary>
        private bool Inks(PdfInk ink, double[] parts, float[] own)
        {
            if (_mask == null)
            {
                ink.Press(parts, own);
                return parts != null;
            }
            var lights = ink.Lights(parts);
            for (var i = 0; i < 3 && lights != null; i++) own[i] = 1 - (float)lights[i];
            return lights != null;
        }

        /// <summary>The same of a picture in a place of its own square, and how much of it covers there.</summary>
        private bool Photo(PdfMark mark, Spot at, float[] own, out double covers)
        {
            var photo = mark.Photo;
            covers = photo.Unsure ? double.NaN : photo.Ink == null ? photo.Covers(at) : photo.Mask?.Covers(at) ?? 1;
            if (photo.Ink == null) return Inks(mark.Ink, mark.Parts, own);
            var isGray = photo.Ink.Kind == "gray";
            var means = _mask == null && !isGray ? photo.Press : photo.Colours;
            if (means == null) return false;
            var from = means.At(at);
            if (_mask == null && isGray) own[3] = 1 - means.Means[from] / 255f;
            else
                for (var i = 0; i < (_mask == null ? 4 : 3); i++) own[i] = _mask == null ? means.Means[from + i] / 255f : 1 - means.Means[from + i] / 255f;
            return true;
        }

        // ------------------------------------------------------------ where it is

        /// <summary>The stretches of each row, from one to before another, that lie in those contours; null: none.</summary>
        private List<(double from, double to)>[] Through(List<PdfContour> contours, bool odd, int low, int high)
        {
            List<double>[] out_ = new List<double>[high - low], in_ = new List<double>[high - low];
            foreach (var spots in contours.Select(contour => contour.Spots))
            {
                var before = spots[spots.Length - 1];
                foreach (var here in spots)
                {
                    _looking.GoOn();
                    double from = Math.Min(before.Y, here.Y), to = Math.Max(before.Y, here.Y);
                    var crossed = here.Y > before.Y ? out_ : in_;
                    if (to > from)
                        for (int row = Math.Max(low, Place(from, _first.Y, _high)), last = Math.Min(high, Place(to, _first.Y, _high)); row < last; row++)
                            _looking.Put(crossed[row - low] ?? (crossed[row - low] = new List<double>()),
                                before.X + (here.X - before.X) * (_first.Y + row * _step - before.Y) / (here.Y - before.Y), 8);
                    before = here;
                }
            }
            return out_.Select((_, i) => out_[i] == null || in_[i] == null ? null : PdfLines.Inside(out_[i], in_[i], odd)).ToArray();
        }

        /// <summary>What a clip lets through in each row, and those it is in; null: all.</summary>
        private List<(double from, double to)>[] Let(PdfClip clip)
        {
            if (_lets.Count > MostClips) _lets.Clear();
            var ahead = new Stack<PdfClip>();
            for (; clip != null && !_lets.ContainsKey(clip); clip = clip.Outer) ahead.Push(clip);
            var let = clip == null ? null : _lets[clip];
            foreach (var one in ahead)
            {
                var own = Through(one.Path.Contours(), one.Odd, 0, _high);
                for (var row = 0; row < _high; row++)
                {
                    own[row] = own[row] ?? new List<(double, double)>();
                    if (let != null) own[row] = PdfLines.Shared(own[row], let[row]);
                }
                _lets[one] = let = own;
            }
            return let;
        }

        /// <summary>How much a mask lets through where there is anything of that; null: all, for it is seen through itself.</summary>
        private Seen Let(PdfMask mask, Layer layer)
        {
            var isKnown = _masks.TryGetValue(mask, out var seen);
            if (isKnown && seen.Has(layer)) return seen;
            if (!_all.Masks.Add(mask)) return null;
            // One that more than one thing is seen through is looked at as a whole.
            seen = isKnown ? new Seen { Wide = _wide, High = _high }
                : new Seen { Left = layer.Left, Low = layer.Low, Wide = layer.Right - layer.Left + 1, High = layer.High - layer.Low + 1 };
            var sum = new PdfSum(this, mask, seen);
            foreach (var mark in mask.Marks) sum.Take(mark);
            while (sum._open.Count > 1) sum.Leave();
            seen.Through = new float[seen.Wide * seen.High];
            _all.Laid += seen.Through.Length;
            float[] inks = sum._open[0].Inks, hides = sum._open[0].Hides;
            var ground = mask.Ground;
            for (var at = 0; at < seen.Through.Length; at++)
            {
                _looking.GoOn();
                float Light(int which, float light) => 1 - inks[4 * at + which] - (hides[at] < 1 ? (1 - hides[at]) * (1 - light) : 0);
                var much = mask.IsLight ? PdfBlends.Light((Light(0, ground.R), Light(1, ground.G), Light(2, ground.B))) : hides[at];
                seen.Through[at] = mask.Lets(sum._unsure[at] ? float.NaN : much);
            }
            _all.Masks.Remove(mask);
            if (_masks.Count > MostMasks) _masks.Clear();
            return _masks[mask] = seen;
        }

        // ------------------------------------------------------------ one over the other

        private Layer Open(PdfGroup group)
        {
            var layer = _spare.Count > 0 ? _spare.Pop() : new Layer { Inks = new float[4 * _wide * _high], Hides = new float[_wide * _high] };
            layer.Group = group;
            layer.Clear();
            _open.Add(layer);
            return layer;
        }

        /// <summary>What comes now is a part of that: what it isn't a part of is whole, and laid.</summary>
        private void Enter(PdfGroup group)
        {
            bool IsIn(PdfGroup outer)
            {
                var one = group;
                while (one != outer && one != null) one = one.Outer;
                return one == outer;
            }
            while (!IsIn(_open[_open.Count - 1].Group)) Leave();
            var ahead = new Stack<PdfGroup>();
            for (var one = group; one != _open[_open.Count - 1].Group; one = one.Outer) ahead.Push(one);
            foreach (var one in ahead) Open(one);
        }

        /// <summary>All that was put together is laid as one.</summary>
        private void Leave()
        {
            var layer = _open[_open.Count - 1];
            _open.RemoveAt(_open.Count - 1);
            var let = layer.Group.Mask == null || layer.High < 0 ? null : Let(layer.Group.Mask, layer);
            var own = new float[4];
            for (var row = layer.Low; row <= layer.High; row++)
                for (var column = layer.Left; column <= layer.Right; column++)
                {
                    _looking.GoOn();
                    var at = row * _wide + column;
                    var hides = layer.Hides[at];
                    if (hides <= 0) continue;
                    for (var i = 0; i < 4; i++) (own[i], layer.Inks[4 * at + i]) = (layer.Inks[4 * at + i] / hides, 0);
                    layer.Hides[at] = 0;
                    var through = let == null ? 1 : let.Through[(row - let.Low) * let.Wide + column - let.Left];
                    Lay(row, column, own, null, hides * (float)layer.Group.Cover * through, layer.Group.Blend);
                }
            _spare.Push(layer);
        }

        /// <summary>
        /// Something is laid in a place, by the standard's formulas (ISO 32000-2, 11.3 and 11.4).
        /// </summary>
        /// <param name="own">Its inks.</param>
        /// <param name="leaves">Which of the inks under it it leaves, as if it had as much of them itself (11.7.4.5); null: none.</param>
        /// <param name="hides">How much of what lies there it hides; no number: nobody can tell, and the least is taken that may come of it.</param>
        private void Lay(int row, int column, float[] own, bool[] leaves, float hides, PdfBlend way)
        {
            var at = row * _wide + column;
            _all.Laid++;
            if (_mask != null && float.IsNaN(hides))
            {
                _unsure[at] = true;
                return;
            }
            var isUnsure = float.IsNaN(hides);
            if (isUnsure) hides = 1;
            if (hides <= 0) return;
            var layer = _open[_open.Count - 1];
            (layer.Left, layer.Right) = (Math.Min(layer.Left, column), Math.Max(layer.Right, column));
            (layer.Low, layer.High) = (Math.Min(layer.Low, row), Math.Max(layer.High, row));
            if (_mask != null && hides >= 1 && way == PdfBlend.Normal && layer.Group == null) _unsure[at] = false;
            var isTold = _mask != null || PdfBlends.IsForInks(way); // of a rarer way nobody knows what a press makes
            var there = way == PdfBlend.Normal && leaves == null ? 0 : Under(at);
            float Under_(int i) => 1 - _under[i] / there;
            float Own(int i) => there > 0 && leaves != null && leaves[i] ? _under[i] : float.IsNaN(own[i]) ? 0 : own[i];
            var (cyan, magenta, yellow) = there <= 0 ? default : PdfBlends.Mixed(way, (1 - Own(0), 1 - Own(1), 1 - Own(2)), (Under_(0), Under_(1), Under_(2)));
            var black = there <= 0 ? 0 : PdfBlends.Mixed(way, (1 - Own(3), 0, 0), (Under_(3), 0, 0)).r;
            var isAlone = layer.Group != null && layer.Group.Knocks;
            for (var i = 0; i < 4; i++)
            {
                var ink = isTold ? Own(i) : 0;
                if (there > 0 && isTold) ink = (1 - there) * ink + there * (1 - (i == 0 ? cyan : i == 1 ? magenta : i == 2 ? yellow : black));
                var before = layer.Inks[4 * at + i];
                var now = (isAlone ? 0 : before * (1 - hides)) + ink * hides;
                layer.Inks[4 * at + i] = isUnsure ? Math.Min(before, now) : now;
            }
            layer.Hides[at] = isAlone ? hides : layer.Hides[at] + hides - layer.Hides[at] * hides;
        }

        /// <summary>
        /// What lies in a place of all that the next thing mixes with there, how much of each ink (<see cref="_under"/>) and how much of
        /// the paper is hidden: what came before it, and what all of that lies on unless it is apart.
        /// </summary>
        private float Under(int at)
        {
            var from = _open.Count - 1;
            while (_open[from].Group != null && !_open[from].Group.IsApart) from--;
            float hides = 0;
            Array.Clear(_under, 0, 4);
            for (; from < _open.Count; from++)
            {
                var layer = _open[from];
                if (layer.Group != null && layer.Group.Knocks) continue;
                for (var i = 0; i < 4; i++) _under[i] = _under[i] * (1 - layer.Hides[at]) + layer.Inks[4 * at + i];
                hides += layer.Hides[at] * (1 - hides);
            }
            return hides;
        }

        /// <summary>The most ink there is in three by three places side by side, %, and in the middle of where that is.</summary>
        public (double ink, Spot at) Most()
        {
            while (_open.Count > 1) Leave();
            var inks = _open[0].Inks;
            var sums = Enumerable.Range(0, _wide * _high).Select(at => 100.0 * (inks[4 * at] + inks[4 * at + 1] + inks[4 * at + 2] + inks[4 * at + 3])).ToArray();
            var found = new List<(double ink, Spot at)>();
            for (var row = 1; row < _high - 1; row++)
                for (var column = 1; column < _wide - 1; column++)
                {
                    _looking.GoOn();
                    var least = Enumerable.Range(0, 9).Min(i => sums[(row + i / 3 - 1) * _wide + column + i % 3 - 1]);
                    found.Add((least, new Spot(_first.X + column * _step, _first.Y + row * _step)));
                }
            var most = found.Select(one => one.ink).DefaultIfEmpty(0).Max();
            var where = found.Where(one => one.ink > most - 0.5).Select(one => one.at).DefaultIfEmpty(_first).ToList();
            var middle = new Spot(where.Average(at => at.X), where.Average(at => at.Y));
            var nearest = where.OrderBy(middle.To).First();
            return (most, nearest.To(middle) < _step ? middle : nearest);
        }
    }
}
