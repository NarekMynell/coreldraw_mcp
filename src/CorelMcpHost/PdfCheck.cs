using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using CorelMcp.Json;

namespace CorelMcp.Host
{
    /// <summary>What a PDF is held to. What nobody said isn't looked at.</summary>
    internal sealed class PdfPlan
    {
        /// <summary>What each of its pages measures in the drawing, or all of them in the brief, mm.</summary>
        public List<(double width, double height)> Drawn;
        public (double width, double height)? Size;

        /// <summary>How far it goes on round a page, mm.</summary>
        public double? Bleed;

        /// <summary>cmyk, rgb or gray: nothing in other colours, named inks aside.</summary>
        public string Colors;

        /// <summary>No text in it, only outlines.</summary>
        public bool Curves;

        /// <summary>x1a, x3, x4.</summary>
        public string Standard;

        /// <summary>The fewest dots an inch a picture may have, as large as it is printed.</summary>
        public double Dpi;
    }

    /// <summary>
    /// Reads a PDF back as a print shop does before it takes a job, and tells what the shop would call about: a size or a
    /// bleed that isn't the one asked for, a picture or a background that ends at the cut line, colours of a screen, letters
    /// that aren't in the file, coarse pictures, lines too thin to print.
    /// </summary>
    internal sealed class PdfCheck
    {
        /// <summary>How near two places are one, mm; and how far past the cut a thing may end and still end at it.</summary>
        private const double Same = 0.1;
        private const double Short = 0.5;

        /// <summary>How far from the size it was planned at, mm, a page may be.</summary>
        private const double Within = 0.2;

        /// <summary>The thinnest line that prints for sure, mm: a quarter of a point.</summary>
        private const double Thinnest = 0.088;

        /// <summary>More ink than this in one place, %, dries badly on most papers.</summary>
        private const double MostInk = 300;

        private const int Shown = 5;

        private static readonly (string name, string says)[] Standards =
        {
            ("x1a", "PDF/X-1a"), ("x3", "PDF/X-3"), ("x4", "PDF/X-4")
        };

        private readonly PdfPlan _plan;
        private readonly PdfFile _file;
        private readonly List<string> _problems = new List<string>();
        private readonly List<string> _notes = new List<string>();

        private readonly Dictionary<string, int> _inks = new Dictionary<string, int>();
        private readonly List<string> _wrong = new List<string>();
        private int _wrongs;
        private readonly HashSet<string> _outside = new HashSet<string>(), _inside = new HashSet<string>();
        private readonly Places _coarse = new Places(), _thin = new Places(), _lost = new Places(), _every = new Places();
        private readonly List<string> _ends = new List<string>(), _stops = new List<string>(), _empty = new List<string>();
        private int _pictures;
        private double _dpi = double.MaxValue, _width = double.MaxValue, _ink;
        private string _dpiAt = "", _inkAt = "";
        private readonly Dictionary<string, int> _faults = new Dictionary<string, int>();
        private (double far, string what, string at)? _nearest;
        private bool _clear, _marks;

        private PdfCheck(PdfPlan plan, PdfFile file)
        {
            _plan = plan;
            _file = file;
        }

        /// <summary>Look at a file. One that can't be read throws.</summary>
        public static JsonObject Of(string path, PdfPlan plan)
        {
            return new PdfCheck(plan, new PdfFile(path)).Look();
        }

        /// <summary>Places of one kind of trouble: the worst of them first, and how many there are.</summary>
        private sealed class Places
        {
            public int Count;
            private readonly List<(double size, string place)> _worst = new List<(double size, string place)>();

            /// <summary>One more: the smaller its size, the worse it is, and of equal ones the first counts.</summary>
            public void Add(string place, double size = 0)
            {
                Count++;
                var at = _worst.FindIndex(one => one.size > size);
                _worst.Insert(at < 0 ? _worst.Count : at, (size, place));
                if (_worst.Count > Shown) _worst.RemoveAt(Shown);
            }

            public override string ToString()
            {
                return string.Join("; ", _worst.Select(one => one.place)) + (Count > Shown ? " and " + (Count - Shown) + " more" : "");
            }
        }

        private JsonObject Look()
        {
            var said = new JsonObject { ["clean"] = false };
            var pages = _file.Pages();
            Measure(pages, said);
            if (_file.Locked) _problems.Add("a password locks it: what is on its pages can't be read, and a shop can't use it");
            else
            {
                for (var i = 0; i < pages.Count; i++) new Sheet(this, pages[i], pages.Count == 1 ? "" : " on page " + (i + 1)).Look();
                Tell(said);
            }
            var standard = Standard();
            if (standard != null) said["standard"] = standard;
            if (_plan.Standard != null)
            {
                var asked = Standards.First(one => one.name == _plan.Standard).says;
                if (standard == null || standard.IndexOf(asked, StringComparison.OrdinalIgnoreCase) < 0)
                    _problems.Add("it isn't " + asked + ": it says " + (standard ?? "nothing of a standard"));
                if (_clear && _plan.Standard != "x4") _problems.Add("something in it is transparent, which " + asked + " has no room for");
            }

            said["clean"] = _problems.Count == 0;
            foreach (var (key, told) in new[] { ("problems", _problems), ("notes", _notes) })
                if (told.Count > 0) said[key] = new JsonArray(told.Select(one => (JsonValue)one).ToArray());
            return said;
        }

        /// <summary>Its pages' sizes and bleeds, against what they should be.</summary>
        private void Measure(List<PdfPage> pages, JsonObject said)
        {
            said["pages"] = pages.Count;
            if (_plan.Size != null && _plan.Bleed > 0 && !pages.Any(page => page.Named)) Take(pages, _plan.Size.Value, _plan.Bleed.Value);
            var sizes = pages.Select(page => Size(page)).ToList();
            var bleeds = pages.Select(page => Bleed(page)).ToList();
            var told = sizes.GroupBy(size => Of(size, 1)).Select(size => size.Key + (size.Count() < pages.Count ? " (" + size.Count() + ")" : ""));
            said["sizeMm"] = string.Join(", ", told.Take(8));
            var least = bleeds.Min();
            if (least > 0) said["bleedMm"] = Math.Round(least, 1);

            if (_plan.Drawn != null && _plan.Drawn.Count != pages.Count)
                _problems.Add(Counted(pages.Count, "page") + ", not " + _plan.Drawn.Count);
            for (var i = 0; i < pages.Count; i++)
            {
                var asked = _plan.Size ?? (_plan.Drawn != null && _plan.Drawn.Count == pages.Count ? _plan.Drawn[i] : ((double, double)?)null);
                if (asked == null) continue;
                var (a, b) = asked.Value;
                double Off(double width, double height) =>
                    Math.Max(Math.Abs(sizes[i].width - width), Math.Abs(sizes[i].height - height));
                if ((_plan.Size == null ? Off(a, b) : Math.Min(Off(a, b), Off(b, a))) <= Within) continue;
                _problems.Add((pages.Count == 1 ? "it" : "page " + (i + 1)) + " measures " + Of(sizes[i], 2) + " mm, not " + Of((a, b), 2));
                if (pages.Count > 1 && _plan.Size != null) break;
            }
            if (_plan.Bleed != null && Math.Abs(least - _plan.Bleed.Value) > Within)
                _problems.Add(least <= 0 ? "it has no bleed: asked for " + Number(_plan.Bleed.Value, 1) + " mm"
                    : "its bleed is " + Number(least, 1) + " mm, not " + Number(_plan.Bleed.Value, 1));
        }

        /// <summary>
        /// Many programs write a page with its bleed and don't say where it is cut. It is taken as it was planned, when it
        /// is as large as that makes it.
        /// </summary>
        private void Take(List<PdfPage> pages, (double width, double height) size, double bleed)
        {
            bool Is(double have, double asked) => Math.Abs(have - asked - 2 * bleed) <= Within;
            if (!pages.Select(Size).All(one => Is(one.width, size.width) && Is(one.height, size.height) ||
                                               Is(one.width, size.height) && Is(one.height, size.width))) return;
            foreach (var page in pages)
            {
                var by = bleed / page.Mm;
                page.Bleed = page.Trim;
                page.Trim = new Box { X0 = page.Bleed.X0 + by, Y0 = page.Bleed.Y0 + by, X1 = page.Bleed.X1 - by, Y1 = page.Bleed.Y1 - by };
            }
            _notes.Add("it doesn't say where it is cut: its pages are taken to be the size asked for with the bleed round it");
        }

        private static (double width, double height) Size(PdfPage page)
        {
            double width = page.Trim.Width * page.Mm, height = page.Trim.Height * page.Mm;
            return page.Turned ? (height, width) : (width, height);
        }

        /// <summary>How far a page goes on round what it is cut to, where it goes on least.</summary>
        private static double Bleed(PdfPage page)
        {
            Box trim = page.Trim, bleed = page.Bleed;
            var least = new[] { trim.X0 - bleed.X0, trim.Y0 - bleed.Y0, bleed.X1 - trim.X1, bleed.Y1 - trim.Y1 }.Min() * page.Mm;
            return least > Same ? least : 0;
        }

        /// <summary>What all the pages have shown.</summary>
        private void Tell(JsonObject said)
        {
            if (_file.Broken > 0) _faults["a part that breaks off"] = _file.Broken;
            if (_faults.Count > 0)
                _problems.Add("it is broken, and what a program shows of it differs from one to the next: " +
                              string.Join(", ", _faults.OrderByDescending(one => one.Value).Select(one => one.Key + " (" + one.Value + ")")) +
                              ". Export it anew, with other settings if it comes out so again");
            var inks = new JsonObject();
            foreach (var ink in _inks.OrderByDescending(one => one.Value)) inks[ink.Key] = ink.Value;
            said["colors"] = inks;
            if (_pictures > 0) said["pictures"] = _pictures;
            if (_dpi < double.MaxValue) said["lowestDpi"] = Math.Round(_dpi);
            if (_width < double.MaxValue) said["thinnestLineMm"] = Math.Round(_width, 3);
            if (_nearest != null) said["nearestToCutMm"] = Math.Round(_nearest.Value.far, 1);
            var fonts = _inside.Union(_outside).OrderBy(one => one, StringComparer.Ordinal).ToList();
            if (fonts.Count > 0) said["fonts"] = new JsonArray(fonts.Take(20).Select(one => (JsonValue)one).ToArray());
            if (_marks) said["cropMarks"] = true;

            if (_empty.Count > 0) _problems.Add("nothing is drawn" + string.Join(",", _empty.Take(8)));
            if (_ends.Count > 0)
                _problems.Add("what reaches the cut line ends there, and a cut a hair off leaves a white edge: draw it on into " +
                              "the bleed: " + First(_ends));
            if (_wrongs > 0)
                _problems.Add("not everything is " + _plan.Colors + ": " + First(_wrong, _wrongs));
            if (_plan.Curves && fonts.Count > 0) _problems.Add("it still has text, not curves: in " + string.Join(", ", fonts.Take(8)));
            if (_outside.Count > 0)
                _problems.Add("letters that aren't in the file, so a printer without them puts others: " +
                              string.Join(", ", _outside.Take(8)));
            if (_coarse.Count > 0)
                _problems.Add("pictures of less than " + Number(_plan.Dpi, 0) + " dots an inch as large as they are printed: " + _coarse);
            if (_lost.Count > 0) _problems.Add("white set to overprint, which prints nothing: " + _lost);
            if (_every.Count > 0)
                _problems.Add("drawn in the registration colour, every ink at once, which is for marks beside the page: " + _every);

            if (_plan.Dpi <= 0 && _dpi < 150) _notes.Add("the coarsest picture has " + Number(_dpi, 0) + " dots an inch as large as it is printed: " + _dpiAt);
            if (_stops.Count > 0) _notes.Add("some of it goes past the cut line, but not to the bleed's edge: " + First(_stops));
            if (_thin.Count > 0)
                _notes.Add("lines thinner than 0.09 mm (a quarter point) may not print: " + _thin);
            if (_nearest != null && _plan.Bleed > 0 && _nearest.Value.far < _plan.Bleed)
                _notes.Add("nearest to the cut line inside it: " + Number(_nearest.Value.far, 1) + " mm from the " + _nearest.Value.at + ", " +
                           _nearest.Value.what);
            if (_ink > MostInk)
                _notes.Add("as much as " + Number(_ink, 0) + " % ink in one place, more than most papers take (" + Number(MostInk, 0) + "): " + _inkAt);
        }

        private static string First(List<string> places, int count = -1)
        {
            if (count < 0) count = places.Count;
            return string.Join("; ", places.Take(Shown)) + (count > Shown ? " and " + (count - Shown) + " more" : "");
        }

        /// <summary>The print shops' standard it says it keeps, in its properties or in what it tells of itself.</summary>
        private string Standard()
        {
            var about = _file.Part(_file.Trailer, "Info");
            foreach (var key in new[] { "GTS_PDFXConformance", "GTS_PDFXVersion" })
                if (!_file.Locked && _file.Get(about, key) is byte[] said) return Encoding.ASCII.GetString(said);
            if (!(_file.Get(_file.Part(_file.Trailer, "Root"), "Metadata") is PdfStream more)) return null;
            var text = Encoding.UTF8.GetString(_file.Read(more) ?? new byte[0]);
            var found = Regex.Match(text, "GTS_PDFX(?:Conformance|Version)(?:>|=[\"'])\\s*([^<\"']+)");
            return found.Success ? found.Groups[1].Value.Trim() : null;
        }

        // ------------------------------------------------------------ a page

        private sealed class Sheet
        {
            private readonly PdfCheck _check;
            private readonly PdfPage _page;
            private readonly string _called;
            private readonly Edge[] _edges;
            private readonly List<Box> _fields = new List<Box>();
            private int _marks;

            public Sheet(PdfCheck check, PdfPage page, string called)
            {
                _check = check;
                _page = page;
                _called = called;
                Box trim = page.Trim, bleed = page.Bleed;
                _edges = new[]
                {
                    new Edge("left", trim.X0 - bleed.X0), new Edge("right", bleed.X1 - trim.X1),
                    new Edge("bottom", trim.Y0 - bleed.Y0), new Edge("top", bleed.Y1 - trim.Y1)
                };
            }

            public void Look()
            {
                var paint = new PdfPaint(_check._file, Take);
                paint.Page(_page);
                foreach (var fault in paint.Faults)
                {
                    _check._faults.TryGetValue(fault.Key, out var count);
                    _check._faults[fault.Key] = count + fault.Value;
                }
                if (_marks == 0) _check._empty.Add(_called.Length == 0 ? " on it" : _called);
                foreach (var edge in _edges)
                {
                    if (edge.Bleed * _page.Mm <= Same) continue;
                    foreach (var (from, to, past) in edge.Bare(Same / _page.Mm))
                    {
                        var mm = (to - from) * _page.Mm;
                        if (mm <= 1) continue;
                        var told = edge.Side + " from " + Number(Along(edge, from), 0) + " to " + Number(Along(edge, to), 0) + " mm";
                        if (past * _page.Mm < Short) _check._ends.Add(told + _called);
                        else _check._stops.Add(Number(past * _page.Mm, 1) + " mm " + told + _called);
                    }
                }
            }

            private double Along(Edge edge, double at)
            {
                return (at - (edge.Side == "left" || edge.Side == "right" ? _page.Trim.Y0 : _page.Trim.X0)) * _page.Mm;
            }

            /// <summary>One thing the page paints.</summary>
            private void Take(PdfMark mark)
            {
                var trim = _page.Trim;
                var hair = Same / _page.Mm;
                // What lies wholly beside the page is there for the printer: marks, a strip of colours, a name.
                var here = mark.Boxes.Where(box => box.X1 > trim.X0 + hair && box.X0 < trim.X1 - hair && box.Y1 > trim.Y0 + hair &&
                                                   box.Y0 < trim.Y1 - hair).ToList();
                if (here.Count == 0)
                {
                    if (mark.What == "line") _check._marks = true;
                    return;
                }
                _marks++;
                var ink = mark.Ink;
                if (mark.Font != null) (mark.Font.Inside ? _check._inside : _check._outside).Add(mark.Font.Name);
                if (mark.Clear) _check._clear = true;
                if (mark.IsBare)
                {
                    if (mark.Over) _check._lost.Add(What(mark, here[0]));
                    // White on a colour is seen, and cut into, as any other; on nothing it is the paper itself.
                    foreach (var box in here)
                        if (_fields.Any(field => field.Has(box.Middle))) Edges(mark, box, hair);
                    return;
                }

                if (ink.Named.Contains(PdfInk.Every)) _check._every.Add(What(mark, here[0]));
                foreach (var name in ink.Kind == "spot" ? ink.Named : new[] { ink.Kind })
                {
                    _check._inks.TryGetValue(name, out var count);
                    _check._inks[name] = count + 1;
                }
                // Black and its greys are one of the four inks; named inks are asked for by their names.
                if (_check._plan.Colors != null && ink.Kind != "spot" && ink.Kind != "unknown" && ink.Kind != _check._plan.Colors &&
                    !(ink.Kind == "gray" && _check._plan.Colors == "cmyk"))
                    if (_check._wrongs++ < Shown) _check._wrong.Add(ink.Kind + " " + What(mark, here[0]));
                if (ink.Kind == "cmyk" && mark.Parts != null && mark.Parts.Sum() * 100 > _check._ink)
                {
                    _check._ink = mark.Parts.Sum() * 100;
                    _check._inkAt = What(mark, here[0]);
                }
                if (mark.What == "line" && ink.Kind != "spot")
                {
                    var width = mark.Width * _page.Mm;
                    _check._width = Math.Min(_check._width, width);
                    if (width < Thinnest) _check._thin.Add(Number(width, 3) + " mm " + At(here[0]), width);
                }
                if (mark.What == "picture")
                {
                    _check._pictures++;
                    // Of a crumb of one nobody sees how sharp it is.
                    if (mark.Dpi > 0 && Math.Min(here[0].Width, here[0].Height) * _page.Mm > 1)
                    {
                        if (mark.Dpi < _check._plan.Dpi - 0.5)
                            _check._coarse.Add(Number(mark.Dpi, 0) + ", " + What(mark, here[0]), mark.Dpi);
                        if (mark.Dpi < _check._dpi)
                        {
                            _check._dpi = mark.Dpi;
                            _check._dpiAt = What(mark, here[0]);
                        }
                    }
                }
                foreach (var box in here)
                {
                    Edges(mark, box, hair);
                    if (_fields.Count < 200 && Math.Min(box.Width, box.Height) * _page.Mm > 5) _fields.Add(box);
                }
            }

            private void Edges(PdfMark mark, Box box, double hair)
            {
                var trim = _page.Trim;
                Side(mark, box, _edges[0], trim.X0 - box.X0, Math.Max(box.Y0, trim.Y0), Math.Min(box.Y1, trim.Y1), hair);
                Side(mark, box, _edges[1], box.X1 - trim.X1, Math.Max(box.Y0, trim.Y0), Math.Min(box.Y1, trim.Y1), hair);
                Side(mark, box, _edges[2], trim.Y0 - box.Y0, Math.Max(box.X0, trim.X0), Math.Min(box.X1, trim.X1), hair);
                Side(mark, box, _edges[3], box.Y1 - trim.Y1, Math.Max(box.X0, trim.X0), Math.Min(box.X1, trim.X1), hair);
            }

            /// <summary>How far past a side of the page a thing goes: into the bleed, only to the line, or not that far.</summary>
            private void Side(PdfMark mark, Box box, Edge edge, double past, double from, double to, double hair)
            {
                if (past >= -hair)
                {
                    if (!mark.IsBare) edge.Reach(from, to, Math.Max(0, past), hair);
                }
                else if (_check._nearest == null || -past * _page.Mm < _check._nearest.Value.far)
                    _check._nearest = (-past * _page.Mm, What(mark, box), edge.Side + " edge");
            }

            private string What(PdfMark mark, Box box)
            {
                var size = "";
                if (mark.What == "picture" || mark.What == "shape")
                {
                    double width = box.Width * _page.Mm, height = box.Height * _page.Mm;
                    size = " of " + Of((width, height), Math.Min(width, height) < 10 ? 1 : 0) + " mm";
                }
                return mark.What + size + " " + At(box);
            }

            /// <summary>Where the middle of it is, from the page's bottom left corner, as the drawing has it.</summary>
            private string At(Box box)
            {
                var trim = _page.Trim;
                double x = (Math.Max(box.X0, trim.X0) + Math.Min(box.X1, trim.X1)) / 2 - trim.X0;
                double y = (Math.Max(box.Y0, trim.Y0) + Math.Min(box.Y1, trim.Y1)) / 2 - trim.Y0;
                return "at " + Number(x * _page.Mm, 0) + "," + Number(y * _page.Mm, 0) + _called;
            }
        }

        /// <summary>A side of a page: along which of it what is printed goes how far past it.</summary>
        private sealed class Edge
        {
            public readonly string Side;
            public readonly double Bleed;
            private readonly List<(double from, double to)> _filled = new List<(double, double)>();
            private readonly List<(double from, double to, double past)> _short = new List<(double, double, double)>();

            public Edge(string side, double bleed)
            {
                Side = side;
                Bleed = bleed;
            }

            public void Reach(double from, double to, double past, double hair)
            {
                if (to <= from) return;
                if (past >= Bleed - hair * 2) _filled.Add((from, to));
                else _short.Add((from, to, past));
            }

            /// <summary>
            /// The stretches where something reaches it and nothing fills the bleed, and how far it goes there. Two with less
            /// than a hair between them are one: numbers in a file are rounded.
            /// </summary>
            public List<(double from, double to, double past)> Bare(double hair)
            {
                var bare = new List<(double from, double to, double past)>();
                if (_short.Count == 0) return bare;
                // What goes farthest is laid first, and each stretch between two ends is taken once, by the first over it.
                var laid = _filled.Select(one => (one.from, one.to, past: double.MaxValue))
                    .Concat(_short.OrderByDescending(one => one.past)).ToList();
                var ends = laid.SelectMany(one => new[] { one.from, one.to }).Distinct().OrderBy(one => one).ToArray();
                var past = Enumerable.Repeat(-1.0, ends.Length).ToArray();
                var next = Enumerable.Range(0, ends.Length).ToArray();
                int Free(int at)
                {
                    while (next[at] != at) at = next[at] = next[next[at]];
                    return at;
                }
                foreach (var one in laid)
                    for (var at = Free(Array.BinarySearch(ends, one.from)); ends[at] < one.to; at = Free(at))
                    {
                        past[at] = one.past;
                        next[at] = at + 1;
                    }
                for (var at = 0; at + 1 < ends.Length; at++)
                {
                    if (past[at] < 0 || past[at] == double.MaxValue) continue;
                    var last = bare.Count - 1;
                    if (last >= 0 && ends[at] - bare[last].to < hair && Math.Abs(bare[last].past - past[at]) < hair / 10)
                        bare[last] = (bare[last].from, ends[at + 1], past[at]);
                    else bare.Add((ends[at], ends[at + 1], past[at]));
                }
                return bare;
            }
        }

        // ------------------------------------------------------------ in words

        private static string Of((double width, double height) size, int places)
        {
            return Number(size.width, places) + " x " + Number(size.height, places);
        }

        private static string Number(double number, int places)
        {
            var said = Math.Round(number, places).ToString("0.###", CultureInfo.InvariantCulture);
            return said == "-0" ? "0" : said;
        }

        private static string Counted(int count, string what)
        {
            return count + " " + what + (count == 1 ? "" : "s");
        }
    }
}
