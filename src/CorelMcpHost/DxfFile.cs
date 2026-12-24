using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace CorelMcp.Host
{
    /// <summary>A place in a drawing.</summary>
    internal struct Spot : IEquatable<Spot>
    {
        public readonly double X, Y;

        public Spot(double x, double y)
        {
            X = x;
            Y = y;
        }

        public double To(Spot other)
        {
            var dx = other.X - X;
            var dy = other.Y - Y;
            return Math.Sqrt(dx * dx + dy * dy);
        }

        public bool Equals(Spot other)
        {
            return X == other.X && Y == other.Y;
        }

        public override bool Equals(object other)
        {
            return other is Spot spot && Equals(spot);
        }

        public override int GetHashCode()
        {
            return (X, Y).GetHashCode();
        }
    }

    /// <summary>
    /// A DXF as a cutting table's program takes it in: the unit it names, and every line it shows, blocks put in their
    /// places and curves flattened. What no table can follow (text, a hatch), and what the file has and doesn't show, is
    /// counted.
    /// </summary>
    internal sealed class DxfFile
    {
        /// <summary>What is drawn and nothing a table can cut, as people call it.</summary>
        private static readonly Dictionary<string, string> NotCut = new Dictionary<string, string>
        {
            { "TEXT", "text" }, { "MTEXT", "text" }, { "ATTRIB", "text" }, { "ATTDEF", "text" }, { "HATCH", "hatch" },
            { "SOLID", "filled area" }, { "TRACE", "filled area" }, { "WIPEOUT", "filled area" }, { "IMAGE", "picture" },
            { "OLE2FRAME", "picture" }, { "DIMENSION", "dimension" }, { "LEADER", "leader" }, { "MULTILEADER", "leader" },
            { "MLINE", "multiline" }, { "3DFACE", "3D face" }, { "3DSOLID", "3D solid" }, { "REGION", "region" },
            { "BODY", "3D solid" }
        };

        private static readonly HashSet<string> Undrawn = new HashSet<string>
        {
            "POINT", "VIEWPORT", "SEQEND", "VERTEX", "ACAD_PROXY_ENTITY"
        };

        /// <summary>A letter an older DXF, which has no Unicode, spells out.</summary>
        private static readonly Regex Spelled = new Regex(@"\\U\+([0-9A-Fa-f]{4})");

        /// <summary>The code page a file from before 2007 names, when it has any letters of its own.</summary>
        private static readonly Regex CodePage = new Regex(@"\$DWGCODEPAGE\s+3\s+[A-Z_]*(\d{3,5})", RegexOptions.IgnoreCase);

        /// <summary>
        /// All it shows may have so many points once its curves are flattened, a line counted as some more of them, and one
        /// arc so many: a small file can lay one block down a billion times.
        /// </summary>
        private const long MostPoints = 20000000;
        private const int ALine = 6;
        private const int MostOfAnArc = 100000;

        /// <summary>No program bends a spline by more points at a time; and nothing lies farther out than this.</summary>
        private const int MostDegree = 50;
        private const double Farthest = 1e12;

        /// <summary>How far a flattened curve may leave the true one, in the file's units.</summary>
        private readonly double _flat;
        private readonly Looking _looking;
        private long _points;

        private readonly Dictionary<string, string> _header = new Dictionary<string, string>();
        private readonly Dictionary<string, Block> _blocks = new Dictionary<string, Block>();
        private readonly List<Entity> _entities = new List<Entity>();

        /// <summary>Its layers nobody sees: off (a colour below nothing) or frozen, and the frozen ones alone.</summary>
        private readonly HashSet<string> _off = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _frozen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>The layers its table names, drawn on or not.</summary>
        public readonly List<string> Named = new List<string>();

        /// <summary>Every line shown, with the layer it is on.</summary>
        public readonly List<(string layer, List<Spot> points)> Lines = new List<(string, List<Spot>)>();

        /// <summary>What was drawn and can't be cut: what it is, its layer, how many.</summary>
        public readonly Dictionary<(string what, string layer), int> Unread = new Dictionary<(string, string), int>();

        /// <summary>By layer: how many lines and texts the file has there and doesn't show.</summary>
        public readonly Dictionary<string, int> Hidden = new Dictionary<string, int>();

        /// <summary>The unit it names ($INSUNITS), 0 for none; and its version ($ACADVER).</summary>
        public int Unit
        {
            get
            {
                string said;
                double number;
                return _header.TryGetValue("$INSUNITS", out said) && Parse(said, out number) ? (int)number : 0;
            }
        }

        public string Version
        {
            get
            {
                string said;
                return _header.TryGetValue("$ACADVER", out said) ? said : "";
            }
        }

        private sealed class Entity
        {
            public string Kind;
            public readonly List<(int code, string value)> Data = new List<(int, string)>();

            public double Number(int code, double usual = 0)
            {
                foreach (var one in Data)
                    if (one.code == code) return Value(one.value);
                return usual;
            }

            public string Word(int code, string usual = "")
            {
                foreach (var one in Data)
                    if (one.code == code) return one.value;
                return usual;
            }

            public List<double> All(int code)
            {
                return Data.Where(one => one.code == code).Select(one => Value(one.value)).ToList();
            }

            /// <summary>Whether it faces down: then the x of the plane it is given in runs the other way.</summary>
            public bool Down => Number(230, 1) < 0;
        }

        private sealed class Block
        {
            public string Name = "";
            public double X, Y;
            public readonly List<Entity> Entities = new List<Entity>();
        }

        /// <param name="path">The file.</param>
        /// <param name="flat">How far a flattened curve may leave the true one, in the file's units.</param>
        /// <param name="looking">Whether to go on.</param>
        public DxfFile(string path, double flat, Looking looking)
        {
            _flat = flat;
            _looking = looking;
            Sort(Groups(path));
            Trace(_entities, spot => spot, null, 0, false);
        }

        // ------------------------------------------------------------ the file

        private List<(int code, string value)> Groups(string path)
        {
            _looking.Room(3 * new FileInfo(path).Length); // its bytes, and its letters, which take two each
            var raw = File.ReadAllBytes(path);
            if (raw.Length > 18 && Encoding.ASCII.GetString(raw, 0, 18) == "AutoCAD Binary DXF")
                throw new InvalidDataException("it is a binary DXF, not a text one");
            var pairs = new List<(int, string)>();
            using (var lines = new StringReader(Text(raw)))
            {
                for (string code, value; (code = lines.ReadLine()) != null && (value = lines.ReadLine()) != null;)
                {
                    _looking.GoOn();
                    int number;
                    if (!int.TryParse(code.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out number))
                        throw new InvalidDataException("\"" + Short(code) + "\" is no DXF group code");
                    if (number == 0 && value.Trim() == "EOF") break;
                    _looking.Put(pairs, (number, value.Trim()), 16);
                }
            }
            if (!pairs.Take(50).Contains((0, "SECTION"))) throw new InvalidDataException("there is no DXF section in it");
            return pairs;
        }

        /// <summary>The file's text: UTF-8, or in the code page it names, as those before 2007 are.</summary>
        private static string Text(byte[] raw)
        {
            try { return new UTF8Encoding(false, true).GetString(raw).TrimStart('\uFEFF'); }
            catch (DecoderFallbackException) { }
            var text = Encoding.GetEncoding(1252).GetString(raw);
            var named = CodePage.Match(text);
            if (!named.Success) return text;
            try { return Encoding.GetEncoding(int.Parse(named.Groups[1].Value, CultureInfo.InvariantCulture)).GetString(raw); }
            catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException) { return text; }
        }

        private static string Short(string text)
        {
            return text.Length <= 40 ? text : text.Substring(0, 40) + "...";
        }

        /// <summary>The header's variables, the layers, the blocks and what is drawn, each with its own groups.</summary>
        private void Sort(List<(int code, string value)> groups)
        {
            var layers = new List<Entity>();
            string section = null, variable = null;
            Block block = null;
            Entity current = null;
            foreach (var (code, value) in groups)
            {
                _looking.GoOn();
                if (code == 0)
                {
                    current = null;
                    if (value == "SECTION") section = "";
                    else if (value == "ENDSEC") section = null;
                    else if (section == "TABLES" && value == "LAYER") layers.Add(current = new Entity { Kind = value });
                    else if (section == "BLOCKS" && value == "BLOCK") block = new Block();
                    else if (section == "BLOCKS" && value == "ENDBLK")
                    {
                        if (block != null) _blocks[block.Name] = block;
                        block = null;
                    }
                    else if (section == "ENTITIES" || section == "BLOCKS" && block != null)
                    {
                        current = new Entity { Kind = value };
                        (section == "ENTITIES" ? _entities : block.Entities).Add(current);
                    }
                }
                else if (section == "") section = value;
                else if (section == "HEADER")
                {
                    if (code == 9) variable = value;
                    else if (variable != null && !_header.ContainsKey(variable)) _header[variable] = value;
                }
                else if (current != null) current.Data.Add((code, value));
                else if (block != null)
                {
                    if (code == 2) block.Name = value;
                    else if (code == 10) block.X = Value(value);
                    else if (code == 20) block.Y = Value(value);
                }
            }
            foreach (var layer in layers)
            {
                var name = Lettered(layer.Word(2));
                Named.Add(name);
                if (((int)layer.Number(70) & 1) != 0) _frozen.Add(name);
                if (layer.Number(62, 7) < 0 || _frozen.Contains(name)) _off.Add(name);
            }
        }

        private static string Lettered(string name)
        {
            return Spelled.Replace(name, one => ((char)Convert.ToInt32(one.Groups[1].Value, 16)).ToString());
        }

        private static bool Parse(string text, out double number)
        {
            // Some words are none too: NaN, Infinity.
            return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out number) && Math.Abs(number) <= double.MaxValue;
        }

        private static double Value(string text)
        {
            double number;
            if (Parse(text, out number)) return number;
            throw new InvalidDataException("\"" + Short(text) + "\" stands where a number belongs");
        }

        // ------------------------------------------------------------ what is drawn

        private void Trace(List<Entity> entities, Func<Spot, Spot> place, string layer, int depth, bool unseen)
        {
            _looking.GoOn();
            for (var i = 0; i < entities.Count; i++)
            {
                _looking.GoOn();
                var entity = entities[i];
                var corners = new List<Entity>();
                if (entity.Kind == "POLYLINE")
                    while (i + 1 < entities.Count && entities[i + 1].Kind == "VERTEX") corners.Add(entities[++i]);
                var own = Lettered(entity.Word(8, "0"));
                if (layer != null && own == "0") own = layer; // layer 0 in a block is the layer the block is put on
                // 60: invisible; 67: on the sheet round the drawing, not in it.
                var hidden = unseen || entity.Number(60) == 1 || entity.Number(67) == 1;
                if (entity.Kind == "INSERT")
                {
                    Block block;
                    if (depth > 8 || !_blocks.TryGetValue(entity.Word(2), out block))
                    {
                        Count("block that isn't in the file", own, hidden);
                        continue;
                    }
                    hidden |= _frozen.Contains(own); // frozen, it takes all of the block with it; off, only its own
                    for (var column = 0; column < Math.Max(1, (int)entity.Number(70, 1)); column++)
                        for (var row = 0; row < Math.Max(1, (int)entity.Number(71, 1)); row++)
                            Trace(block.Entities, Inserted(entity, block, place, column, row), own, depth + 1, hidden);
                    continue;
                }
                hidden |= _off.Contains(own);
                var points = Drawn(entity, corners);
                if (points == null)
                {
                    string what;
                    if (!Undrawn.Contains(entity.Kind))
                        Count(NotCut.TryGetValue(entity.Kind, out what) ? what : entity.Kind, own, hidden);
                }
                else if (points.Count > 1)
                    if (hidden) Count(null, own, true);
                    else
                    {
                        Take(ALine + points.Count);
                        points = points.Select(place).ToList();
                        if (!points.All(spot => Math.Abs(spot.X) < Farthest && Math.Abs(spot.Y) < Farthest))
                            throw new InvalidDataException("a line in it lies nowhere: its numbers are too large");
                        Lines.Add((own, points));
                    }
            }
        }

        /// <summary>So many points more, before there are any.</summary>
        private void Take(int points)
        {
            _looking.GoOn(points);
            if ((_points += points) > MostPoints) throw new InvalidDataException("there is more in it than can be looked at");
        }

        private void Count(string what, string layer, bool hidden)
        {
            int before;
            if (hidden) Hidden[layer] = Hidden.TryGetValue(layer, out before) ? before + 1 : 1;
            else Unread[(what, layer)] = Unread.TryGetValue((what, layer), out before) ? before + 1 : 1;
        }

        /// <summary>Where a point of a block comes to lie in the drawing.</summary>
        private static Func<Spot, Spot> Inserted(Entity insert, Block block, Func<Spot, Spot> place, int column, int row)
        {
            double sx = insert.Number(41, 1), sy = insert.Number(42, 1);
            if (sx == 0) sx = 1;
            if (sy == 0) sy = 1;
            var turn = insert.Number(50) * Math.PI / 180;
            double cos = Math.Cos(turn), sin = Math.Sin(turn);
            double dx = column * insert.Number(44), dy = row * insert.Number(45);
            double atX = insert.Number(10), atY = insert.Number(20);
            var down = insert.Down;
            return spot =>
            {
                double x = (spot.X - block.X) * sx + dx, y = (spot.Y - block.Y) * sy + dy;
                double turnedX = x * cos - y * sin + atX, turnedY = x * sin + y * cos + atY;
                return place(new Spot(down ? -turnedX : turnedX, turnedY));
            };
        }

        /// <summary>An entity's points; null when it is nothing a table can follow.</summary>
        private List<Spot> Drawn(Entity entity, List<Entity> corners)
        {
            List<Spot> points;
            switch (entity.Kind)
            {
                case "LINE":
                    return new List<Spot>
                    {
                        new Spot(entity.Number(10), entity.Number(20)), new Spot(entity.Number(11), entity.Number(21))
                    };
                case "SPLINE": return Spline(entity);
                case "ELLIPSE": return Ellipse(entity);
                case "CIRCLE":
                    points = Arc(entity.Number(10), entity.Number(20), entity.Number(40), 0, 2 * Math.PI);
                    points[points.Count - 1] = points[0];
                    break;
                case "ARC":
                    double start = entity.Number(50) * Math.PI / 180, end = entity.Number(51) * Math.PI / 180;
                    var sweep = (end - start) % (2 * Math.PI);
                    if (sweep <= 0) sweep += 2 * Math.PI;
                    points = Arc(entity.Number(10), entity.Number(20), entity.Number(40), start, sweep);
                    break;
                case "LWPOLYLINE":
                    var flat = new List<double[]>();
                    foreach (var (code, value) in entity.Data)
                        if (code == 10) flat.Add(new[] { Value(value), 0, 0 });
                        else if ((code == 20 || code == 42) && flat.Count > 0)
                            flat[flat.Count - 1][code == 20 ? 1 : 2] = Value(value);
                    points = Bulged(flat, ((int)entity.Number(70) & 1) != 0);
                    break;
                case "POLYLINE":
                    var flags = (int)entity.Number(70);
                    if ((flags & (16 | 64)) != 0) return null; // a mesh
                    // 16: a corner of the frame a smoothed polyline was drawn on, not of the line itself.
                    points = Bulged(corners.Where(corner => ((int)corner.Number(70) & 16) == 0)
                        .Select(corner => new[] { corner.Number(10), corner.Number(20), corner.Number(42) }).ToList(),
                        (flags & 1) != 0);
                    if ((flags & 8) != 0) return points; // a polyline in space lies in no plane of its own
                    break;
                default: return null;
            }
            return entity.Down ? points.Select(spot => new Spot(-spot.X, spot.Y)).ToList() : points;
        }

        private List<Spot> Arc(double cx, double cy, double r, double start, double sweep)
        {
            var step = r > _flat ? 2 * Math.Acos(Math.Max(0, 1 - _flat / r)) : Math.PI / 2;
            var count = (int)Math.Max(2, Math.Min(MostOfAnArc, Math.Ceiling(Math.Abs(sweep) / step)));
            var points = new List<Spot>(count + 1);
            for (var i = 0; i <= count; i++)
            {
                var angle = start + sweep * i / count;
                points.Add(new Spot(cx + r * Math.Cos(angle), cy + r * Math.Sin(angle)));
            }
            return points;
        }

        /// <summary>A polyline's corners (x, y, bulge) as points, its bulges as arcs.</summary>
        private List<Spot> Bulged(List<double[]> corners, bool closed)
        {
            var points = new List<Spot>();
            var sides = closed ? corners.Count : corners.Count - 1;
            for (var i = 0; i < sides; i++)
            {
                var from = corners[i];
                var to = corners[(i + 1) % corners.Count];
                double x1 = from[0], y1 = from[1], x2 = to[0], y2 = to[1], bulge = from[2];
                points.Add(new Spot(x1, y1));
                var chord = new Spot(x1, y1).To(new Spot(x2, y2));
                if (Math.Abs(bulge) > 1e-9 && chord > 1e-9)
                {
                    var sweep = 4 * Math.Atan(bulge);
                    var r = chord / (2 * Math.Sin(Math.Abs(sweep) / 2));
                    var away = r * Math.Cos(Math.Abs(sweep) / 2) * (bulge > 0 ? 1 : -1);
                    var cx = (x1 + x2) / 2 - (y2 - y1) / chord * away;
                    var cy = (y1 + y2) / 2 + (x2 - x1) / chord * away;
                    var arc = Arc(cx, cy, r, Math.Atan2(y1 - cy, x1 - cx), sweep);
                    points.AddRange(arc.Skip(1).Take(arc.Count - 2));
                }
                if (i == sides - 1) points.Add(new Spot(x2, y2));
            }
            return points;
        }

        /// <summary>Points of a curve through its stops, halved until none leaves it by more than is allowed.</summary>
        private List<Spot> Sampled(Func<double, Spot> at, IList<double> stops)
        {
            var points = new List<Spot> { at(stops[0]) };
            void Halve(double t0, Spot p0, double t1, Spot p1, int depth)
            {
                Take(1);
                var middle = (t0 + t1) / 2;
                var p = at(middle);
                var far = Math.Max(Contours.Off(p, p0, p1),
                    Math.Max(Contours.Off(at((t0 + middle) / 2), p0, p1), Contours.Off(at((middle + t1) / 2), p0, p1)));
                if (depth < 14 && (far > _flat || depth < 1))
                {
                    Halve(t0, p0, middle, p, depth + 1);
                    Halve(middle, p, t1, p1, depth + 1);
                }
                else points.Add(p1);
            }
            for (var i = 0; i + 1 < stops.Count; i++)
                if (stops[i + 1] > stops[i]) Halve(stops[i], at(stops[i]), stops[i + 1], at(stops[i + 1]), 0);
            return points;
        }

        /// <summary>A spline by de Boor's algorithm; one given by its fit points alone runs straight between them.</summary>
        private List<Spot> Spline(Entity entity)
        {
            var degree = (int)entity.Number(71, 3);
            var knots = entity.All(40);
            var weights = entity.All(41);
            var control = entity.All(10).Zip(entity.All(20), (x, y) => new Spot(x, y)).ToList();
            if (control.Count == 0) return entity.All(11).Zip(entity.All(21), (x, y) => new Spot(x, y)).ToList();
            if (degree < 1 || degree > MostDegree || knots.Count != control.Count + degree + 1)
                throw new InvalidDataException("a spline's knots don't match its points");
            if (weights.Count != control.Count) weights = control.Select(_ => 1.0).ToList();
            var spans = Enumerable.Range(degree, control.Count - degree).Where(i => knots[i + 1] > knots[i]).ToList();
            if (spans.Count == 0) throw new InvalidDataException("a spline has no length");
            Spot At(double t)
            {
                int low = 0, high = spans.Count - 1; // the first span that ends at t or past it
                while (low < high)
                {
                    var middle = (low + high) / 2;
                    if (t <= knots[spans[middle] + 1]) high = middle;
                    else low = middle + 1;
                }
                var k = spans[low];
                var d = new double[degree + 1][];
                for (var j = 0; j <= degree; j++)
                {
                    var from = k - degree + j;
                    d[j] = new[] { control[from].X * weights[from], control[from].Y * weights[from], weights[from] };
                }
                for (var r = 1; r <= degree; r++)
                    for (var j = degree; j >= r; j--)
                    {
                        var first = knots[j + k - degree];
                        var a = (t - first) / (knots[j + 1 + k - r] - first);
                        for (var n = 0; n < 3; n++) d[j][n] = (1 - a) * d[j - 1][n] + a * d[j][n];
                    }
                return new Spot(d[degree][0] / d[degree][2], d[degree][1] / d[degree][2]);
            }
            return Sampled(At, spans.Select(i => knots[i]).Concat(new[] { knots[spans[spans.Count - 1] + 1] }).ToList());
        }

        private List<Spot> Ellipse(Entity entity)
        {
            double cx = entity.Number(10), cy = entity.Number(20), mx = entity.Number(11), my = entity.Number(21);
            var ratio = entity.Number(40) * (entity.Down ? -1 : 1);
            double start = entity.Number(41), end = entity.Number(42, 2 * Math.PI);
            if (end <= start) end += 2 * Math.PI;
            return Sampled(t => new Spot(cx + Math.Cos(t) * mx - Math.Sin(t) * ratio * my,
                                         cy + Math.Cos(t) * my + Math.Sin(t) * ratio * mx),
                Enumerable.Range(0, 9).Select(i => start + (end - start) * i / 8).ToList());
        }
    }
}
