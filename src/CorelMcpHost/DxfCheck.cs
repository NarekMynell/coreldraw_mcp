using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using CorelMcp.Json;

namespace CorelMcp.Host
{
    /// <summary>What a DXF is held to. What nobody said isn't looked at.</summary>
    internal sealed class DxfPlan
    {
        /// <summary>What one unit of the file should be.</summary>
        public string Unit = "mm";

        /// <summary>The plate's, mm; 0: nobody said.</summary>
        public double Thickness;

        /// <summary>The layers that are cut; null: all of them.</summary>
        public ICollection<string> Cut;

        /// <summary>What the brief has: how much all of it measures, mm, either way round, its pieces and its holes.</summary>
        public (double width, double height)? Size;
        public int? Pieces;
        public int? Holes;

        /// <summary>What the drawing it was made of measures, mm.</summary>
        public (double width, double height)? Drawn;
    }

    /// <summary>
    /// Reads a DXF back as a cutting table does and tells what would make it stop, cut twice or cut wrong: a contour that
    /// doesn't close, lines on lines, contours that cross, text, a unit that isn't the one asked for, middles that fall
    /// out, places thinner than the plate, and what isn't as planned. metalwork's check_dxf.py tells the same of any file;
    /// here it goes with the export, for whoever has no Python to run.
    /// </summary>
    internal sealed class DxfCheck
    {
        /// <summary>How far a flattened curve may leave the true one, and how near two lines are one place, mm.</summary>
        private const double Flat = 0.01;
        private const double Same = 0.02;

        /// <summary>Ends this near each other, mm, count as joined.</summary>
        private const double Gap = 0.05;

        /// <summary>How far from the size it was planned at, mm, a file may be.</summary>
        private const double Within = 0.2;

        /// <summary>How many places of one kind of problem are written out.</summary>
        private const int Shown = 5;

        /// <summary>The first version whose files name their unit, AutoCAD 2000's.</summary>
        private const string NamesUnit = "AC1015";

        /// <summary>More than this is not looked at line by line: nobody waits minutes for an export.</summary>
        private const long MostBytes = 60L << 20;
        private const int MostSides = 600000;

        /// <summary>The units a DXF names, by $INSUNITS, and what each is in mm.</summary>
        private static readonly Dictionary<int, (string name, double mm)> Units = new Dictionary<int, (string, double)>
        {
            { 1, ("in", 25.4) }, { 2, ("ft", 304.8) }, { 4, ("mm", 1) }, { 5, ("cm", 10) }, { 6, ("m", 1000) }
        };

        private static readonly Dictionary<string, string> Versions = new Dictionary<string, string>
        {
            { "AC1006", "R10" }, { "AC1009", "R12" }, { "AC1012", "R13" }, { "AC1014", "14" }, { "AC1015", "2000" },
            { "AC1018", "2004" }, { "AC1021", "2007" }, { "AC1024", "2010" }, { "AC1027", "2013" }, { "AC1032", "2018" }
        };

        private readonly List<string> _problems = new List<string>();
        private readonly List<string> _thin = new List<string>();
        private readonly List<string> _notes = new List<string>();

        private readonly DxfPlan _plan;

        private DxfCheck(DxfPlan plan)
        {
            _plan = plan;
        }

        /// <summary>Look at a file. One that can't be read throws.</summary>
        public static JsonObject Of(string path, DxfPlan plan)
        {
            if (new FileInfo(path).Length > MostBytes)
                throw new InvalidDataException("it is too large to be looked at line by line");
            return new DxfCheck(plan).Look(path);
        }

        private JsonObject Look(string path)
        {
            var asked = Units.First(one => one.Value.name == _plan.Unit);
            var mm = asked.Value.mm;
            var file = new DxfFile(path, Flat / mm);
            var said = new JsonObject { ["clean"] = false };

            var wanted = _plan.Cut == null ? null : new HashSet<string>(_plan.Cut, StringComparer.OrdinalIgnoreCase);
            var aside = 0;
            var lines = new List<List<Spot>>();
            var layers = new JsonObject();
            foreach (var layer in file.Lines.GroupBy(line => line.layer)) layers[layer.Key] = layer.Count();
            foreach (var (layer, points) in file.Lines)
                if (wanted != null && !wanted.Contains(layer)) aside++;
                else lines.Add(mm == 1 ? points : points.Select(spot => new Spot(spot.X * mm, spot.Y * mm)).ToList());

            if (file.Unit == 0) Unsaid(file.Version);
            else if (file.Unit != asked.Key)
                _problems.Add("the file says its unit is " +
                              (Units.TryGetValue(file.Unit, out var other) ? other.name : "no. " + file.Unit) + ", not " +
                              _plan.Unit);
            foreach (var one in file.Unread.OrderBy(one => one.Key.what, StringComparer.Ordinal))
                if (wanted != null && !wanted.Contains(one.Key.layer)) aside += one.Value;
                else
                    _problems.Add(Counted(one.Value, one.Key.what) + " on layer " + one.Key.layer + ": nothing to cut; " +
                                  "make it curves, or keep it out of the file");

            var whole = lines.Where(points => Length(points) > 1e-3).ToList();
            if (whole.Count < lines.Count) _problems.Add(Counted(lines.Count - whole.Count, "line") + " without a length");
            if (whole.Count == 0) _problems.Add("there is nothing to cut in it");
            else Measure(whole, said);

            said["clean"] = _problems.Count == 0 && _thin.Count == 0;
            foreach (var (key, told) in new[] { ("problems", _problems), ("tooThin", _thin), ("notes", _notes) })
                if (told.Count > 0) said[key] = new JsonArray(told.Select(one => (JsonValue)one).ToArray());
            said["unit"] = file.Unit != 0 && Units.TryGetValue(file.Unit, out var named) ? named.name : null;
            said["version"] = Versions.TryGetValue(file.Version, out var version) ? version : file.Version;
            said["layers"] = layers;
            if (aside > 0) said["notCut"] = aside;
            return said;
        }

        /// <summary>
        /// A file without a unit has the one that was asked for, when its size bears that out. One of R14 or older can't
        /// name any.
        /// </summary>
        private void Unsaid(string version)
        {
            var told = "the file names no unit: its numbers are read as " + _plan.Unit;
            if (_plan.Size != null || _plan.Drawn != null || string.CompareOrdinal(version, NamesUnit) < 0) _notes.Add(told);
            else _problems.Add(told + ", and only 'size' can tell that they are");
        }

        private void Measure(List<List<Spot>> lines, JsonObject said)
        {
            var meets = new List<(Spot place, int ends)>();
            var opened = new List<List<Spot>>();
            var closed = Chained(lines, opened, meets);
            foreach (var points in opened.Take(Shown))
            {
                Spot from = points[0], to = points[points.Count - 1];
                _problems.Add("open contour: from " + At(from, 2) + " to " + At(to, 2) + ", " + Number(from.To(to), 2) +
                              " mm apart, " + Number(Length(points), 1) + " mm long");
            }
            if (opened.Count > Shown) _problems.Add(opened.Count - Shown + " more open contours");
            if (meets.Count > 0)
                _problems.Add("more than two lines meet at " + At(meets.Select(one => one.place).ToList()) +
                              ": which way the cut goes on is a guess");

            var all = closed.Concat(opened).ToList();
            if (all.Sum(points => points.Count) > MostSides)
                _notes.Add("too many lines to look for doubled and crossing ones, and for thin places");
            else
            {
                List<Spot> on = new List<Spot>(), cross = new List<Spot>();
                var doubled = Conflicts(all, on, cross);
                if (on.Count > 0)
                    _problems.Add(Number(doubled, 1) + " mm of lines lie on other lines, cut twice: near " + At(on));
                if (cross.Count > 0) _problems.Add("contours cross or touch at " + At(cross));
            }

            var levels = Depths(closed);
            var pieces = closed.Where((_, i) => levels[i] % 2 == 0).ToList();
            var holes = closed.Where((_, i) => levels[i] % 2 != 0).ToList();
            var loose = closed.Where((_, i) => levels[i] > 0 && levels[i] % 2 == 0).ToList();

            var box = Box.Of(all.SelectMany(points => points));
            if (_plan.Drawn != null) Compare(box, _plan.Drawn.Value);
            if (_plan.Size != null)
            {
                var (a, b) = _plan.Size.Value;
                double Off(double width, double height) => Math.Max(Math.Abs(box.Width - width), Math.Abs(box.Height - height));
                if (Math.Min(Off(a, b), Off(b, a)) > Within)
                    _problems.Add("it measures " + Number(box.Width, 2) + " x " + Number(box.Height, 2) + " mm, not " +
                                  Number(a, 2) + " x " + Number(b, 2));
            }
            foreach (var (one, planned, count) in new[] { ("piece", _plan.Pieces, pieces.Count), ("hole", _plan.Holes, holes.Count) })
                if (planned != null && planned != count) _problems.Add(Counted(count, one) + ", not " + planned);
            if (loose.Count > 0)
            {
                var told = Counted(loose.Count, "piece") + " inside a hole, loose once it is cut: at " +
                           At(loose.Select(Middle).ToList());
                if (_plan.Pieces == pieces.Count) _notes.Add(told);
                else _problems.Add(told + "; a letter's middle needs bridges, a part nested there is counted by 'pieces'");
            }

            var slim = holes.Select(points => (size: Narrow(points), points)).OrderBy(one => one.size).ToList();
            var thickness = _plan.Thickness;
            if (thickness > 0)
            {
                var small = slim.Where(one => one.size < thickness - 0.05).ToList(); // flattened, a circle is a hair smaller
                if (small.Count > 0)
                    _thin.Add(Counted(small.Count, "hole") + " narrower than the " + Number(thickness, 2) + " mm plate, from " +
                              Number(small[0].size, 1) + " mm: at " + At(small.Select(one => Middle(one.points)).ToList()));
                var near = closed.Sum(points => points.Count) > MostSides
                    ? new List<(double size, Spot place)>() : Webs(closed, thickness);
                if (near.Count > 0)
                    _thin.Add(Counted(near.Count, "web") + " thinner than the " + Number(thickness, 2) + " mm plate, from " +
                              Number(near[0].size, 1) + " mm: at " + At(near.Select(one => one.place).ToList()));
            }

            said["widthMm"] = Math.Round(box.Width, 2);
            said["heightMm"] = Math.Round(box.Height, 2);
            said["pieces"] = pieces.Count;
            said["holes"] = holes.Count;
            said["cutMetres"] = Math.Round(all.Sum(Length) / 1000, 2);
            if (slim.Count > 0) said["narrowestHoleMm"] = Math.Round(slim[0].size, 1);
            if (pieces.Count > 1)
            {
                var sizes = pieces.Select(Box.Of)
                    .GroupBy(one => Number(one.Width, 1) + " x " + Number(one.Height, 1))
                    .OrderByDescending(one => one.Count()).ToList();
                var told = sizes.Take(12).Select(one => (JsonValue)(one.Key + (one.Count() > 1 ? " (" + one.Count() + ")" : "")));
                said["pieceSizesMm"] = new JsonArray(told.ToArray());
            }
        }

        /// <summary>
        /// The file against the drawing: everything as many times too large or too small is a wrong scale. Another
        /// difference has reasons of its own (a frame's contents that run on past it, a line that ends in a cap).
        /// </summary>
        private void Compare(Box box, (double width, double height) drawn)
        {
            double wide = drawn.width > Same ? box.Width / drawn.width : 0, high = drawn.height > Same ? box.Height / drawn.height : 0;
            var scale = wide == 0 ? high : high == 0 ? wide : Math.Abs(wide / high - 1) < 0.02 ? (wide + high) / 2 : 0;
            var sizes = Number(box.Width, 2) + " x " + Number(box.Height, 2) + " mm, what is drawn " +
                        Number(drawn.width, 2) + " x " + Number(drawn.height, 2);
            if (scale > 0 && Math.Abs(scale - 1) > 0.03)
                _problems.Add("not at true size: it measures " + sizes);
            else if (Math.Abs(box.Width - drawn.width) > 0.2 || Math.Abs(box.Height - drawn.height) > 0.2)
                _notes.Add("it measures " + sizes + ": look why");
        }

        // ------------------------------------------------------------ contours

        /// <summary>The lines joined end to end: closed contours; open ones; places where more than two ends meet.</summary>
        private static List<List<Spot>> Chained(List<List<Spot>> lines, List<List<Spot>> opened,
            List<(Spot place, int ends)> meets)
        {
            bool Ring(List<Spot> points) => points.Count > 3 && points[0].To(points[points.Count - 1]) <= Math.Min(Gap, Same);
            var closed = lines.Where(Ring).ToList();
            var loose = lines.Where(points => !Ring(points)).ToList();
            // Of line n, its start is end 2n and its other end 2n + 1.
            Spot End(int end) => end % 2 == 0 ? loose[end / 2][0] : loose[end / 2][loose[end / 2].Count - 1];
            var ends = loose.Count * 2;
            var grid = new Grid(Math.Max(Gap, Same) * 4);
            for (var end = 0; end < ends; end++) grid.Add(end, End(end), End(end));
            var pairs = new List<(double apart, int one, int other)>();
            for (var end = 0; end < ends; end++)
            {
                var here = End(end);
                var others = grid.Near(here, here, Gap).Where(o => o != end && End(o).To(here) <= Gap).ToList();
                if (others.Count > 1 && others.All(o => end < o)) meets.Add((here, others.Count + 1));
                pairs.AddRange(others.Where(o => end < o).Select(o => (End(o).To(here), end, o)));
            }
            var joined = new Dictionary<int, int>();
            foreach (var (_, one, other) in pairs.OrderBy(pair => pair)) // the nearest ends first
                if (!joined.ContainsKey(one) && !joined.ContainsKey(other))
                {
                    joined[one] = other;
                    joined[other] = one;
                }
            var used = new HashSet<int>();
            // An open chain is walked from its free end; what is left after them are loops.
            foreach (var start in Enumerable.Range(0, ends).Where(end => !joined.ContainsKey(end))
                         .Concat(Enumerable.Range(0, ends)).ToList())
            {
                if (used.Contains(start / 2)) continue;
                var chain = new List<Spot>();
                int? end = start;
                while (end != null && used.Add(end.Value / 2))
                {
                    IEnumerable<Spot> points = loose[end.Value / 2];
                    if (end.Value % 2 != 0) points = points.Reverse();
                    chain.AddRange(chain.Count > 0 && chain[chain.Count - 1].To(End(end.Value)) <= Same ? points.Skip(1) : points);
                    int next;
                    end = joined.TryGetValue(end.Value ^ 1, out next) ? next : (int?)null;
                }
                if (joined.ContainsKey(start) && end != null && chain.Count > 3)
                {
                    if (chain[0].To(chain[chain.Count - 1]) > Same) chain.Add(chain[0]);
                    closed.Add(chain);
                }
                else opened.Add(chain);
            }
            return closed;
        }

        /// <summary>How many of the others each closed contour lies in.</summary>
        private static int[] Depths(List<List<Spot>> contours)
        {
            var boxes = contours.Select(Box.Of).ToList();
            var areas = contours.Select(points => Math.Abs(Area(points))).ToList();
            var depths = new int[contours.Count];
            for (var i = 0; i < contours.Count; i++)
            {
                // A middle of a side, not a corner: contours that touch do so at corners more often.
                var points = contours[i];
                var longest = Enumerable.Range(0, points.Count - 1).OrderByDescending(n => points[n].To(points[n + 1])).First();
                var spot = new Spot((points[longest].X + points[longest + 1].X) / 2, (points[longest].Y + points[longest + 1].Y) / 2);
                for (var j = 0; j < contours.Count; j++)
                    if (j != i && boxes[j].Has(spot) && areas[j] > areas[i] && Inside(spot, contours[j])) depths[i]++;
            }
            return depths;
        }

        private static bool Inside(Spot spot, List<Spot> points)
        {
            var within = false;
            for (var i = 0; i + 1 < points.Count; i++)
            {
                Spot a = points[i], b = points[i + 1];
                if (a.Y > spot.Y != b.Y > spot.Y && spot.X < (b.X - a.X) * (spot.Y - a.Y) / (b.Y - a.Y) + a.X) within = !within;
            }
            return within;
        }

        // ------------------------------------------------------------ what is wrong

        /// <summary>Where lines lie on each other (how many mm, near where) and where contours cross or touch.</summary>
        private static double Conflicts(List<List<Spot>> contours, List<Spot> on, List<Spot> cross)
        {
            var sides = new List<(int of, Spot a, Spot b, double along)>();
            var totals = new List<double>();
            for (var n = 0; n < contours.Count; n++)
            {
                var gone = 0.0;
                for (var i = 0; i + 1 < contours[n].Count; i++)
                {
                    var size = contours[n][i].To(contours[n][i + 1]);
                    if (size > 1e-6) sides.Add((n, contours[n][i], contours[n][i + 1], gone));
                    gone += size;
                }
                totals.Add(gone);
            }
            if (sides.Count == 0) return 0;
            var ring = contours.Select(points => points[0].To(points[points.Count - 1]) <= Same).ToList();
            var typical = sides.Select(side => side.a.To(side.b)).OrderBy(size => size).ElementAt(sides.Count / 2);
            var grid = new Grid(Math.Max(1, typical * 2));
            var doubled = 0.0;
            for (var i = 0; i < sides.Count; i++)
            {
                var one = sides[i];
                foreach (var j in grid.Near(one.a, one.b, Same))
                {
                    var other = sides[j];
                    double shared;
                    Spot at;
                    if (!Meet(one.a, one.b, other.a, other.b, out shared, out at)) continue;
                    if (shared > 0)
                    {
                        doubled += shared;
                        on.Add(new Spot((one.a.X + one.b.X) / 2, (one.a.Y + one.b.Y) / 2));
                        continue;
                    }
                    if (one.of == other.of)
                    {
                        // Neighbours along one contour meet at their corner: that is the contour going on.
                        var apart = Math.Abs(one.along + one.a.To(at) - (other.along + other.a.To(at)));
                        if (Math.Min(apart, ring[one.of] ? totals[one.of] - apart : apart) <= Same) continue;
                    }
                    cross.Add(at);
                }
                grid.Add(i, one.a, one.b);
            }
            Spread(on);
            Spread(cross);
            return doubled;
        }

        /// <summary>Whether two sides meet: lying on each other for so many mm, or at a point (then 0 mm).</summary>
        private static bool Meet(Spot a, Spot b, Spot c, Spot d, out double shared, out Spot at)
        {
            shared = 0;
            at = a;
            double ux = b.X - a.X, uy = b.Y - a.Y, vx = d.X - c.X, vy = d.Y - c.Y;
            double lu = Math.Sqrt(ux * ux + uy * uy), lv = Math.Sqrt(vx * vx + vy * vy);
            var turn = ux * vy - uy * vx;
            if (Math.Abs(turn) <= 0.03 * lu * lv) // within two degrees of the same direction
            {
                double t0 = ((c.X - a.X) * ux + (c.Y - a.Y) * uy) / lu, t1 = ((d.X - a.X) * ux + (d.Y - a.Y) * uy) / lu;
                double low = Math.Max(0, Math.Min(t0, t1)), high = Math.Min(lu, Math.Max(t0, t1));
                if (high - low <= Same) return false;
                var middle = (low + high) / 2 / lu;
                if (Off(new Spot(a.X + ux * middle, a.Y + uy * middle), c, d) > Same) return false;
                shared = high - low;
                return true;
            }
            var t = ((c.X - a.X) * vy - (c.Y - a.Y) * vx) / turn;
            var s = ((c.X - a.X) * uy - (c.Y - a.Y) * ux) / turn;
            const double edge = 1e-3;
            if (t < -edge / lu || t > 1 + edge / lu || s < -edge / lv || s > 1 + edge / lv) return false;
            at = new Spot(a.X + t * ux, a.Y + t * uy);
            return true;
        }

        /// <summary>Of places next to each other only the first stays.</summary>
        private static void Spread(List<Spot> places)
        {
            const double apart = 0.5;
            var grid = new Grid(apart);
            var kept = new List<Spot>();
            foreach (var spot in places)
            {
                if (grid.Near(spot, spot, apart).Any(i => kept[i].To(spot) < apart)) continue;
                grid.Add(kept.Count, spot, spot);
                kept.Add(spot);
            }
            places.Clear();
            places.AddRange(kept);
        }

        /// <summary>About how wide a hole is at its narrowest: a circle's diameter, a slot's width.</summary>
        private static double Narrow(List<Spot> points)
        {
            var box = Box.Of(points);
            return Math.Min(Math.Min(box.Width, box.Height), 4 * Math.Abs(Area(points)) / Length(points));
        }

        /// <summary>Where two contours run nearer to each other than that, the nearest first, one place for each pair.</summary>
        private static List<(double size, Spot place)> Webs(List<List<Spot>> contours, double thinnest)
        {
            var grid = new Grid(Math.Max(thinnest, 1) * 2);
            var sides = new List<(int of, Spot a, Spot b)>();
            var found = new Dictionary<(int, int), (double size, Spot place)>();
            for (var n = 0; n < contours.Count; n++)
            {
                var from = sides.Count;
                for (var i = 0; i + 1 < contours[n].Count; i++)
                {
                    Spot a = contours[n][i], b = contours[n][i + 1];
                    foreach (var j in grid.Near(a, b, thinnest))
                    {
                        var other = sides[j];
                        var near = new[]
                        {
                            (size: Off(a, other.a, other.b), place: a), (size: Off(b, other.a, other.b), place: b),
                            (size: Off(other.a, a, b), place: other.a), (size: Off(other.b, a, b), place: other.b)
                        }.OrderBy(one => one.size).First();
                        (double size, Spot place) before;
                        if (near.size <= Same || near.size >= thinnest - 0.05 ||
                            found.TryGetValue((other.of, n), out before) && before.size <= near.size) continue;
                        found[(other.of, n)] = near;
                    }
                    sides.Add((n, a, b));
                }
                for (var i = from; i < sides.Count; i++) grid.Add(i, sides[i].a, sides[i].b);
            }
            return found.Values.OrderBy(one => one.size).ToList();
        }

        // ------------------------------------------------------------ measures

        /// <summary>How far a spot is from the side ab.</summary>
        internal static double Off(Spot spot, Spot a, Spot b)
        {
            double dx = b.X - a.X, dy = b.Y - a.Y;
            var length = dx * dx + dy * dy;
            var t = length == 0 ? 0 : Math.Max(0, Math.Min(1, ((spot.X - a.X) * dx + (spot.Y - a.Y) * dy) / length));
            return spot.To(new Spot(a.X + t * dx, a.Y + t * dy));
        }

        private static double Length(List<Spot> points)
        {
            var length = 0.0;
            for (var i = 0; i + 1 < points.Count; i++) length += points[i].To(points[i + 1]);
            return length;
        }

        private static double Area(List<Spot> points)
        {
            var area = 0.0;
            for (var i = 0; i + 1 < points.Count; i++) area += points[i].X * points[i + 1].Y - points[i + 1].X * points[i].Y;
            return area / 2;
        }

        private static Spot Middle(List<Spot> points)
        {
            var box = Box.Of(points);
            return new Spot((box.X0 + box.X1) / 2, (box.Y0 + box.Y1) / 2);
        }

        private struct Box
        {
            public double X0, Y0, X1, Y1;

            public double Width => X1 - X0;
            public double Height => Y1 - Y0;

            public static Box Of(IEnumerable<Spot> points)
            {
                var box = new Box { X0 = double.MaxValue, Y0 = double.MaxValue, X1 = double.MinValue, Y1 = double.MinValue };
                foreach (var spot in points)
                {
                    box.X0 = Math.Min(box.X0, spot.X);
                    box.Y0 = Math.Min(box.Y0, spot.Y);
                    box.X1 = Math.Max(box.X1, spot.X);
                    box.Y1 = Math.Max(box.Y1, spot.Y);
                }
                return box;
            }

            public bool Has(Spot spot)
            {
                return X0 <= spot.X && spot.X <= X1 && Y0 <= spot.Y && spot.Y <= Y1;
            }
        }

        /// <summary>Sides by the squares of a grid they run through, to find neighbours without looking at everything.</summary>
        private sealed class Grid
        {
            private readonly double _size;
            private readonly Dictionary<(long, long), List<int>> _cells = new Dictionary<(long, long), List<int>>();

            public Grid(double size)
            {
                _size = size;
            }

            /// <summary>The squares within that distance of a side: column by column, those of its part in the column.</summary>
            private IEnumerable<(long, long)> Squares(Spot a, Spot b, double within)
            {
                if (a.X > b.X) (a, b) = (b, a);
                var slope = b.X - a.X > 1e-9 ? (b.Y - a.Y) / (b.X - a.X) : 0;
                for (var i = (long)Math.Floor((a.X - within) / _size); i <= (long)Math.Floor((b.X + within) / _size); i++)
                {
                    double y0 = a.Y, y1 = b.Y;
                    if (slope != 0)
                    {
                        y0 = a.Y + (Math.Max(a.X, Math.Min(b.X, i * _size - within)) - a.X) * slope;
                        y1 = a.Y + (Math.Max(a.X, Math.Min(b.X, (i + 1) * _size + within)) - a.X) * slope;
                    }
                    var last = (long)Math.Floor((Math.Max(y0, y1) + within) / _size);
                    for (var j = (long)Math.Floor((Math.Min(y0, y1) - within) / _size); j <= last; j++) yield return (i, j);
                }
            }

            public void Add(int thing, Spot a, Spot b)
            {
                foreach (var square in Squares(a, b, 0))
                {
                    List<int> there;
                    if (!_cells.TryGetValue(square, out there)) _cells[square] = there = new List<int>();
                    there.Add(thing);
                }
            }

            public HashSet<int> Near(Spot a, Spot b, double within)
            {
                var found = new HashSet<int>();
                foreach (var square in Squares(a, b, within))
                {
                    List<int> there;
                    if (_cells.TryGetValue(square, out there)) found.UnionWith(there);
                }
                return found;
            }
        }

        // ------------------------------------------------------------ in words

        private static string Number(double value, int digits)
        {
            return Math.Round(value, digits).ToString("0.##", CultureInfo.InvariantCulture);
        }

        private static string At(Spot spot, int digits)
        {
            return "(" + Number(spot.X, digits) + ", " + Number(spot.Y, digits) + ")";
        }

        private static string At(List<Spot> places)
        {
            return string.Join(", ", places.Take(Shown).Select(spot => At(spot, 1))) +
                   (places.Count > Shown ? " and " + (places.Count - Shown) + " more" : "");
        }

        private static string Counted(int number, string one)
        {
            return number + " " + one + (number == 1 || one == "text" ? "" : one.EndsWith("ch", StringComparison.Ordinal) ? "es" : "s");
        }
    }
}
