using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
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

        /// <summary>What the drawing it was made of measures, mm; what that doesn't show on the screen and yet is in it, said.</summary>
        public (double width, double height)? Drawn;
        public string Unseen;

        /// <summary>A file with more sides than this, its curves flattened, isn't looked at side by side.</summary>
        public long MostSides = 6000000;
    }

    /// <summary>
    /// Reads a DXF back as a cutting table does and tells what would make it stop, cut twice or cut wrong: a contour that
    /// doesn't close, lines on lines, contours that cross, text, a unit that isn't the one asked for, middles that fall
    /// out, places thinner than the plate, what the file has and doesn't show, and what isn't as planned. metalwork's
    /// check_dxf.py tells the same of any file; here it goes with the export, for whoever has no Python to run.
    /// </summary>
    internal sealed class DxfCheck
    {
        /// <summary>How far a flattened curve may leave the true one, and how near two lines are one place, mm.</summary>
        private const double Flat = 0.01;
        private const double Same = Straits.Same;

        /// <summary>Ends this near each other, mm, count as joined.</summary>
        private const double Gap = 0.05;

        /// <summary>How far from the size it was planned at, mm, a file may be.</summary>
        private const double Within = 0.2;

        /// <summary>How many places of one kind of problem are written out.</summary>
        private const int Shown = 5;

        /// <summary>Of more ends than this in one place only the nearest are looked at.</summary>
        private const int MostMeeting = 64;

        /// <summary>The first version whose files name their unit, AutoCAD 2000's.</summary>
        private const string NamesUnit = "AC1015";

        /// <summary>
        /// A spline whose way each program finds itself is told of when it leaves the straight lines between its points by more
        /// than this, mm: less than that no table cuts to.
        /// </summary>
        private const double Guess = 0.2;

        /// <summary>More than this is not looked at line by line: nobody waits minutes for an export.</summary>
        private const long MostBytes = 60L << 20;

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
        private readonly Looking _looking;

        private DxfCheck(DxfPlan plan, Looking looking)
        {
            _plan = plan;
            _looking = looking;
        }

        /// <summary>Look at a file. One that can't be read throws.</summary>
        public static JsonObject Of(string path, DxfPlan plan, Looking looking = null)
        {
            if (new FileInfo(path).Length > MostBytes)
                throw new InvalidDataException("it is too large to be looked at line by line");
            looking = looking ?? new Looking();
            return looking.Do(() => new DxfCheck(plan, looking).Look(path));
        }

        private JsonObject Look(string path)
        {
            var asked = Units.First(one => one.Value.name == _plan.Unit);
            var mm = asked.Value.mm;
            var file = new DxfFile(path, Flat / mm, _looking);
            var said = new JsonObject { ["clean"] = false };

            var layers = new JsonObject();
            foreach (var layer in file.Lines.GroupBy(line => line.layer)) layers[layer.Key] = layer.Count();
            var aside = 0;
            var lines = file.Lines.Select(line => line.points).ToList();
            var unread = file.Unread.OrderBy(one => one.Key.what, StringComparer.Ordinal).ToList();
            var hidden = file.Hidden.Sum(one => one.Value);
            var guessed = file.Guessed.Where(one => one.off * mm > Guess).OrderByDescending(one => one.off).ToList();
            if (_plan.Cut != null)
            {
                var there = layers.Keys.Concat(unread.Select(one => one.Key.layer)).Concat(file.Hidden.Keys).Distinct().ToList();
                var known = new HashSet<string>(there.Concat(file.Named), StringComparer.OrdinalIgnoreCase);
                var missing = _plan.Cut.Where(name => !known.Contains(name)).ToList();
                if (missing.Count > 0)
                    _problems.Add("no layer " + string.Join(", ", missing) + " in it: what it has lies on " +
                                  (there.Count == 0 ? "none" : string.Join(", ", there)));
                var wanted = new HashSet<string>(_plan.Cut, StringComparer.OrdinalIgnoreCase);
                lines = file.Lines.Where(line => wanted.Contains(line.layer)).Select(line => line.points).ToList();
                aside = file.Lines.Count - lines.Count + unread.Where(one => !wanted.Contains(one.Key.layer)).Sum(one => one.Value);
                unread.RemoveAll(one => !wanted.Contains(one.Key.layer));
                guessed.RemoveAll(one => !wanted.Contains(one.layer));
                var shown = file.Hidden.Where(one => wanted.Contains(one.Key)).Sum(one => one.Value);
                aside += hidden - shown;
                hidden = shown;
            }

            if (file.Unit == 0) Unsaid(file.Version);
            else if (file.Unit != asked.Key)
                _problems.Add("the file says its unit is " +
                              (Units.TryGetValue(file.Unit, out var other) ? other.name : "no. " + file.Unit) + ", not " +
                              _plan.Unit);
            foreach (var one in unread)
                _problems.Add(Counted(one.Value, one.Key.what) + " on layer " + one.Key.layer + ": " +
                              (one.Key.what == DxfFile.Gone || one.Key.what == DxfFile.Linked
                                  ? "what it shows isn't there to be cut; put it into the drawing, and export that anew"
                                  : "nothing to cut; make it curves, or keep it out of the file"));
            if (guessed.Count > 0)
                _problems.Add(Counted(guessed.Count, "spline") + " told only by points to go through: how to bend between them each " +
                              "program decides itself, by as much as " + Number(guessed[0].off * mm, 1) + " mm from a straight line at " +
                              At(guessed.Select(one => new Spot(one.at.X * mm, one.at.Y * mm)).ToList()) + "; export the drawing with polylines instead");
            if (hidden > 0)
                _problems.Add((hidden == 1 ? "1 line or text" : hidden + " lines and texts") + " not shown (on a layer that " +
                              "is off or frozen, or beside the drawing): not measured, and a table's program may cut them; " +
                              "keep them out of the file");

            if (_plan.Unseen != null) _notes.Add(_plan.Unseen);

            // All it shows against all that was drawn, whatever of it is cut.
            if (_plan.Drawn != null && file.Lines.Count > 0)
                Compare(Scaled(Box.Of(file.Lines.SelectMany(line => line.points)), mm), _plan.Drawn.Value);
            if (mm != 1)
                lines = lines.Select(points => points.Select(spot => new Spot(spot.X * mm, spot.Y * mm)).ToList()).ToList();
            var whole = lines.Where(points => Contours.Length(points) > 1e-3).ToList();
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
            var meets = new List<Spot>();
            var opened = new List<List<Spot>>();
            var closed = Chained(lines, opened, meets);
            foreach (var points in opened.Take(Shown))
            {
                Spot from = points[0], to = points[points.Count - 1];
                _problems.Add("open contour: from " + At(from, 2) + " to " + At(to, 2) + ", " + Number(from.To(to), 2) +
                              " mm apart, " + Number(Contours.Length(points), 1) + " mm long");
            }
            if (opened.Count > Shown) _problems.Add(opened.Count - Shown + " more open contours");
            if (meets.Count > 0)
                _problems.Add("more than two lines meet at " + At(meets) + ": which way the cut goes on is a guess");

            var all = closed.Concat(opened).ToList();
            var sides = all.Sum(points => (long)points.Count);
            if (sides > _plan.MostSides)
                _problems.Add("too many lines (" + sides + " once its curves are flattened) to look for doubled and crossing " +
                              "ones and for thin places: put less into one file");
            else
            {
                Spread on = new Spread(), cross = new Spread();
                var doubled = Conflicts(all, on, cross);
                if (on.Kept.Count > 0)
                    _problems.Add(Number(doubled, 1) + " mm of lines lie on other lines, cut twice: near " + At(on.Kept));
                if (cross.Kept.Count > 0) _problems.Add("contours cross or touch at " + At(cross.Kept));
            }

            int[] holders;
            var levels = Contours.Nested(closed, out holders, _looking);
            var pieces = closed.Where((_, i) => levels[i] % 2 == 0).ToList();
            var holes = closed.Where((_, i) => levels[i] % 2 != 0).ToList();
            var loose = closed.Where((_, i) => levels[i] > 0 && levels[i] % 2 == 0).ToList();

            var box = Box.Of(all.SelectMany(points => points));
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
                           At(loose.Select(points => Box.Of(points).Middle).ToList());
                if (_plan.Pieces == pieces.Count) _notes.Add(told);
                else _problems.Add(told + "; a letter's middle needs bridges, a part nested there is counted by 'pieces'");
            }

            double? narrowest = null;
            if (sides <= _plan.MostSides)
            {
                var thin = new ThinPlaces(closed, levels, holders, _plan.Thickness, _looking);
                var plate = "the " + Number(_plan.Thickness, 2) + " mm plate";
                Thin(Counted(thin.Holes.Count, "hole") + " narrower than " + plate, thin.Holes);
                Thin("steel thinner than " + plate + " in " + Counted(thin.Steel.Count, "place"), thin.Steel);
                Thin(Counted(thin.Gaps.Count, "gap") + " narrower than " + plate, thin.Gaps);
                narrowest = thin.NarrowestHole;
            }

            said["widthMm"] = Math.Round(box.Width, 2);
            said["heightMm"] = Math.Round(box.Height, 2);
            said["pieces"] = pieces.Count;
            said["holes"] = holes.Count;
            said["cutMetres"] = Math.Round(all.Sum(Contours.Length) / 1000, 2);
            if (narrowest != null) said["narrowestHoleMm"] = Math.Round(narrowest.Value, 1);
            if (pieces.Count > 1)
            {
                var sizes = pieces.Select(points => Box.Of(points))
                    .GroupBy(one => Number(one.Width, 1) + " x " + Number(one.Height, 1))
                    .OrderByDescending(one => one.Count()).ToList();
                var told = sizes.Take(12).Select(one => (JsonValue)(one.Key + (one.Count() > 1 ? " (" + one.Count() + ")" : "")));
                said["pieceSizesMm"] = new JsonArray(told.ToArray());
            }
        }

        private void Thin(string what, List<(double size, Spot place)> found)
        {
            if (found.Count > 0)
                _thin.Add(what + ", from " + Number(found[0].size, 1) + " mm: at " + At(found.Select(one => one.place).ToList()));
        }

        private static Box Scaled(Box box, double by)
        {
            return new Box { X0 = box.X0 * by, Y0 = box.Y0 * by, X1 = box.X1 * by, Y1 = box.Y1 * by };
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
        private List<List<Spot>> Chained(List<List<Spot>> lines, List<List<Spot>> opened, List<Spot> meets)
        {
            bool Ring(List<Spot> points) => points.Count > 3 && points[0].To(points[points.Count - 1]) <= Math.Min(Gap, Same);
            var closed = lines.Where(Ring).ToList();
            var loose = lines.Where(points => !Ring(points)).ToList();
            // Of line n, its start is end 2n and its other end 2n + 1.
            Spot End(int end) => end % 2 == 0 ? loose[end / 2][0] : loose[end / 2][loose[end / 2].Count - 1];
            var ends = loose.Count * 2;
            var grid = new Grid(Math.Max(Gap, Same) * 4);
            for (var end = 0; end < ends; end++) grid.Add(end, End(end), End(end));
            List<(double apart, int one, int other)> pairs = new List<(double, int, int)>(), nearest = new List<(double, int, int)>();
            var others = new List<int>();
            for (var end = 0; end < ends; end++)
            {
                var here = End(end);
                grid.Near(here, here, Gap, others);
                _looking.GoOn(1 + others.Count);
                others.RemoveAll(o => o == end || End(o).To(here) > Gap);
                if (others.Count > 1 && others.All(o => end < o)) meets.Add(here);
                nearest.Clear();
                for (var n = others.Count - 1; n >= 0; n--) // the first to be put in the grid come last out of it
                {
                    var one = (apart: End(others[n]).To(here), end, others[n]);
                    if (others[n] < end || nearest.Count == MostMeeting && one.CompareTo(nearest[MostMeeting - 1]) > 0) continue;
                    if (nearest.Count == MostMeeting) nearest.RemoveAt(MostMeeting - 1);
                    var at = nearest.BinarySearch(one);
                    nearest.Insert(at < 0 ? ~at : at, one);
                }
                pairs.AddRange(nearest);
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

        // ------------------------------------------------------------ what is wrong

        /// <summary>Where lines lie on each other (how many mm, near where) and where contours cross or touch.</summary>
        private double Conflicts(List<List<Spot>> contours, Spread on, Spread cross)
        {
            var sides = new List<(int of, int at, double along)>();
            var totals = new double[contours.Count];
            for (var n = 0; n < contours.Count; n++)
                for (var i = 0; i + 1 < contours[n].Count; i++)
                {
                    var size = contours[n][i].To(contours[n][i + 1]);
                    if (size > 1e-6) sides.Add((n, i, totals[n]));
                    totals[n] += size;
                }
            if (sides.Count == 0) return 0;
            var sizes = sides.Select(side => contours[side.of][side.at].To(contours[side.of][side.at + 1])).ToArray();
            Array.Sort(sizes);
            var grid = new Grid(Math.Max(1, sizes[sizes.Length / 2] * 2), totals.Sum());
            var near = new List<int>();
            var doubled = 0.0;
            for (var i = 0; i < sides.Count; i++)
            {
                var (of, at, along) = sides[i];
                Spot a = contours[of][at], b = contours[of][at + 1];
                grid.Near(a, b, Same, near);
                foreach (var j in near)
                {
                    _looking.GoOn();
                    var other = sides[j];
                    Spot c = contours[other.of][other.at], d = contours[other.of][other.at + 1];
                    double shared;
                    Spot place;
                    var meet = Meet(a, b, c, d, out shared, out place);
                    if (!meet && !Touch(a, b, c, d, out place)) continue;
                    if (shared > 0)
                    {
                        doubled += shared;
                        on.Add(new Spot((a.X + b.X) / 2, (a.Y + b.Y) / 2));
                        continue;
                    }
                    if (of == other.of)
                    {
                        // Neighbours along one contour meet at their corner: that is the contour going on. So it is where it
                        // comes near itself round no more than a jag.
                        var apart = Math.Abs(along + a.To(place) - (other.along + c.To(place)));
                        var ring = contours[of][0].To(contours[of][contours[of].Count - 1]) <= Same;
                        if (Math.Min(apart, ring ? totals[of] - apart : apart) <= (meet ? Same : 2 * Straits.Deep)) continue;
                    }
                    cross.Add(place);
                }
                grid.Add(i, a, b);
            }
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
                if (Contours.Off(new Spot(a.X + ux * middle, a.Y + uy * middle), c, d) > Same) return false;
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

        /// <summary>Whether two sides that don't meet come so near each other that the cuts run into one.</summary>
        private static bool Touch(Spot a, Spot b, Spot c, Spot d, out Spot at)
        {
            at = a;
            return Math.Max(Math.Min(a.X, b.X), Math.Min(c.X, d.X)) - Math.Min(Math.Max(a.X, b.X), Math.Max(c.X, d.X)) <= Same &&
                   Math.Max(Math.Min(a.Y, b.Y), Math.Min(c.Y, d.Y)) - Math.Min(Math.Max(a.Y, b.Y), Math.Max(c.Y, d.Y)) <= Same &&
                   Contours.Apart(a, b, c, d, out at) <= Same;
        }

        /// <summary>Places, of those next to each other only the first.</summary>
        private sealed class Spread
        {
            private const double Apart = 0.5;

            private readonly Grid _grid = new Grid(Apart);
            private readonly List<int> _near = new List<int>();

            public readonly List<Spot> Kept = new List<Spot>();

            public void Add(Spot spot)
            {
                _grid.Near(spot, spot, Apart, _near);
                if (_near.Any(i => Kept[i].To(spot) < Apart)) return;
                _grid.Add(Kept.Count, spot, spot);
                Kept.Add(spot);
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
            if (number == 1 || one == "text") return number + " " + one;
            var name = Regex.Match(one, "^.*?(?= of | that |$)").Value; // objects of another program, blocks that aren't there
            return number + " " + name + (name.EndsWith("ch", StringComparison.Ordinal) ? "es" : "s") + one.Substring(name.Length).Replace("isn't", "aren't");
        }
    }
}
