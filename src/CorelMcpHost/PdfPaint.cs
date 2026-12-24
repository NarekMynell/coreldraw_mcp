using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace CorelMcp.Host
{
    /// <summary>What a colour is made of: a printer's four inks, a screen's three lights, or an ink with its own name.</summary>
    internal sealed class PdfInk
    {
        public static readonly PdfInk Gray = new PdfInk("gray", 1), Rgb = new PdfInk("rgb", 3), Cmyk = new PdfInk("cmyk", 4);
        public static readonly PdfInk Lab = new PdfInk("lab", 3), Unknown = new PdfInk("unknown", 0);

        /// <summary>The colour of marks for the press: every ink there is, full.</summary>
        public const string Every = "All";

        public readonly string Kind;
        public readonly int Parts;

        /// <summary>The inks with names of their own in it (a Pantone, CutContour).</summary>
        public readonly string[] Named;

        public PdfInk(string kind, int parts, params string[] named)
        {
            Kind = kind;
            Parts = parts;
            Named = named;
        }

        /// <summary>The colour a page begins with in it: black, or inks called by their names full.</summary>
        public double[] First => this == Cmyk ? new double[] { 0, 0, 0, 1 } :
            Enumerable.Repeat(Kind == "spot" || Kind == "cmyk" ? 1.0 : 0, Parts).ToArray();

        /// <summary>Whether nothing is printed in that colour: the paper stays bare.</summary>
        public bool IsBare(double[] parts)
        {
            if (parts == null || parts.Length < Parts || Parts == 0) return false;
            const double hair = 0.004;
            return Kind == "gray" || Kind == "rgb" ? parts.All(one => one >= 1 - hair) :
                Kind == "lab" ? parts[0] >= 100 - hair : parts.All(one => one <= hair);
        }
    }

    /// <summary>One thing a page paints.</summary>
    internal sealed class PdfMark
    {
        /// <summary>shape, line, text or picture.</summary>
        public string What;

        /// <summary>Where, each part of it by itself, in the page's points; what a frame round it cuts off isn't there.</summary>
        public List<Box> Boxes;

        public PdfInk Ink;
        public double[] Parts;

        /// <summary>A line's thickness, points.</summary>
        public double Width;

        /// <summary>A picture's dots an inch where it is coarsest, as large as it is printed.</summary>
        public double Dpi;

        public PdfFont Font;

        /// <summary>What lies under it is printed too: white then prints nothing.</summary>
        public bool Over;

        /// <summary>Something under it shows through.</summary>
        public bool Clear;

        public bool IsBare => Ink.IsBare(Parts);
    }

    internal sealed class PdfFont
    {
        public string Name;

        /// <summary>Its letters are in the file.</summary>
        public bool Inside;

        /// <summary>A letter takes two bytes.</summary>
        public bool Wide;

        public readonly Dictionary<int, double> Widths = new Dictionary<int, double>();
        public double Usual = 500;
        public double Up = 750, Down = -220;
    }

    /// <summary>
    /// Goes through what a page is drawn with and tells of everything it paints: where, in what colour, how thin, how
    /// sharp. Frames and patterns in it too. Nothing is drawn: what lies under something else is told all the same.
    /// </summary>
    internal sealed class PdfPaint
    {
        /// <summary>
        /// A drawing in a drawing in a drawing; and how many steps it all may take, of which each of those is many: a small
        /// file can draw one in the other a billion times.
        /// </summary>
        private const int Deepest = 24;
        private const long MostSteps = 20000000;
        private const int Another = 100;

        private static readonly HashSet<string> Process = new HashSet<string> { "Cyan", "Magenta", "Yellow", "Black", "None" };

        private readonly PdfFile _file;
        private readonly Action<PdfMark> _each;
        private readonly Dictionary<object, PdfInk> _inks = new Dictionary<object, PdfInk>();
        private readonly Dictionary<PdfDict, PdfFont> _fonts = new Dictionary<PdfDict, PdfFont>();
        private long _steps;

        /// <summary>What a program that shows the page stumbles over, and how often: the file is broken.</summary>
        public readonly Dictionary<string, int> Faults = new Dictionary<string, int>();

        /// <summary>The words that mean nothing here: marks for other programs, how lines are dashed and joined.</summary>
        private static readonly HashSet<string> Passed = new HashSet<string>
        {
            "BDC", "BMC", "BX", "DP", "EMC", "ET", "EX", "J", "M", "MP", "d", "d0", "d1", "i", "j", "ri"
        };

        /// <summary>The pattern's shape while its tile is looked at: that is where all of it is.</summary>
        private List<Box> _tiled;

        public PdfPaint(PdfFile file, Action<PdfMark> each)
        {
            _file = file;
            _each = each;
        }

        /// <summary>From a place in a drawing to the page's points.</summary>
        private struct Turn
        {
            public double A, B, C, D, E, F;

            public static readonly Turn None = new Turn { A = 1, D = 1 };

            public static Turn Of(double[] n)
            {
                return n == null || n.Length < 6 ? None : new Turn { A = n[0], B = n[1], C = n[2], D = n[3], E = n[4], F = n[5] };
            }

            /// <summary>This one first, then the other.</summary>
            public Turn Then(Turn o)
            {
                return new Turn
                {
                    A = A * o.A + B * o.C, B = A * o.B + B * o.D, C = C * o.A + D * o.C, D = C * o.B + D * o.D,
                    E = E * o.A + F * o.C + o.E, F = E * o.B + F * o.D + o.F
                };
            }

            public Spot On(double x, double y)
            {
                return new Spot(x * A + y * C + E, x * B + y * D + F);
            }

            /// <summary>How much larger it makes things, one way with the other.</summary>
            public double Scale => Math.Sqrt(Math.Abs(A * D - B * C));

            public Box On(Box box)
            {
                return Box.Of(new[] { On(box.X0, box.Y0), On(box.X1, box.Y0), On(box.X1, box.Y1), On(box.X0, box.Y1) });
            }
        }

        private sealed class State
        {
            public Turn At = Turn.None;
            public Box Frame;
            public PdfInk Fill = PdfInk.Gray, Line = PdfInk.Gray;
            public double[] FillParts = { 0 }, LineParts = { 0 };
            public PdfStream FillTile, LineTile;
            public double Width = 1;
            public bool FillOver, LineOver, Clear;
            public PdfFont Font;
            public double Size, Wide = 1, Letter, Word, Lead, Rise;
            public int Mode;

            public State Copy()
            {
                return (State)MemberwiseClone();
            }
        }

        public void Page(PdfPage page)
        {
            if (page.Dict["Contents"] != null) Draw(Parts(page), page.Resources, new State { Frame = page.Media }, 0);
        }

        /// <summary>What a page is drawn with is often in parts, each unpacked as its turn comes.</summary>
        private IEnumerable<byte[]> Parts(PdfPage page)
        {
            var contents = _file.Get(page.Dict, "Contents");
            foreach (var part in contents is List<object> parts ? parts.Select(_file.Get) : new[] { contents })
                if (part is PdfStream stream && _file.Read(stream) is byte[] data) yield return data;
                else Fault("a drawing that isn't in the file");
        }

        private void Draw(IEnumerable<byte[]> drawing, PdfDict resources, State state, int depth)
        {
            var parts = drawing.GetEnumerator();
            if (!parts.MoveNext()) return;
            var reader = new PdfReader(parts.Current);
            var args = new List<object>();
            var kept = new Stack<State>();
            var path = new Path();
            var framed = false;
            Turn text = Turn.None, line = Turn.None;

            double[] Numbers(int count)
            {
                var numbers = args.OfType<double>().ToArray();
                return numbers.Length < count ? null : numbers.Skip(numbers.Length - count).ToArray();
            }
            string Named() => args.Count == 0 ? null : (args[args.Count - 1] as PdfName)?.Text;
            object Resource(string kind, string name)
            {
                var found = name == null ? null : _file.Get(_file.Part(resources, kind), name);
                if (found == null) Fault("a " + (kind == "XObject" ? "picture" : kind.ToLowerInvariant()) + " that isn't in the file");
                return found;
            }

            void Colour(bool fill, PdfInk ink, double[] mix, PdfStream tile = null)
            {
                if (fill)
                {
                    state.Fill = ink;
                    state.FillParts = mix;
                    state.FillTile = tile;
                }
                else
                {
                    state.Line = ink;
                    state.LineParts = mix;
                    state.LineTile = tile;
                }
            }

            void Pattern(bool fill)
            {
                var pattern = Resource("Pattern", Named());
                var dict = PdfFile.Dict(pattern);
                if (dict == null) Colour(fill, PdfInk.Unknown, null);
                else if (pattern is PdfStream tile) Colour(fill, fill ? state.Fill : state.Line, Numbers(1), tile);
                else Colour(fill, Ink(_file.Get(_file.Part(dict, "Shading"), "ColorSpace"), resources), null);
            }

            void Paint(bool fill, bool stroke)
            {
                path.End();
                if (fill) Mark("shape", path.Boxes, state, true, depth, resources);
                if (stroke)
                {
                    // As thick as it is printed: a zero is as thin as the printer can.
                    var width = state.Width * state.At.Scale;
                    Mark("line", path.Boxes.Select(box => Grown(box, width / 2)).ToList(), state, false, depth, resources, width);
                }
                Leave();
            }

            void Leave()
            {
                path.End();
                if (framed) state.Frame = Cut(path.Whole, state.Frame) ?? new Box();
                framed = false;
                path = new Path();
            }

            void Say(byte[] said)
            {
                var font = state.Font;
                if (font == null) return;
                double along = 0;
                for (var i = 0; i < said.Length; i++)
                {
                    int code = said[i];
                    if (font.Wide && i + 1 < said.Length) code = code << 8 | said[++i];
                    along += (font.Widths.TryGetValue(code, out var width) ? width : font.Usual) / 1000 * state.Size + state.Letter;
                    if (code == 32 && !font.Wide) along += state.Word;
                }
                along *= state.Wide;
                var on = text.Then(state.At);
                // Words of blanks print nothing; mode 3 is text nobody sees, 7 only a frame.
                if (state.Mode != 3 && state.Mode != 7 && (font.Wide || said.Any(one => one > 32)))
                {
                    var box = on.On(new Box
                    {
                        X0 = Math.Min(0, along), X1 = Math.Max(0, along),
                        Y0 = state.Rise + font.Down / 1000 * state.Size, Y1 = state.Rise + font.Up / 1000 * state.Size
                    });
                    Mark("text", new List<Box> { box }, state, state.Mode % 4 != 1, depth, resources, 0, font);
                }
                text = new Turn { A = 1, D = 1, E = along }.Then(text);
            }

            void NextLine(double x, double y) => text = line = new Turn { A = 1, D = 1, E = x, F = y }.Then(line);

            while (true)
            {
                var one = reader.Next();
                if (one == PdfReader.End)
                {
                    if (!parts.MoveNext()) return;
                    reader = new PdfReader(parts.Current);
                    continue;
                }
                if (!(one is PdfWord word))
                {
                    args.Add(one);
                    if (args.Count > 4096) args.Clear();
                    continue;
                }
                Step(1);
                double[] n;
                switch (word.Text)
                {
                    case "q":
                        kept.Push(state.Copy());
                        if (kept.Count > 100000) throw new InvalidDataException("it is nested too deep");
                        break;
                    case "Q":
                        if (kept.Count > 0) state = kept.Pop();
                        break;
                    case "cm":
                        if ((n = Numbers(6)) != null) state.At = Turn.Of(n).Then(state.At);
                        break;
                    case "w":
                        if ((n = Numbers(1)) != null) state.Width = Math.Abs(n[0]);
                        break;
                    case "gs":
                        if (_file.Part(_file.Part(resources, "ExtGState"), Named() ?? "") is PdfDict how) Setting(state, how);
                        break;

                    // what is drawn
                    case "m":
                        if ((n = Numbers(2)) != null) path.Begin(state.At.On(n[0], n[1]));
                        break;
                    case "l":
                        if ((n = Numbers(2)) != null) path.To(state.At.On(n[0], n[1]));
                        break;
                    case "c":
                        if ((n = Numbers(6)) != null)
                            path.Bend(state.At.On(n[0], n[1]), state.At.On(n[2], n[3]), state.At.On(n[4], n[5]));
                        break;
                    case "v":
                        if ((n = Numbers(4)) != null) path.Bend(path.Here, state.At.On(n[0], n[1]), state.At.On(n[2], n[3]));
                        break;
                    case "y":
                        if ((n = Numbers(4)) != null)
                            path.Bend(state.At.On(n[0], n[1]), state.At.On(n[2], n[3]), state.At.On(n[2], n[3]));
                        break;
                    case "h":
                        path.Close();
                        break;
                    case "re":
                        if ((n = Numbers(4)) == null) break;
                        path.Begin(state.At.On(n[0], n[1]));
                        path.To(state.At.On(n[0] + n[2], n[1]));
                        path.To(state.At.On(n[0] + n[2], n[1] + n[3]));
                        path.To(state.At.On(n[0], n[1] + n[3]));
                        path.Close();
                        break;
                    case "W":
                    case "W*":
                        framed = true;
                        break;
                    case "n":
                        Leave();
                        break;
                    case "S":
                    case "s":
                        Paint(false, true);
                        break;
                    case "f":
                    case "F":
                    case "f*":
                        Paint(true, false);
                        break;
                    case "B":
                    case "B*":
                    case "b":
                    case "b*":
                        Paint(true, true);
                        break;

                    // in what colour
                    case "g":
                    case "G":
                        if ((n = Numbers(1)) != null) Colour(word.Text == "g", PdfInk.Gray, n);
                        break;
                    case "rg":
                    case "RG":
                        if ((n = Numbers(3)) != null) Colour(word.Text == "rg", PdfInk.Rgb, n);
                        break;
                    case "k":
                    case "K":
                        if ((n = Numbers(4)) != null) Colour(word.Text == "k", PdfInk.Cmyk, n);
                        break;
                    case "cs":
                    case "CS":
                        var ink = Ink(args.LastOrDefault(), resources);
                        Colour(word.Text == "cs", ink, ink.First);
                        break;
                    case "sc":
                    case "SC":
                    case "scn":
                    case "SCN":
                        var fills = word.Text[0] == 's';
                        if (Named() != null) Pattern(fills);
                        else if ((n = Numbers(1)) != null) Colour(fills, fills ? state.Fill : state.Line, n);
                        break;

                    // pictures, and drawings in the drawing
                    case "sh":
                        var shade = _file.Part(_file.Part(resources, "Shading"), Named() ?? "");
                        if (shade != null)
                            Emit(new PdfMark
                            {
                                What = "shape", Ink = Ink(shade["ColorSpace"], resources), Over = state.FillOver, Clear = state.Clear
                            }, new List<Box> { state.Frame }, state);
                        break;
                    case "Do":
                        if (!(Resource("XObject", Named()) is PdfStream inner)) break;
                        if (_file.Name(inner.Dict, "Subtype") == "Image") Picture(inner.Dict, state, resources, depth);
                        else Inner(inner, state, resources, depth);
                        break;
                    case "BI":
                        Picture(Inline(reader), state, resources, depth);
                        break;

                    // text
                    case "BT":
                        text = line = Turn.None;
                        break;
                    case "Tf":
                        if ((n = Numbers(1)) == null) break;
                        state.Size = n[0];
                        state.Font = Font(PdfFile.Dict(Resource("Font", args.OfType<PdfName>().LastOrDefault()?.Text)));
                        break;
                    case "Tm":
                        if ((n = Numbers(6)) != null) text = line = Turn.Of(n);
                        break;
                    case "Td":
                    case "TD":
                        if ((n = Numbers(2)) == null) break;
                        if (word.Text == "TD") state.Lead = -n[1];
                        NextLine(n[0], n[1]);
                        break;
                    case "T*":
                        NextLine(0, -state.Lead);
                        break;
                    case "Tc":
                        if ((n = Numbers(1)) != null) state.Letter = n[0];
                        break;
                    case "Tw":
                        if ((n = Numbers(1)) != null) state.Word = n[0];
                        break;
                    case "Tz":
                        if ((n = Numbers(1)) != null) state.Wide = n[0] / 100;
                        break;
                    case "TL":
                        if ((n = Numbers(1)) != null) state.Lead = n[0];
                        break;
                    case "Ts":
                        if ((n = Numbers(1)) != null) state.Rise = n[0];
                        break;
                    case "Tr":
                        if ((n = Numbers(1)) != null) state.Mode = (int)n[0];
                        break;
                    case "\"":
                        if ((n = Numbers(2)) != null)
                        {
                            state.Word = n[0];
                            state.Letter = n[1];
                        }
                        goto case "'";
                    case "'":
                        NextLine(0, -state.Lead);
                        goto case "Tj";
                    case "Tj":
                        if (args.LastOrDefault() is byte[] said) Say(said);
                        break;
                    case "TJ":
                        foreach (var part in args.LastOrDefault() as List<object> ?? new List<object>())
                            if (part is byte[] piece) Say(piece);
                            else if (part is double back)
                                text = new Turn { A = 1, D = 1, E = -back / 1000 * state.Size * state.Wide }.Then(text);
                        break;
                    default:
                        if (!Passed.Contains(word.Text)) Fault("words no program knows");
                        break;
                }
                args.Clear();
            }
        }

        private void Fault(string what)
        {
            Faults.TryGetValue(what, out var count);
            Faults[what] = count + 1;
        }

        // ------------------------------------------------------------ what is painted

        private void Mark(string what, List<Box> boxes, State state, bool fill, int depth, PdfDict resources, double width = 0,
            PdfFont font = null)
        {
            var tile = fill ? state.FillTile : state.LineTile;
            if (tile != null && _tiled == null)
            {
                // What it is filled with: the tile's own colours, pictures and lines, wherever the shape is.
                _tiled = boxes.Select(box => Cut(box, state.Frame)).Where(box => box != null).Select(box => box.Value).ToList();
                var with = new State { Frame = Everywhere, Clear = state.Clear };
                if (_file.Number(tile.Dict, "PaintType", 1) == 2) // it has no colours of its own: the one it was given
                {
                    with.Fill = with.Line = fill ? state.Fill : state.Line;
                    with.FillParts = with.LineParts = fill ? state.FillParts : state.LineParts;
                }
                if (_tiled.Count > 0) Inner(tile, with, resources, depth);
                _tiled = null;
                return;
            }
            Emit(new PdfMark
            {
                What = what, Ink = fill ? state.Fill : state.Line, Parts = fill ? state.FillParts : state.LineParts,
                Over = fill ? state.FillOver : state.LineOver, Clear = state.Clear, Width = width, Font = font
            }, boxes, state);
        }

        private void Emit(PdfMark mark, List<Box> boxes, State state)
        {
            mark.Boxes = _tiled ?? new List<Box>(boxes.Count);
            if (_tiled == null)
                foreach (var box in boxes)
                    if (Cut(box, state.Frame) is Box seen) mark.Boxes.Add(seen);
            if (mark.Boxes.Count > 0) _each(mark);
        }

        private void Picture(PdfDict picture, State state, PdfDict resources, int depth)
        {
            double Size(string whole, string brief) => _file.Number(picture, whole, _file.Number(picture, brief, 0));
            double across = Size("Width", "W"), down = Size("Height", "H");
            if (across < 1 || down < 1) return;
            double wide = new Spot(0, 0).To(new Spot(state.At.A, state.At.B)) / 72;
            double high = new Spot(0, 0).To(new Spot(state.At.C, state.At.D)) / 72;
            var stencil = (_file.Get(picture, "ImageMask") ?? _file.Get(picture, "IM")) is bool only && only;
            Emit(new PdfMark
            {
                What = "picture",
                Ink = stencil ? state.Fill : Ink(picture["ColorSpace"] ?? picture["CS"], resources),
                Parts = stencil ? state.FillParts : null,
                // One dot of a single colour spread over a field is no coarse picture.
                Dpi = across * down <= 4 || wide <= 0 || high <= 0 ? 0 : Math.Min(across / wide, down / high),
                Over = state.FillOver,
                Clear = state.Clear || _file.Get(picture, "SMask") is PdfStream
            }, new List<Box> { state.At.On(new Box { X1 = 1, Y1 = 1 }) }, state);
        }

        /// <summary>A drawing in the drawing, in its own frame.</summary>
        private void Inner(PdfStream drawing, State state, PdfDict resources, int depth)
        {
            if (depth >= Deepest) throw new InvalidDataException("it is nested too deep");
            var inner = state.Copy();
            inner.At = Turn.Of(_file.Numbers(drawing.Dict["Matrix"], 6)).Then(state.At);
            var frame = _file.Numbers(drawing.Dict["BBox"], 4);
            if (frame != null && _tiled == null)
            {
                var cut = Cut(inner.At.On(new Box { X0 = frame[0], Y0 = frame[1], X1 = frame[2], Y1 = frame[3] }), state.Frame);
                if (cut == null) return;
                inner.Frame = cut.Value;
            }
            Step(Another);
            if (_file.Read(drawing) is byte[] data)
                Draw(new[] { data }, _file.Part(drawing.Dict, "Resources") ?? resources, inner, depth + 1);
        }

        private void Step(int steps)
        {
            if ((_steps += steps) > MostSteps) throw new InvalidDataException("there is more in it than can be looked at");
        }

        /// <summary>A small picture written among the strokes: its head, the reader left after it.</summary>
        private static PdfDict Inline(PdfReader reader)
        {
            var items = new List<object>();
            for (var one = reader.Next(); one != PdfReader.End && !PdfReader.Says(one, "ID"); one = reader.Next()) items.Add(one);
            var data = reader.Data;
            for (var at = reader.At + 1; at + 2 < data.Length; at++)
            {
                if (data[at] != 'E' || data[at + 1] != 'I' || !PdfReader.IsSpace(data[at - 1]) || !PdfReader.IsSpace(data[at + 2])) continue;
                // Dots can spell EI too: after the true one come words.
                var words = true;
                for (var i = at + 3; i < Math.Min(at + 15, data.Length) && words; i++)
                    words = data[i] <= 126 && (data[i] >= 32 || PdfReader.IsSpace(data[i]));
                if (!words) continue;
                reader.At = at + 2;
                return new PdfDict(items);
            }
            reader.At = data.Length;
            return new PdfDict(items);
        }

        private void Setting(State state, PdfDict how)
        {
            state.Width = _file.Number(how, "LW", state.Width);
            if (_file.Get(how, "OP") is bool line) state.LineOver = state.FillOver = line;
            if (_file.Get(how, "op") is bool fill) state.FillOver = fill;
            if (how["ca"] == null && how["CA"] == null && how["SMask"] == null && how["BM"] == null) return;
            var mode = (_file.Get(how, "BM") as List<object>)?.FirstOrDefault() ?? _file.Get(how, "BM");
            state.Clear = _file.Number(how, "ca", 1) < 1 || _file.Number(how, "CA", 1) < 1 || _file.Part(how, "SMask") != null ||
                          mode is PdfName name && name.Text != "Normal" && name.Text != "Compatible";
        }

        // ------------------------------------------------------------ colours and letters

        private PdfInk Ink(object space, PdfDict resources, int depth = 0)
        {
            space = _file.Get(space);
            if (space is PdfName name)
                switch (name.Text)
                {
                    case "DeviceGray":
                    case "CalGray":
                    case "G":
                        return PdfInk.Gray;
                    case "DeviceRGB":
                    case "CalRGB":
                    case "RGB":
                        return PdfInk.Rgb;
                    case "DeviceCMYK":
                    case "CMYK":
                        return PdfInk.Cmyk;
                    default:
                        var named = depth > 8 ? null : _file.Get(_file.Part(resources, "ColorSpace"), name.Text);
                        if (named != null) return Ink(named, resources, depth + 1);
                        if (name.Text != "Pattern") Fault("a colour space that isn't in the file");
                        return PdfInk.Unknown;
                }
            if (!(space is List<object> list) || list.Count == 0 || depth > 8) return PdfInk.Unknown;
            if (!_inks.TryGetValue(list, out var ink)) _inks[list] = ink = Listed(list, resources, depth);
            return ink;
        }

        private PdfInk Listed(List<object> list, PdfDict resources, int depth)
        {
            var second = list.Count > 1 ? _file.Get(list[1]) : null;
            switch ((_file.Get(list[0]) as PdfName)?.Text)
            {
                case "ICCBased":
                    var parts = _file.Number(PdfFile.Dict(second), "N", 0);
                    return parts == 1 ? PdfInk.Gray : parts == 3 ? PdfInk.Rgb : parts == 4 ? PdfInk.Cmyk : PdfInk.Unknown;
                case "Lab":
                    return PdfInk.Lab;
                case "Indexed":
                case "I":
                    // A table of colours: what is written is a place in it, so its first one says nothing of white.
                    var of = Ink(second, resources, depth + 1);
                    return new PdfInk(of.Kind, 0, of.Named);
                case "Separation":
                case "DeviceN":
                    var names = (second is List<object> several ? several.Select(_file.Get) : new[] { second })
                        .OfType<PdfName>().Select(one => one.Text).ToArray();
                    var own = names.Where(one => !Process.Contains(one)).ToArray();
                    return own.Length > 0 ? new PdfInk("spot", names.Length, own) : new PdfInk("cmyk", names.Length);
                case "Pattern": // with the colour space of tiles that have no colours of their own
                    return second == null ? PdfInk.Unknown : Ink(second, resources, depth + 1);
                default:
                    return Ink(list[0], resources, depth + 1);
            }
        }

        private PdfFont Font(PdfDict dict)
        {
            if (dict == null) return null;
            if (_fonts.TryGetValue(dict, out var font)) return font;
            _fonts[dict] = font = new PdfFont { Name = Plain(_file.Name(dict, "BaseFont") ?? _file.Name(dict, "Name") ?? "?") };
            var kind = _file.Name(dict, "Subtype");
            var inner = (_file.Get(dict, "DescendantFonts") as List<object>)?.Select(_file.Get).OfType<PdfDict>().FirstOrDefault();
            font.Wide = kind == "Type0";
            var about = _file.Part(inner ?? dict, "FontDescriptor");
            font.Inside = kind == "Type3" || new[] { "FontFile", "FontFile2", "FontFile3" }.Any(one => _file.Get(about, one) is PdfStream);
            font.Up = Math.Max(300, Math.Min(1200, _file.Number(about, "CapHeight", _file.Number(about, "Ascent", font.Up))));
            font.Down = -Math.Min(400, Math.Abs(_file.Number(about, "Descent", font.Down)));
            if (font.Wide)
            {
                font.Usual = _file.Number(inner, "DW", 1000);
                Spans(font, (_file.Get(inner, "W") as List<object>)?.Select(_file.Get).ToList() ?? new List<object>());
                return font;
            }
            font.Usual = _file.Number(about, "MissingWidth", font.Usual);
            var first = (int)_file.Number(dict, "FirstChar", 0);
            // A letter drawn by hand (Type 3) is measured in a scale of its own.
            var scale = kind == "Type3" ? 1000 * Math.Abs(_file.Numbers(dict["FontMatrix"], 6)?[0] ?? 0.001) : 1;
            var widths = _file.Numbers(dict["Widths"], 1) ?? new double[0];
            for (var i = 0; i < widths.Length; i++) font.Widths[first + i] = widths[i] * scale;
            return font;
        }

        /// <summary>Widths as a font of many letters lists them: 5 [500 600], or 7 20 1000 for a run of one width.</summary>
        private void Spans(PdfFont font, List<object> list)
        {
            var most = 300000; // widths said over and over would take for ever
            for (var i = 0; i + 1 < list.Count && most > 0; i++)
            {
                if (!(list[i] is double first)) continue;
                if (list[i + 1] is List<object> each)
                {
                    var widths = each.Select(_file.Get).OfType<double>().ToArray();
                    for (var at = 0; at < widths.Length; at++, most--) font.Widths[(int)first + at] = widths[at];
                    i++;
                }
                else if (i + 2 < list.Count && list[i + 1] is double last && list[i + 2] is double width)
                {
                    for (var code = Math.Max(0, (int)first); code <= Math.Min(last, 65535); code++, most--) font.Widths[code] = width;
                    i += 2;
                }
            }
        }

        /// <summary>ABCDEF+Arial-BoldMT, a part of a font put in the file, by the font's own name.</summary>
        private static string Plain(string name)
        {
            return name.Length > 7 && name[6] == '+' && name.Take(6).All(char.IsUpper) ? name.Substring(7) : name;
        }

        // ------------------------------------------------------------ where

        private static readonly Box Everywhere = new Box { X0 = -1e9, Y0 = -1e9, X1 = 1e9, Y1 = 1e9 };

        private static Box Grown(Box box, double by)
        {
            return new Box { X0 = box.X0 - by, Y0 = box.Y0 - by, X1 = box.X1 + by, Y1 = box.Y1 + by };
        }

        /// <summary>What of a box is in the frame; null: nothing.</summary>
        private static Box? Cut(Box box, Box frame)
        {
            var cut = new Box
            {
                X0 = Math.Max(box.X0, frame.X0), Y0 = Math.Max(box.Y0, frame.Y0),
                X1 = Math.Min(box.X1, frame.X1), Y1 = Math.Min(box.Y1, frame.Y1)
            };
            return cut.X0 <= cut.X1 && cut.Y0 <= cut.Y1 ? cut : (Box?)null;
        }

        /// <summary>The path being drawn: the box round each of its parts, its bends by where they really go.</summary>
        private sealed class Path
        {
            public readonly List<Box> Boxes = new List<Box>();
            private Box _box;
            private bool _any;
            private Spot _first;

            public Spot Here { get; private set; }

            public Box Whole => Boxes.Count == 0 ? new Box { X0 = 1, X1 = -1 } : new Box
            {
                X0 = Boxes.Min(box => box.X0), Y0 = Boxes.Min(box => box.Y0),
                X1 = Boxes.Max(box => box.X1), Y1 = Boxes.Max(box => box.Y1)
            };

            public void Begin(Spot at)
            {
                End();
                _first = Here = at;
            }

            public void To(Spot at)
            {
                Take(Here);
                Take(at);
                Here = at;
            }

            public void Bend(Spot one, Spot two, Spot at)
            {
                var from = Here;
                To(at);
                if (_box.Has(one) && _box.Has(two)) return;
                foreach (var t in Ends(from.X, one.X, two.X, at.X).Concat(Ends(from.Y, one.Y, two.Y, at.Y)))
                    Take(new Spot(On(from.X, one.X, two.X, at.X, t), On(from.Y, one.Y, two.Y, at.Y, t)));
            }

            public void Close()
            {
                Here = _first;
            }

            /// <summary>That part is whole; one of a single place is none.</summary>
            public void End()
            {
                if (_any) Boxes.Add(_box);
                _any = false;
            }

            private void Take(Spot at)
            {
                if (!_any) _box = new Box { X0 = at.X, Y0 = at.Y, X1 = at.X, Y1 = at.Y };
                _any = true;
                _box.X0 = Math.Min(_box.X0, at.X);
                _box.Y0 = Math.Min(_box.Y0, at.Y);
                _box.X1 = Math.Max(_box.X1, at.X);
                _box.Y1 = Math.Max(_box.Y1, at.Y);
            }

            private static double On(double a, double b, double c, double d, double t)
            {
                var s = 1 - t;
                return s * s * s * a + 3 * s * s * t * b + 3 * s * t * t * c + t * t * t * d;
            }

            /// <summary>Where along a bend it turns back in one direction.</summary>
            private static IEnumerable<double> Ends(double a, double b, double c, double d)
            {
                double p = d - a + 3 * (b - c), q = 2 * (a - 2 * b + c), r = b - a;
                if (Math.Abs(p) < 1e-12) return new[] { -r / q }.Where(t => t > 0 && t < 1);
                var root = Math.Sqrt(q * q - 4 * p * r);
                return new[] { (-q + root) / (2 * p), (-q - root) / (2 * p) }.Where(t => t > 0 && t < 1);
            }
        }
    }
}
