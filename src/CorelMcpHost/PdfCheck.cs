using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using CorelMcp.Json;
using CorelMcp.Tools;

namespace CorelMcp.Host
{
    /// <summary>What a PDF is held to. What nobody said isn't looked at.</summary>
    internal sealed class PdfPlan
    {
        /// <summary>What each of its pages measures in the drawing, or all of them in the brief, mm.</summary>
        public List<(double width, double height)> Drawn;
        public (double width, double height)? Size;

        /// <summary>Whether there is anything on each of its pages in the drawing.</summary>
        public List<bool> Filled;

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

        /// <summary>Only some of what is on a page went out: how large it is follows from that.</summary>
        public bool Part;

        /// <summary>
        /// The spot colours of the drawing, each of which should be an ink of its own in it, by its name; and which of some
        /// that aren't is one that something was drawn with, for a drawing keeps the names of those it had.
        /// </summary>
        public List<string> Spots;
        public Func<List<string>, List<string>> DrawnWith;

        /// <summary>Its spot colours were to be mixed of the other inks.</summary>
        public bool Mixed;

        /// <summary>What the drawing doesn't show on the screen and yet is in it, said.</summary>
        public string Unseen;
    }

    /// <summary>
    /// Reads a PDF back as a print shop does before it takes a job, and tells what the shop would call about: a size or a
    /// bleed that isn't the one asked for, a picture or a background that ends at the cut line, colours of a screen, letters
    /// that aren't in the file, coarse pictures, lines too thin to print, data that breaks off.
    /// </summary>
    internal sealed class PdfCheck
    {
        /// <summary>How near two places are one, mm.</summary>
        private const double Same = 0.1;

        /// <summary>How far from the size it was planned at, mm, a page may be.</summary>
        private const double Within = 0.2;

        /// <summary>The thinnest line that prints for sure, mm: a quarter of a point.</summary>
        private const double Thinnest = 0.088;

        /// <summary>What is drawn as a shape and as thin is a line when it is as long as this, mm.</summary>
        private const double Long = 1;

        /// <summary>More ink than this in one place, %, dries badly on most papers.</summary>
        private const double MostInk = 300;

        /// <summary>
        /// A line in an ink of its own is for a plotter or a die, not for the press, unless it is thicker than a mm, which a file
        /// may have a hair more of.
        /// </summary>
        private const double Guide = 1.01;

        /// <summary>Letters set smaller than this, points, show it when their inks don't lie true on one another.</summary>
        private const double SmallText = 10;

        /// <summary>A line thinner than this, mm, that is set to overprint is a trap: it was put there to close a gap between two colours.</summary>
        private const double Trap = 0.5;

        private const int Shown = 5;

        /// <summary>The print shops' standards: X-1a has room for a press's own colours alone, X-4 for what is transparent.</summary>
        private static readonly (string name, string says)[] Standards =
        {
            ("x1a", "PDF/X-1a"), ("x3", "PDF/X-3"), ("x4", "PDF/X-4")
        };

        /// <summary>What a part is packed by that the older of them have no room for, as a file calls it and as people do.</summary>
        private static readonly Dictionary<string, string> Newer = new Dictionary<string, string>
        {
            { "LZWDecode", "LZW" }, { "LZW", "LZW" }, { "JBIG2Decode", "JBIG2" }, { "JPXDecode", "JPEG 2000" }
        };

        private readonly PdfPlan _plan;
        private readonly PdfFile _file;
        private readonly Looking _looking;
        private readonly PdfPaint _paint;
        private readonly List<string> _problems = new List<string>();
        private readonly List<string> _notes = new List<string>();

        private readonly Dictionary<string, int> _inks = new Dictionary<string, int>();
        private readonly HashSet<string> _outside = new HashSet<string>(), _inside = new HashSet<string>(), _spots = new HashSet<string>();
        private readonly SortedSet<string> _closed = new SortedSet<string>();
        private readonly Places _wrong = new Places(), _coarse = new Places(), _thin = new Places(), _lost = new Places(),
            _every = new Places(), _damaged = new Places(), _cut = new Places(), _empty = new Places(), _blank = new Places(),
            _uncut = new Places(), _foreign = new Places(), _own = new Places(), _heaped = new Places(), _rims = new Places(),
            _unseen = new Places(), _rich = new Places(), _mixed = new Places();

        /// <summary>What the cut lines have shown; and those of pages round which nobody says that there is a bleed.</summary>
        private readonly Dictionary<PdfTrouble, Places> _sides = new Dictionary<PdfTrouble, Places>(), _free = new Dictionary<PdfTrouble, Places>();
        private bool _isTaken, _passes;
        private int _pictures;
        private double _dpi = double.MaxValue, _width = double.MaxValue, _ink;
        private string _dpiAt = "", _inkAt = "";
        private (double far, string what, string at)? _nearest;
        private bool _clear, _marks;

        /// <summary>What nothing in it may be drawn in anything else than: as it was planned, or as its standard has it.</summary>
        private string _colors;

        /// <summary>The standard it says it keeps, and the one it is held to.</summary>
        private string _standard;
        private (string name, string says) _held;

        /// <summary>
        /// The press such a file says it is made for: gray, rgb or cmyk; null: nobody can tell, or it keeps no standard. And
        /// whether it says that it leaves all its colours to that press.
        /// </summary>
        private string _press;
        private bool _isPlain;
        private readonly JsonObject _said = new JsonObject { ["clean"] = false };

        private PdfCheck(PdfPlan plan, PdfFile file, Looking looking)
        {
            _plan = plan;
            _file = file;
            _looking = looking;
            if (!file.Locked) _paint = new PdfPaint(file, looking);
        }

        /// <summary>Look at a file. One that can't be read throws.</summary>
        public static JsonObject Of(string path, PdfPlan plan, Looking looking = null)
        {
            looking = looking ?? new Looking();
            var check = looking.Do(() =>
            {
                var one = new PdfCheck(plan, new PdfFile(path, looking), looking);
                one.Look();
                return one;
            });
            return check.Say(); // whoever has the drawing is asked for its inks, so not on the look's own thread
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

        private bool Is(string says)
        {
            return _standard != null && _standard.IndexOf(says, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private void Look()
        {
            _standard = Standard();
            var pages = _file.Pages(_standard != null);
            Measure(pages, _said);
            _held = Standards.FirstOrDefault(one => _plan.Standard == null ? Is(one.says) : one.name == _plan.Standard);
            _colors = _held.name == "x1a" && _plan.Colors != "gray" ? "cmyk" : _plan.Colors;
            if (_held.name != null && Is(_held.says) && !_file.Locked) Keep(pages);
            for (var i = 0; i < pages.Count && !_file.Locked; i++) new Sheet(this, pages[i], i, pages.Count == 1 ? "" : " on page " + (i + 1)).Look();
        }

        /// <summary>What a standard asks of a file besides what is drawn: to say where each page is cut, and for what press its colours are.</summary>
        private void Keep(List<PdfPage> pages)
        {
            _isPlain = _held.name == "x1a";
            for (var i = 0; i < pages.Count; i++)
                if (!pages[i].Named) _uncut.Add("page " + (i + 1));
            var said = _file.Get(_file.Part(_file.Trailer, "Root"), "OutputIntents") as List<object> ?? new List<object>();
            var press = said.Select(_file.Get).OfType<PdfDict>().FirstOrDefault(one => _file.Name(one, "S") == "GTS_PDFX");
            var profile = _file.Get(press, "DestOutputProfile") as PdfStream;
            if (profile != null) _file.Read(profile); // whether all of it is there
            var isElsewhere = _file.Get(press, "DestOutputProfileRef") != null;
            var isCalled = _file.Get(press, "OutputConditionIdentifier") is byte[] name && PdfFile.Said(name).Trim() != "";
            // A press that is only called by its name is one of those everybody knows, which all print with the four inks.
            var parts = profile != null ? _file.Number(profile.Dict, "N", 0) : isElsewhere ? 0 : 4;
            _press = parts == 1 ? "gray" : parts == 3 ? "rgb" : parts == 4 ? "cmyk" : null;
            if (profile != null || isElsewhere || isCalled && _held.name != "x4") return;
            _problems.Add((isCalled ? "it only names the press its colours are meant for, and has no profile of it"
                : "it doesn't say what press its colours are meant for (no output intent)") + ", which " + _held.says + " asks for: export it anew");
        }

        /// <summary>What was found, in words.</summary>
        private JsonObject Say()
        {
            var said = _said;
            if (_file.Missing > 0) _problems.Add(Counted(_file.Missing, "page") + " it says it has can't be read: it is damaged. Export it anew");
            if (_file.Searched) _problems.Add("its table of contents is broken, which some programs put right and others don't. Export it anew");
            if (_file.Locked) _problems.Add("a password locks it: what is on its pages can't be read, and a shop can't use it");
            else Tell(said);
            if (_file.Lock is PdfLock guard)
            {
                if (!guard.PrintsFinely)
                    _problems.Add("a password keeps it from being printed" + (guard.Prints ? " as finely as it is" : "") + ": export it without one");
                else if (_held.name == null)
                    _notes.Add("it opens, but a password guards it against changes, and some programs of a shop refuse such a file: better without one");
                if (_held.name != null) _problems.Add("it is locked, though without a password to open it, which " + _held.says + " has no room for");
            }
            if (_standard != null) said["standard"] = _standard;
            if (_held.name != null && !Is(_held.says)) _problems.Add("it isn't " + _held.says + ": it says " + (_standard ?? "nothing of a standard"));
            if (_uncut.Count > 0)
                _problems.Add("it doesn't say where it is cut (no TrimBox), which " + _held.says + " asks for" +
                              (said["pages"].Value<int>() > 1 ? ": " + _uncut : ""));
            if (_foreign.Count > 0)
                _problems.Add("colours without a profile, which " + _held.says + " has no room for when it is made for a press that prints " + _press +
                              ": " + _foreign);
            if (_own.Count > 0) _problems.Add("colours with a profile of their own, which " + _held.says + " has no room for: " + _own);
            if (_held.name != null && _held.name != "x4")
            {
                if (_clear) _problems.Add("something in it is transparent, which " + _held.says + " has no room for");
                var newer = _file.Ways.Where(Newer.ContainsKey).Select(way => Newer[way]).Distinct().ToList();
                if (newer.Count > 0) _problems.Add("some of it is packed by " + string.Join(", ", newer) + ", which " + _held.says + " has no room for");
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
            _isTaken = _plan.Bleed > 0 && Take(pages, _plan.Bleed.Value);
            // What the file doesn't call its bleed may be one all the same, or room for marks: what is drawn there tells.
            foreach (var page in pages.Where(page => !page.Bled)) page.Bleed = Round(page, _plan.Bleed ?? PdfEdge.Usual);
            var sizes = pages.Select(page => Size(page)).ToList();
            var bleeds = pages.Select(page => Bleed(page)).ToList();
            var told = sizes.GroupBy(size => Of(size, 1)).Select(size => size.Key + (size.Count() < pages.Count ? " (" + size.Count() + ")" : ""));
            said["sizeMm"] = string.Join(", ", told.Take(8));
            var least = bleeds.Min();
            var isNamed = _isTaken || pages.All(page => page.Bled);
            if (least > 0 && isNamed) said["bleedMm"] = Math.Round(least, 1);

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
            if (_plan.Bleed != null && least < _plan.Bleed.Value - Within && (isNamed || !_plan.Part)) // more of it does no harm
                _problems.Add(least <= 0 ? "it has no bleed: asked for " + Number(_plan.Bleed.Value, 1) + " mm"
                    : "its bleed is " + Number(least, 1) + " mm, not " + Number(_plan.Bleed.Value, 1));
        }

        /// <summary>
        /// Many programs write a page with its bleed and don't say where it is cut, or that this is at the paper's edge. It is
        /// taken as it was planned, when it is as large as that makes it.
        /// </summary>
        private bool Take(List<PdfPage> pages, double bleed)
        {
            bool Is((double width, double height) have, (double width, double height) asked) =>
                Math.Abs(have.width - asked.width - 2 * bleed) <= Within && Math.Abs(have.height - asked.height - 2 * bleed) <= Within;
            bool IsPlanned((double width, double height) have, int page) => _plan.Size is var (width, height)
                ? Is(have, (width, height)) || Is(have, (height, width)) : _plan.Drawn?.Count == pages.Count && Is(have, _plan.Drawn[page]);
            if (pages.Any(page => page.Named && Room(page).Max() > Same) || !pages.Select(Size).Select(IsPlanned).All(one => one)) return false;
            var by = bleed / PdfPage.Mm;
            foreach (var page in pages)
                page.Trim = new Box { X0 = page.Trim.X0 + by, Y0 = page.Trim.Y0 + by, X1 = page.Trim.X1 - by, Y1 = page.Trim.Y1 - by };
            _notes.Add("it doesn't say where in its paper it is cut, so tell the shop: its pages are taken to be as large as planned, " +
                       "with the bleed round them");
            return true;
        }

        /// <summary>How far the paper goes on past what a page is cut to, mm, on each side.</summary>
        private static double[] Room(PdfPage page)
        {
            Box trim = page.Trim, media = page.Media;
            return new[] { trim.X0 - media.X0, trim.Y0 - media.Y0, media.X1 - trim.X1, media.Y1 - trim.Y1 }.Select(one => one * PdfPage.Mm).ToArray();
        }

        /// <summary>What lies so far round it, mm, or as far as the paper goes.</summary>
        private static Box Round(PdfPage page, double far)
        {
            var by = Room(page).Select(room => Math.Min(room, far) / PdfPage.Mm).ToArray();
            var trim = page.Trim;
            return new Box { X0 = trim.X0 - by[0], Y0 = trim.Y0 - by[1], X1 = trim.X1 + by[2], Y1 = trim.Y1 + by[3] };
        }

        private static (double width, double height) Size(PdfPage page)
        {
            return (page.Trim.Width * PdfPage.Mm, page.Trim.Height * PdfPage.Mm);
        }

        /// <summary>How far a page goes on round what it is cut to, where it goes on least.</summary>
        private static double Bleed(PdfPage page)
        {
            Box trim = page.Trim, bleed = page.Bleed;
            var least = new[] { trim.X0 - bleed.X0, trim.Y0 - bleed.Y0, bleed.X1 - trim.X1, bleed.Y1 - trim.Y1 }.Min() * PdfPage.Mm;
            return least > Same ? least : 0;
        }

        /// <summary>What all the pages have shown.</summary>
        private void Tell(JsonObject said)
        {
            var faults = _paint.Faults;
            if (_file.Broken > 0) faults["a part whose data is damaged"] = _file.Broken;
            if (faults.Count > 0)
                _problems.Add("it is broken, and what a program shows of it differs from one to the next: " +
                              string.Join(", ", faults.OrderByDescending(one => one.Value).Select(one => one.Key + " (" + one.Value + ")")) +
                              ". Export it anew, with other settings if it comes out so again");
            if (_damaged.Count > 0) _problems.Add("the data of a picture is damaged, and a part of it isn't printed or not as it was: " + _damaged);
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

            if (_empty.Count > 0) _problems.Add("nothing is drawn " + _empty + ", and in the drawing there is something");
            // A page may be left blank, all of them hardly.
            if (_blank.Count > 0) (_blank.Count == said["pages"].Value<int>() ? _problems : _notes).Add("nothing is drawn " + _blank);
            Told(PdfTrouble.Ends, _problems, "what reaches the cut line ends there, and a cut a hair off leaves a white edge: draw it on into the bleed");
            Told(PdfTrouble.Changes, _problems, "past the cut line lies something else than inside it, and a cut a hair off shows a thin " +
                                                "line of it: draw what is inside on into the bleed");
            Told(PdfTrouble.Line, _problems, "something thin lies along the cut line, and a cut a hair off leaves a part of it: take it away or move it");
            Told(PdfTrouble.Short, _problems, "what goes past the cut line ends before the bleed does, and a cut that is off leaves a white edge: " +
                                              "draw it on to the bleed's edge");
            if (_rims.Count > 0)
                _problems.Add("what is printed ends at a line that is cut along, or turns into something else by it, and a cut a hair off shows a " +
                              "rim of that: draw it on 1 to 2 mm past the line: " + _rims);
            if (_wrong.Count > 0)
                _problems.Add("not everything is " + _colors + (_colors == _plan.Colors ? "" : ", as PDF/X-1a has it") + ": " + _wrong);
            if (_plan.Spots != null) Spots();
            if (_plan.Mixed && _spots.Count > 0) _problems.Add("spot colours are still inks of their own in it: " + string.Join(", ", _spots.Take(8)));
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
            Told(PdfTrouble.Stops, _notes, "some of it goes past the cut line, but not to the bleed's edge, so it is cut through: draw it on, or " +
                                           "move it in if it is to stay whole");
            Told(PdfTrouble.Touches, _notes, "something comes just to the cut line (a thin line's end, a round), and a cut a hair off leaves a gap or " +
                                             "takes some of it: draw it on into the bleed or move it in");
            Told(PdfTrouble.Pattern, _notes, "the edge of a pattern runs along the cut line, and a cut a hair off shows a thin line beside it: " +
                                             "move the pattern if that matters");
            Told(PdfTrouble.MayChange, _notes, "something ends at the cut line, and whether what follows in the bleed looks the same can't be told " +
                                               "here: look at it");
            if (_plan.Bleed == null && !_plan.Part) Told(PdfTrouble.Bare, _notes, "it has no bleed, and what is printed reaches the edge");
            if (_passes && !_isTaken)
                _notes.Add("it doesn't say that it has a bleed (no BleedBox), so tell the shop: what is drawn past the cut line was looked at all the same");
            if (_cut.Count > 0) _notes.Add("text that lies on the cut line, or hard by it: " + _cut);
            if (_thin.Count > 0)
                _notes.Add("lines thinner than 0.09 mm (a quarter point) may not print: " + _thin);
            if (_nearest != null && _plan.Bleed > 0 && _nearest.Value.far < _plan.Bleed)
                _notes.Add("nearest to the cut line inside it: " + Number(_nearest.Value.far, 1) + " mm from the " + _nearest.Value.at + ", " +
                           _nearest.Value.what);
            if (_rich.Count > 0)
                _notes.Add("small letters in a black of several inks, which get coloured edges when a press is a hair off: make them black alone: " +
                           _rich);
            if (_mixed.Count > 0)
                _notes.Add("colours set to overprint, so what lies under them shows through and makes another colour of them: " + _mixed);
            if (_unseen.Count > 0)
                _notes.Add("too much lies round the lines that are cut along " + _unseen + ", so whether what is printed goes on past them isn't known");
            if (_heaped.Count > 0)
                _notes.Add("more lies one over the other " + _heaped + " than is added up here, so how much ink comes together there isn't known");
            if (Math.Round(_ink) > MostInk)
                _notes.Add("as much as " + Number(_ink, 0) + " % ink in one place, more than most papers take (" + Number(MostInk, 0) + "): " + _inkAt);
            if (_closed.Count > 0)
                _notes.Add("pictures packed in a way that isn't opened here (" + string.Join(", ", _closed) + "): whether they are whole isn't known");
            if (_paint.Layers.Hidden.Count > 0)
                _notes.Add("layers that are switched off, so nothing on them is printed: " + string.Join(", ", _paint.Layers.Hidden.Take(8)));
            if (_paint.Notes > 0)
                _notes.Add(Counted(_paint.Notes, "note, stamp or form field in it that prints too", "notes, stamps or form fields in it that print too"));
            if (_plan.Unseen != null) _notes.Add(_plan.Unseen);
            if (_plan.Part) _notes.Add("only some of the page's shapes went out, so what it measures was held to nothing");
        }

        /// <summary>Whether each spot colour that something was drawn with is an ink in it, called by the same name.</summary>
        private void Spots()
        {
            var there = new HashSet<string>(_spots.Select(SpotColors.Key));
            var lost = _plan.Spots.Where(one => !there.Contains(SpotColors.Key(one))).ToList();
            if (lost.Count > 0) lost = _plan.DrawnWith(lost);
            if (lost.Count > 0)
                _problems.Add("spot colours the drawing has and the file hasn't, so a press or a cutter that goes by their names finds nothing: " +
                              string.Join(", ", lost.Take(8)));
        }

        private void Told(PdfTrouble trouble, List<string> to, string what)
        {
            if (_sides.TryGetValue(trouble, out var places)) to.Add(what + ": " + places);
            if (_free.TryGetValue(trouble, out places)) _notes.Add(what + ": " + places);
        }

        /// <summary>The print shops' standard it says it keeps, in its properties or in what it tells of itself.</summary>
        private string Standard()
        {
            var about = _file.Part(_file.Trailer, "Info");
            foreach (var key in new[] { "GTS_PDFXConformance", "GTS_PDFXVersion" })
                if (!_file.Locked && _file.Get(about, key) is byte[] said && PdfFile.Said(said).Trim() is string named && named != "") return named;
            if (!(_file.Get(_file.Part(_file.Trailer, "Root"), "Metadata") is PdfStream more)) return null;
            var data = _file.Read(more) ?? new byte[0];
            _looking.Room(2L * data.Length);
            var text = Encoding.UTF8.GetString(data);
            var found = Regex.Match(text, "GTS_PDFX(?:Conformance|Version)(?:>|=[\"'])\\s*([^<\"'\\s][^<\"']*)");
            return found.Success ? found.Groups[1].Value.Trim() : null;
        }

        // ------------------------------------------------------------ a page

        private sealed class Sheet
        {
            private readonly PdfCheck _check;
            private readonly PdfPage _page;
            private readonly int _number;
            private readonly string _called;
            private PdfEdge[] _edges;
            private readonly PdfPatterns _patterns = new PdfPatterns();
            private readonly PdfHairs _hairs;
            private readonly PdfOver _over;
            private readonly PdfWhites _whites;
            private readonly PdfCuts _cuts;
            private readonly List<Box> _fields = new List<Box>();

            /// <summary>The inks of its own that thin lines were taken for a plotter's for, and those that other things are drawn in too.</summary>
            private readonly HashSet<string> _guides = new HashSet<string>(), _printed = new HashSet<string>();
            private readonly List<(PdfMark mark, Box here)> _guiding = new List<(PdfMark, Box)>();
            private int _marks;

            public Sheet(PdfCheck check, PdfPage page, int number, string called)
            {
                _check = check;
                _page = page;
                _number = number;
                _called = called;
                _edges = Edges();
                _hairs = new PdfHairs(Thinnest / PdfPage.Mm, Long / PdfPage.Mm, check._looking, Thin);
                _over = new PdfOver(page, MostInk);
                _whites = new PdfWhites(check._looking);
                _cuts = new PdfCuts(page, check._looking);
            }

            private PdfEdge[] Edges()
            {
                return PdfSide.Names.Select((_, side) => new PdfEdge(side, _page, _patterns, _check._plan.Bleed, _check._looking)).ToArray();
            }

            /// <summary>
            /// Whether it is a line for a plotter or a die, not for the press: a thin one in an ink of its own. One of a printer's colour
            /// book is printed, and so is any ink that something else is drawn in too, unless it is called as what is cut along.
            /// </summary>
            private bool IsGuide(PdfMark mark)
            {
                var ink = mark.Ink;
                return mark.What == "line" && ink.Kind == "spot" && mark.Width * PdfPage.Mm <= Guide &&
                       (ink.IsCut || !ink.IsBook && !ink.Named.Any(_printed.Contains));
            }

            public void Look()
            {
                _check._paint.Page(_page, Take);
                _hairs.End();
                if (_guides.Overlaps(_printed))
                {
                    // Some of those lines are printed after all: known only once the whole page was.
                    foreach (var (line, here) in _guiding.Where(one => !IsGuide(one.mark))) Thin(line.Width, here, "");
                    _edges = Edges();
                    _check._paint.Page(_page, mark =>
                    {
                        if (mark.IsMask || IsGuide(mark)) return;
                        foreach (var edge in _edges) edge.Take(mark);
                    }, true);
                }
                if (_cuts.IsAny) Cuts();
                if (_over.Is(_check._ink)) Together(_over.Room.Value);
                if (_whites.IsAny) _check._paint.Page(_page, _whites.Take, true);
                foreach (var what in _whites.Lost) _check._lost.Add(what);
                foreach (var what in _whites.Mixed) _check._mixed.Add(what);
                var plan = _check._plan;
                if (_marks == 0)
                    (plan.Filled?.ElementAtOrDefault(_number) == true ? _check._empty : _check._blank).Add(_called.Length == 0 ? "on it" : _called.Substring(1));
                // Where neither the file nor anybody says that there is a bleed, what ends at the cut has none, and nothing is wrong.
                var isFree = !_page.Bled && plan.Bleed == null;
                if (isFree && plan.Part) return;
                var sides = _edges.Select(edge => edge.Places()).ToList();
                var isStrewn = IsStrewn(sides);
                for (var side = 0; side < sides.Count; side++)
                {
                    foreach (var place in sides[side])
                    {
                        if (isStrewn && place.IsThing) continue;
                        if (isFree && place.Kind == PdfTrouble.Ends) place.Kind = PdfTrouble.Bare;
                        var kinds = isFree ? _check._free : _check._sides;
                        if (!kinds.TryGetValue(place.Kind, out var places)) kinds[place.Kind] = places = new Places();
                        string from = Number(place.From, 0), to = Number(place.To, 0);
                        places.Add((place.Kind == PdfTrouble.Stops || place.Kind == PdfTrouble.Short ? Past(place) : "") + PdfSide.Names[side] +
                                   (from == to ? " at " + from : " from " + from + " to " + to) + " mm" + (place.Kind == PdfTrouble.Ends ? Off(place) : "") + _called);
                    }
                    if (!_page.Bled && _edges[side].Passes) _check._passes = true;
                }
            }

            /// <summary>
            /// Whether many things are strewn over the page, its bleed too (confetti, leaves): where one of them ends is no matter then. Some
            /// lie mostly past the cut on two sides at least; or on three things end past it, each somewhere else.
            /// </summary>
            private bool IsStrewn(List<List<PdfPlace>> sides)
            {
                var things = sides.Select(places => places.Where(place => place.IsThing && place.Kind == PdfTrouble.Stops).ToList()).ToList();
                return _edges.Count(edge => edge.IsStrewn) > 1 ||
                       things.Count(some => some.Count > 0) > 2 && things.SelectMany(some => some).Select(place => Math.Round(place.Past, 1)).Distinct().Count() > 4;
            }

            /// <summary>Whether what is printed goes on past the lines that a plotter cuts along: the page is gone through once more for that.</summary>
            private void Cuts()
            {
                _cuts.Begin();
                _check._paint.Page(_page, mark =>
                {
                    if (!IsGuide(mark)) _cuts.Take(mark);
                }, true);
                foreach (var what in _cuts.Bad()) _check._rims.Add(what);
                if (_cuts.IsTooMuch) _check._unseen.Add(_called.Length == 0 ? "on it" : _called.Substring(1));
            }

            /// <summary>How much ink comes together where things are printed over each other: the page is gone through once more for that.</summary>
            private void Together(Box room)
            {
                var sum = new PdfSum(room, _check._looking);
                if (!_over.IsTooMuch) _check._paint.Page(_page, sum.Take, true);
                if (_over.IsTooMuch || sum.IsTooMuch)
                {
                    _check._heaped.Add(_called.Length == 0 ? "on it" : _called.Substring(1));
                    return;
                }
                var (ink, at) = sum.Most();
                if (ink < _check._ink + 1) return;
                _check._ink = ink;
                _check._inkAt = "things printed over each other " + At(new Box { X0 = at.X, Y0 = at.Y, X1 = at.X, Y1 = at.Y });
            }

            /// <summary>How far past the cut line something goes that ends before the bleed does.</summary>
            private static string Past(PdfPlace place)
            {
                return Number(place.Past, 1) + (place.Most - place.Past > Same ? " to " + Number(place.Most, 1) : "") + " mm ";
            }

            /// <summary>How far off the cut line something ends, when that isn't at it.</summary>
            private static string Off(PdfPlace place)
            {
                var far = Math.Abs(place.Most) >= Math.Abs(place.Past) ? place.Most : place.Past;
                return Math.Abs(far) <= Same ? "" : ", " + (place.Most - place.Past > Same ? "up to " : "") + Number(Math.Abs(far), 1) + " mm " +
                                                    (far < 0 ? "before" : "past") + " it";
            }

            /// <summary>One thing the page paints.</summary>
            private void Take(PdfMark mark)
            {
                var isLaid = mark.Over && mark.IsSeen && (mark.IsBare || IsMixed(mark)) && mark.Boxes.Any(box => IsHere(mark, box));
                _whites.Find(mark, isLaid ? What(mark, mark.Boxes.First(box => IsHere(mark, box))) : null);
                if (mark.Photo != null) Sound(mark);
                if (mark.IsMask) // it says how much of other things is seen, and is seen nowhere itself
                {
                    if (mark.Font != null) (mark.Font.Inside ? _check._inside : _check._outside).Add(mark.Font.Name);
                    return;
                }
                _patterns.Take(mark);
                _over.Take(mark);
                var isGuide = IsGuide(mark);
                if (!isGuide) foreach (var edge in _edges) edge.Take(mark);
                else if (!mark.Ink.IsCut) _guides.UnionWith(mark.Ink.Named);
                if (mark.Clear) _check._clear = true;
                if (!mark.IsSeen) return;
                var ink = mark.Ink;
                const double hair = Same / PdfPage.Mm;
                // What is seen of a contour; what a pattern is made of is somewhere in the shape.
                Box? Seen(Box box) => mark.IsTile ? mark.Boxes[0] : PdfPaint.Cut(box, mark.Frame) is Box seen && IsHere(mark, seen) ? seen : (Box?)null;
                var here = mark.Boxes.Where(box => IsHere(mark, box)).ToList();
                if (here.Count == 0)
                {
                    if (mark.What == "line") _check._marks = true;
                    return;
                }
                if (mark.Font != null) (mark.Font.Inside ? _check._inside : _check._outside).Add(mark.Font.Name);
                if (isGuide) _cuts.Find(mark, box => string.Join(", ", ink.Named) + Large(box) + " " + At(box));
                else if (ink.Kind == "spot" && !mark.IsBare) _printed.UnionWith(ink.Named.Where(one => one != PdfInk.Every));
                if (mark.What == "pattern") return; // what a pattern is made of comes by itself
                if (mark.IsBare)
                {
                    // White on a colour is seen, and cut into, as any other; on nothing it is the paper itself.
                    bool IsSeen(Box box) => _fields.Any(field => field.Has(box.Middle));
                    var seen = here.Where(IsSeen).ToList();
                    foreach (var box in seen) Near(mark, box, hair);
                    if (seen.Count > 0 && mark.What == "line") Thin(mark.Width, seen[0], "white ");
                    _hairs.Take(mark, "white ", box => Seen(box) is Box one && IsSeen(one) ? one : (Box?)null);
                    return;
                }

                _marks++;
                if (!mark.IsTiled) Colour(mark, here[0]);
                var stays = mark.Stays;
                if (ink.IsInks && mark.Parts != null && mark.Parts.Sum() * 100 * stays > _check._ink)
                {
                    _check._ink = mark.Parts.Sum() * 100 * stays;
                    _check._inkAt = What(mark, here[0]);
                }
                if (stays >= 1 && (mark.Photo?.Inks != null ? mark.Photo.MostInk : mark.Shade?.MostInk) > Math.Max(MostInk, _check._ink)) Inky(mark, here[0]);
                if (mark.What == "line" && !isGuide) Thin(mark.Width, here[0], "");
                else if (isGuide && !ink.IsCut) _check._looking.Put(_guiding, (mark, here[0]), 200);
                if (ink.Kind != "spot" || ink.IsBook) _hairs.Take(mark, "", Seen);
                if (IsRich(mark)) _check._rich.Add(What(mark, here[0]));
                if (mark.What == "picture")
                {
                    _check._pictures++;
                    // Of a crumb of one nobody sees how sharp it is.
                    if (mark.Dpi > 0 && Math.Min(here[0].Width, here[0].Height) * PdfPage.Mm > 1)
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
                    Near(mark, box, hair);
                    if (_fields.Count < 200 && Math.Min(box.Width, box.Height) * PdfPage.Mm > 5) _fields.Add(box);
                }
            }

            /// <summary>
            /// Whether something is on the page. What lies wholly beside it is there for the printer: marks, a strip of colours, a name. What
            /// only touches the cut line there may be a mark too, or else what is meant to be its bleed.
            /// </summary>
            private bool IsHere(PdfMark mark, Box box)
            {
                var trim = _page.Trim;
                const double hair = Same / PdfPage.Mm;
                var by = mark.What == "line" || mark.Ink.Named.Contains(PdfInk.Every) ? hair : -hair;
                return box.X1 > trim.X0 + by && box.X0 < trim.X1 - by && box.Y1 > trim.Y0 + by && box.Y0 < trim.Y1 - by;
            }

            /// <summary>What kind of colour it has, and whether that is one that was asked for.</summary>
            private void Colour(PdfMark mark, Box here)
            {
                var ink = mark.Ink;
                if (ink.Named.Contains(PdfInk.Every)) _check._every.Add(What(mark, here));
                if (ink.Kind == "spot") _check._spots.UnionWith(ink.Named.Where(one => one != PdfInk.Every));
                foreach (var name in ink.Kind == "spot" ? ink.Named : new[] { ink.Kind })
                {
                    _check._inks.TryGetValue(name, out var count);
                    _check._inks[name] = count + 1;
                }
                // Black and its greys are fine beside any colours; named inks are asked for by their names.
                var isGray = ink.Kind == "gray" || _check._colors == "gray" && ink.IsBlack(mark.Parts);
                if (_check._colors != null && ink.Kind != "spot" && !isGray && ink.Kind != _check._colors)
                    _check._wrong.Add((ink.Kind == "unknown" ? "of unknown colours, " : ink.Kind + " ") + What(mark, here));
                else if (_check._press != null && (ink == PdfInk.Rgb || ink == PdfInk.Cmyk) && ink.Kind != _check._press)
                    _check._foreign.Add(ink.Kind + " " + What(mark, here));
                else if (_check._isPlain && (ink == PdfInk.OwnCmyk || ink == PdfInk.OwnGray))
                    _check._own.Add(ink.Kind + " " + What(mark, here));
            }

            /// <summary>
            /// Whether it is in a colour that becomes another where it is printed over something: black over a colour is meant so, and so is a
            /// thin line that closes a gap.
            /// </summary>
            private static bool IsMixed(PdfMark mark)
            {
                return mark.Ink.Kind == "cmyk" && mark.Parts != null && !mark.Ink.IsBlack(mark.Parts) &&
                       !(mark.What == "line" && mark.Width * PdfPage.Mm < Trap);
            }

            /// <summary>Whether it is small letters in what looks black and is made of three inks at least.</summary>
            private static bool IsRich(PdfMark mark)
            {
                if (mark.What != "text" || !(mark.Size < SmallText) || mark.Parts == null || mark.Ink.Kind != "cmyk") return false;
                var inks = new float[4];
                mark.Ink.Press(mark.Parts, inks);
                return inks.Count(one => one >= 0.1) > 2 && mark.Ink.Lights(mark.Parts).Max() < 0.25;
            }

            /// <summary>A line so thick, points.</summary>
            private void Thin(double width, Box box, string colour)
            {
                width *= PdfPage.Mm;
                _check._width = Math.Min(_check._width, width);
                if (width < Thinnest) _check._thin.Add(colour + Number(width, 3) + " mm " + At(box), width);
            }

            /// <summary>Whether a picture's data is whole, its mask's too.</summary>
            private void Sound(PdfMark mark)
            {
                foreach (var one in new[] { mark.Photo, mark.Photo.Mask }.Where(one => one != null))
                {
                    if (one.Closed != null) _check._closed.Add(one.Closed);
                    if (one.Fault != null) _check._damaged.Add(What(mark, mark.Boxes[0]) + ", which " + one.Fault);
                }
            }

            /// <summary>Where of what is seen of a picture or a gradient there is the most ink.</summary>
            private void Inky(PdfMark mark, Box seen)
            {
                void Is(double ink, Spot at)
                {
                    if (ink <= _check._ink || !seen.Has(at)) return;
                    _check._ink = ink;
                    _check._inkAt = mark.What + " " + At(new Box { X0 = at.X, Y0 = at.Y, X1 = at.X, Y1 = at.Y });
                }
                if (mark.IsTile) Is(mark.Photo?.MostInk ?? mark.Shade.MostInk, seen.Middle); // it is there somewhere
                else if (mark.Shade != null)
                {
                    var (ink, at) = mark.Shade.Most(mark.At, seen);
                    Is(ink, at);
                }
                else
                    for (var i = 0; i < mark.Photo.Inks.Means.Length; i++)
                    {
                        if (mark.Photo.Inks.Means[i] * 2 <= _check._ink) continue;
                        var place = mark.Photo.Inks.Middle(i);
                        Is(mark.Photo.Inks.Means[i] * 2, mark.At.On(place.X, place.Y));
                    }
            }

            /// <summary>How near it comes to the cut line from inside; what goes on past that is meant to.</summary>
            private void Near(PdfMark mark, Box box, double hair)
            {
                var trim = _page.Trim;
                var inside = new[] { box.X0 - trim.X0, trim.X1 - box.X1, box.Y0 - trim.Y0, trim.Y1 - box.Y1 };
                if (mark.What == "text" && inside.Min() <= hair) _check._cut.Add(What(mark, box));
                for (var side = 0; side < inside.Length; side++)
                    if (inside[side] > hair && (_check._nearest == null || inside[side] * PdfPage.Mm < _check._nearest.Value.far))
                        _check._nearest = (inside[side] * PdfPage.Mm, What(mark, box), PdfSide.Names[side] + " edge");
            }

            private string What(PdfMark mark, Box box)
            {
                return mark.What + (mark.What == "picture" || mark.What == "shape" ? Large(box) : "") + " " + At(box);
            }

            private static string Large(Box box)
            {
                double width = box.Width * PdfPage.Mm, height = box.Height * PdfPage.Mm;
                return " of " + Of((width, height), Math.Min(width, height) < 10 ? 1 : 0) + " mm";
            }

            /// <summary>Where the middle of it is, from the bottom left corner of the page as it is shown.</summary>
            private string At(Box box)
            {
                var trim = _page.Trim;
                double x = (Math.Max(box.X0, trim.X0) + Math.Min(box.X1, trim.X1)) / 2 - trim.X0;
                double y = (Math.Max(box.Y0, trim.Y0) + Math.Min(box.Y1, trim.Y1)) / 2 - trim.Y0;
                return "at " + Number(x * PdfPage.Mm, 0) + "," + Number(y * PdfPage.Mm, 0) + _called;
            }
        }

        // ------------------------------------------------------------ in words

        private static string Of((double width, double height) size, int places)
        {
            return Number(size.width, places) + " x " + Number(size.height, places);
        }

        private static string Number(double number, int places)
        {
            return Math.Round(number, places).ToString("0.###", CultureInfo.InvariantCulture);
        }

        private static string Counted(int count, string what, string several = null)
        {
            return count + " " + (count == 1 ? what : several ?? what + "s");
        }
    }
}
