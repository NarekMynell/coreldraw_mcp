using System;
using System.Collections.Generic;
using System.Linq;

namespace CorelMcp.Host
{
    /// <summary>
    /// A gradient: along a way, round a middle, by a rule for each place, or a mesh of small ones. It says what it looks like in a
    /// place of its own space, and what it leaves bare.
    /// </summary>
    internal sealed class PdfShade
    {
        /// <summary>The colours along one are known in so many steps; where there is the most ink is sought in fewer, both ways.</summary>
        private const int Steps = 256, Fewer = 16;
        private const double Little = 0.02;

        /// <summary>As far from a circle's middle as its radius, a bend round a quarter of it has its handles so much of that away.</summary>
        private const double Handle = 0.5522847498;

        private readonly Looking _looking;
        private readonly int _kind;
        private readonly double[] _coords, _domain, _box;
        private readonly bool _before, _after, _isNested, _isWritten;
        private readonly PdfFunction _function;
        private readonly Turn _from = Turn.None;
        private readonly PdfLook[] _looks;
        private readonly double[] _inks;
        private readonly PdfMesh _mesh;

        public readonly PdfInk Ink;

        /// <summary>What a shape that is filled with it has where it leaves that bare; null: nothing.</summary>
        public readonly double[] Under;

        /// <summary>The most ink there is in it, %.</summary>
        public readonly double MostInk;

        /// <param name="said">What the file has of it: a stream when it is a mesh.</param>
        /// <param name="known">The file's functions that were read before.</param>
        public PdfShade(PdfFile file, object said, PdfInk ink, Dictionary<object, PdfFunction> known, Looking looking)
        {
            _looking = looking;
            var dict = PdfFile.Dict(said);
            Ink = ink.Table == null ? ink : ink.Of;
            Under = ink.Plain(file.Numbers(dict["Background"], Math.Max(1, ink.Parts))).parts;
            _kind = (int)file.Number(dict, "ShadingType", 0);
            _box = file.Numbers(dict["BBox"], 4);
            _coords = file.Numbers(dict["Coords"], _kind == 3 ? 6 : 4);
            _isWritten = file.Get(dict, "Function") == null;
            _function = _isWritten ? null : PdfFunction.Of(file, dict["Function"], _kind == 1 ? 2 : 1, known);
            if (_kind == 1)
            {
                _domain = file.Numbers(dict["Domain"], 4) ?? new double[] { 0, 1, 0, 1 };
                _from = Turn.Of(file.Numbers(dict["Matrix"], 6));
            }
            else _domain = file.Numbers(dict["Domain"], 2) ?? new double[] { 0, 1 };
            var goes = (file.Get(dict, "Extend") as List<object>)?.Select(one => file.Get(one) is bool on && on).ToArray() ?? new bool[0];
            (_before, _after) = (goes.ElementAtOrDefault(0), goes.ElementAtOrDefault(1));
            if (_kind >= 4 && _kind <= 7)
            {
                _mesh = new PdfMesh(file, said as PdfStream, _kind, _isWritten ? ink : null, looking);
                _domain = file.Numbers(dict["Decode"], 6)?.Skip(4).ToArray() ?? _domain;
            }
            if (_kind == 3 && _coords != null) _isNested = Math.Abs(_coords[5] - _coords[2]) > 1.0001 * Middle(0).To(Middle(3));
            var corners = _mesh?.Pieces.SelectMany(piece => piece.Colours);
            if (_isWritten && _mesh != null) MostInk = corners.Select(Inks).DefaultIfEmpty(0).Max();
            if (_function == null || _kind < 1 || _mesh == null && (_kind > 3 || _kind > 1 && _coords == null)) return;

            if (_kind == 1)
            {
                var all = new Box { X0 = _domain[0], X1 = _domain[1], Y0 = _domain[2], Y1 = _domain[3] };
                MostInk = Places(all).Max(place => Inks(_function.At(place.X, place.Y)));
                return;
            }
            (_looks, _inks) = (new PdfLook[Steps + 1], new double[Steps + 1]);
            for (var i = 0; i <= Steps; i++)
            {
                looking.GoOn();
                var parts = _function.At(_domain[0] + (_domain[1] - _domain[0]) * i / Steps);
                (_looks[i], _inks[i]) = (Look(parts), Inks(parts));
            }
            MostInk = _mesh == null ? _inks.Max() : Most(corners.Select(one => Step(one[0])).DefaultIfEmpty(0).ToList()).ink;
        }

        /// <summary>At which of the steps a number is that is given to its function.</summary>
        private int Step(double of)
        {
            var far = (of - _domain[0]) / (_domain[1] - _domain[0]);
            return far > 0 ? (int)Math.Round(Math.Min(1, far) * Steps) : 0; // nor when it is no number
        }

        /// <summary>The most ink there is between the least far and the farthest of these steps, and at which of them.</summary>
        private (double ink, int step) Most(List<int> steps)
        {
            int first = steps.Min(), last = steps.Max();
            var most = _inks.Skip(first).Take(last - first + 1).Max();
            return (most, Array.IndexOf(_inks, most, first));
        }

        private double Inks(double[] parts)
        {
            return Ink.IsInks ? parts.Take(Ink.Parts).Sum() * 100 : 0;
        }

        /// <summary>Places all over a box, its corners too.</summary>
        private IEnumerable<Spot> Places(Box box)
        {
            for (var i = 0; i < (Fewer + 1) * (Fewer + 1); i++)
            {
                _looking.GoOn();
                yield return new Spot(box.X0 + box.Width * (i % (Fewer + 1)) / Fewer, box.Y0 + box.Height * (i / (Fewer + 1)) / Fewer);
            }
        }

        /// <summary>The most ink there is of it in a box on the page, %, and where that is.</summary>
        /// <param name="at">Where its own space lies on the page.</param>
        public (double ink, Spot at) Most(Turn at, Box box)
        {
            var found = new List<(double of, Spot at)>();
            foreach (var place in Places(box))
                if (at.Back(place) is Spot own)
                {
                    var of = _inks != null ? Far(own) : _mesh != null ? Inks(_mesh.At(own) ?? new double[0])
                        : _from.Back(own) is Spot from ? Inks(_function.At(from.X, from.Y)) : double.NaN;
                    if (!double.IsNaN(of)) found.Add((of, place));
                }
            if (found.Count == 0) return default;
            double most = found.Max(one => one.of), which = most;
            // All that lies along it between the least far and the farthest of these is there too.
            if (_inks != null) (most, which) = Most(found.Select(one => (int)one.of).ToList());
            return (most, found.OrderBy(one => Math.Abs(one.of - which)).ThenBy(one => one.at.To(box.Middle)).First().at);
        }

        /// <summary>What a colour of it looks like; where there is next to nothing of an ink there is none.</summary>
        private PdfLook Look(double[] parts)
        {
            var look = PdfLook.Of(Ink, parts);
            return look.Name != null && look.Dark <= Little ? PdfLook.Paper : look;
        }

        /// <summary>
        /// What it looks like there, in its own space; null: it leaves that bare. What <see cref="Rooms"/> keep it out of is
        /// taken as if it went on there.
        /// </summary>
        public PdfLook? At(Spot at)
        {
            if (_kind == 1)
            {
                if (_function == null || !(_from.Back(at) is Spot place)) return PdfLook.Unknown;
                return Look(_function.At(place.X, place.Y));
            }
            if (_mesh != null && _isWritten) return _mesh.At(at) is double[] parts ? Look(parts) : PdfLook.Unknown;
            if (_mesh == null && (_kind != 2 && _kind != 3 || _coords == null)) return PdfLook.Unknown;
            var far = Far(at);
            if (double.IsNaN(far) && _mesh == null) return null;
            return double.IsNaN(far) || _looks == null ? PdfLook.Unknown : _looks[(int)far];
        }

        /// <summary>The colour itself there; null: it leaves that bare, or nobody can tell.</summary>
        public double[] Parts(Spot at)
        {
            if (_kind == 1) return _function != null && _from.Back(at) is Spot place ? _function.At(place.X, place.Y) : null;
            if (_mesh != null && _isWritten) return _mesh.At(at);
            if (_looks == null) return null;
            var far = Far(at);
            return double.IsNaN(far) ? null : _function.At(_domain[0] + (_domain[1] - _domain[0]) * far / Steps);
        }

        /// <summary>At which of its steps a place is; no number: it is bare there.</summary>
        private double Far(Spot at)
        {
            if (_mesh != null) return _mesh.At(at) is double[] parts ? Step(parts[0]) : double.NaN;
            var far = _kind == 2 ? Along(at).X : Round(at);
            return double.IsNaN(far) ? far : Math.Round(Math.Max(0, Math.Min(1, far)) * Steps);
        }

        /// <summary>How far along its way a place is, and how far aside: 1 as far as it is long.</summary>
        private Spot Along(Spot at)
        {
            double x = _coords[2] - _coords[0], y = _coords[3] - _coords[1], size = x * x + y * y;
            double dx = at.X - _coords[0], dy = at.Y - _coords[1];
            return new Spot((dx * x + dy * y) / size, (dy * x - dx * y) / size);
        }

        /// <summary>
        /// Which of the circles from the first to the last one goes through a place, the last of those that do; no number: none.
        /// </summary>
        private double Round(Spot at)
        {
            double x = _coords[3] - _coords[0], y = _coords[4] - _coords[1], more = _coords[5] - _coords[2];
            double dx = at.X - _coords[0], dy = at.Y - _coords[1];
            double a = x * x + y * y - more * more, b = dx * x + dy * y + _coords[2] * more, c = dx * dx + dy * dy - _coords[2] * _coords[2];
            bool Is(double which) => _coords[2] + which * more >= 0 && (_isNested || (which >= 0 || _before) && (which <= 1 || _after));
            if (Math.Abs(a) < 1e-9 * (x * x + y * y + more * more)) return b != 0 && Is(c / (2 * b)) ? c / (2 * b) : double.NaN;
            var root = Math.Sqrt(b * b - a * c);
            double one = (b + root) / a, other = (b - root) / a;
            return Is(Math.Max(one, other)) ? Math.Max(one, other) : Is(Math.Min(one, other)) ? Math.Min(one, other) : double.NaN;
        }

        /// <summary>The middle of a circle, the first (0) or the last (3); where one along a way begins (0) and ends (2).</summary>
        private Spot Middle(int which) => new Spot(_coords[which], _coords[which + 1]);

        /// <summary>
        /// The outlines on the page it isn't seen out of, whether what lies in two contours of one is out of it too; none: it covers
        /// all there is. Where that can't be drawn as an outline, <see cref="At"/> says what is bare.
        /// </summary>
        /// <param name="at">Where its own space lies on the page.</param>
        /// <param name="page">How far there is anything to be covered.</param>
        public List<(PdfPath path, bool odd)> Rooms(Turn at, Box page)
        {
            var rooms = new List<(PdfPath path, bool odd)>();
            void In(bool odd, Action<PdfPath> draw)
            {
                var path = new PdfPath(_looking);
                draw(path);
                path.End();
                rooms.Add((path, odd));
            }
            var wide = new Box { X0 = page.X0 - 10, Y0 = page.Y0 - 10, X1 = page.X1 + 10, Y1 = page.Y1 + 10 };
            if (_box != null) In(false, path => path.Add(at.Corners(Turn.None.On(new Box { X0 = _box[0], Y0 = _box[1], X1 = _box[2], Y1 = _box[3] }))));
            if (_mesh != null)
                In(false, path =>
                {
                    foreach (var spots in _mesh.Pieces.Select(piece => piece.Turned().Select(spot => at.On(spot.X, spot.Y)).ToArray()))
                    {
                        if (spots.Length == 3)
                        {
                            path.Add(spots);
                            continue;
                        }
                        path.Begin(spots[0]);
                        for (var i = 1; i < spots.Length; i += 3) path.Bend(spots[i], spots[i + 1], spots[(i + 2) % spots.Length]);
                        path.Close();
                    }
                });
            else if (_kind == 1) In(false, path => path.Add(_from.Then(at).Corners(new Box { X0 = _domain[0], X1 = _domain[1], Y0 = _domain[2], Y1 = _domain[3] })));
            else if (_kind == 2 && _coords != null && (!(_before && _after) || Middle(0).Equals(Middle(2))))
            {
                // As far aside, and as far on where it goes on, as the page goes.
                var corners = Turn.None.Corners(wide).Select(at.Back).OfType<Spot>().Select(Along).ToList();
                In(false, path =>
                {
                    if (corners.Count == 0 || Middle(0).Equals(Middle(2))) return; // one without a length paints nothing
                    double from = _before ? Math.Min(-1, corners.Min(one => one.X)) : 0, to = _after ? Math.Max(2, corners.Max(one => one.X)) : 1;
                    double low = corners.Min(one => one.Y), high = corners.Max(one => one.Y);
                    double x = _coords[2] - _coords[0], y = _coords[3] - _coords[1];
                    path.Add(new[] { (from, low), (to, low), (to, high), (from, high) }
                        .Select(one => at.On(_coords[0] + one.Item1 * x - one.Item2 * y, _coords[1] + one.Item1 * y + one.Item2 * x)).ToArray());
                });
            }
            else if (_isNested)
            {
                // All in the larger one and out of the smaller, unless it goes on that way.
                var grows = _coords[5] > _coords[2];
                bool isOut = grows ? _after : _before, isIn = grows ? _before : _after;
                if (isOut && isIn) return rooms;
                In(true, path =>
                {
                    if (isOut) path.Add(Turn.None.Corners(wide));
                    else Circle(path, at, grows ? 1 : 0);
                    if (!isIn) Circle(path, at, grows ? 0 : 1);
                });
            }
            else if (_kind == 3 && _coords != null)
            {
                double first = _before ? Farthest(at, wide, -1) : 0, last = _after ? Farthest(at, wide, 1) : 1;
                if (double.IsNaN(first + last)) return rooms;
                In(false, path =>
                {
                    // Both circles, and what lies between the lines that touch both.
                    Circle(path, at, first);
                    Circle(path, at, last);
                    double far = Middle(0).To(Middle(3)), x = (_coords[3] - _coords[0]) / far, y = (_coords[4] - _coords[1]) / far;
                    double along = (_coords[2] - _coords[5]) / far, aside = Math.Sqrt(Math.Max(0, 1 - along * along));
                    Spot On(double which, int side)
                    {
                        var (middle, r) = Which(which);
                        return at.On(middle.X + r * (along * x - side * aside * y), middle.Y + r * (along * y + side * aside * x));
                    }
                    if (far > 0) path.Add(On(first, -1), On(last, -1), On(last, 1), On(first, 1));
                });
            }
            return rooms;
        }

        /// <summary>One of the circles: the first (0), the last (1), one between them or one that follows.</summary>
        private (Spot middle, double radius) Which(double which)
        {
            return (new Spot(_coords[0] + which * (_coords[3] - _coords[0]), _coords[1] + which * (_coords[4] - _coords[1])),
                    Math.Max(0, _coords[2] + which * (_coords[5] - _coords[2])));
        }

        /// <summary>
        /// Which circle is the last that is seen on the page where they go on that way, before the first (-1) or after the last (1)
        /// of two beside each other: the one that is a point, or one past all of the page. No number: they grow nearly as fast as
        /// they go on, and none is past it.
        /// </summary>
        private double Farthest(Turn at, Box page, int way)
        {
            double x = _coords[3] - _coords[0], y = _coords[4] - _coords[1], more = _coords[5] - _coords[2], size = x * x + y * y;
            if (more * way < 0) return -_coords[2] / more;
            if (size - more * more < size / 100) return double.NaN;
            // As far as the farthest corner is, and the circle itself is large, twice over.
            var far = Turn.None.Corners(page).Select(at.Back).OfType<Spot>().Select(Middle(0).To).DefaultIfEmpty(0).Max() + _coords[2];
            return way * 2 * (1 + far * 2 * Math.Sqrt(size) / (size - more * more));
        }

        private void Circle(PdfPath path, Turn at, double which)
        {
            var (middle, r) = Which(which);
            if (r == 0) return;
            Spot On(double across, double up) => at.On(middle.X + across * r, middle.Y + up * r);
            path.Begin(On(1, 0));
            path.Bend(On(1, Handle), On(Handle, 1), On(0, 1));
            path.Bend(On(-Handle, 1), On(-1, Handle), On(-1, 0));
            path.Bend(On(-1, -Handle), On(-Handle, -1), On(0, -1));
            path.Bend(On(Handle, -1), On(1, -Handle), On(1, 0));
            path.Close();
        }
    }
}
