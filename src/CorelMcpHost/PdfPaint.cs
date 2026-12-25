using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace CorelMcp.Host
{
    /// <summary>One thing a page paints.</summary>
    internal sealed class PdfMark
    {
        /// <summary>
        /// shape, line, text or picture; pattern: all of a shape that is filled with one, what that is made of comes by itself
        /// (<see cref="IsTile"/>).
        /// </summary>
        public string What;

        /// <summary>Where, each part of it by itself, in the page's points; what a frame round it cuts off isn't there.</summary>
        public List<Box> Boxes;

        /// <summary>The same as they were drawn, whatever cuts them off.</summary>
        public List<Box> Whole;

        /// <summary>Its contours, for whoever needs to know where it really is; null for text.</summary>
        public Func<List<PdfContour>> Outline;

        /// <summary>What lies in two of its contours is out of it.</summary>
        public bool Odd;

        /// <summary>What a line is drawn along; and what a shape is that nothing is drawn round: a line may be drawn so.</summary>
        public PdfPath Path;

        /// <summary>What lets only a part of it be seen: a rectangle, and outlines of any form.</summary>
        public Box Frame;
        public PdfClip Clip;

        public PdfInk Ink;

        /// <summary>Its colour; null: it has many, or nobody can tell.</summary>
        public double[] Parts;

        /// <summary>A line's thickness, points.</summary>
        public double Width;

        /// <summary>A picture's dots an inch where it is coarsest, as large as it is printed; and what it shows.</summary>
        public double Dpi;
        public PdfPicture Photo;

        /// <summary>The gradient it is filled with.</summary>
        public PdfShade Shade;

        /// <summary>Where on the page a picture's own square lies, or a gradient's own space.</summary>
        public Turn At;

        public PdfFont Font;

        /// <summary>How large a text's letters are set, points.</summary>
        public double Size;

        /// <summary>What lies under it is printed too, and how (the overprint mode): white then may print nothing.</summary>
        public bool Over;
        public int OverMode;

        /// <summary>Something under it shows through; how much of it doesn't, 0 to 1.</summary>
        public bool Clear;
        public double Cover = 1;

        /// <summary>In what way it is laid over what lies under it.</summary>
        public PdfBlend Blend;

        /// <summary>What it is a part of; null: only of the page.</summary>
        public PdfGroup Group;

        public bool IsSeen => Cover > 0 && (Group == null || Group.IsSeen);

        /// <summary>
        /// How much of its own ink there is where it lies, 0 to 1, whatever that is: some of it where that shows through, and none is
        /// sure where it may be lighter for it, or a mask says how much of it is seen.
        /// </summary>
        public double Stays
        {
            get
            {
                bool Is(PdfBlend way) => way == PdfBlend.Normal || way == PdfBlend.Multiply || way == PdfBlend.Darken;
                var stays = Is(Blend) && (Photo == null || Photo.Mask == null && !Photo.Unsure) ? Cover : 0;
                for (var group = Group; group != null; group = group.Outer) stays *= Is(group.Blend) && group.Mask == null ? group.Cover : 0;
                return stays;
            }
        }

        /// <summary>A part of what a shape is filled with: it is somewhere in the shape, all of which is told as its place.</summary>
        public bool IsTile;

        /// <summary>A stencil printed in a pattern, whose colours come by themselves.</summary>
        public bool IsTiled;

        /// <summary>A part of a mask: it isn't seen itself.</summary>
        public bool IsMask;

        /// <summary>It is as white as the paper, and laid as white: in two ways that turns what it lies on into its opposite.</summary>
        public bool IsBare => Ink.IsBare(Parts) && Blend != PdfBlend.Difference && Blend != PdfBlend.Exclusion;

        /// <summary>It is set to print over what lies under it, and has nothing to print.</summary>
        public bool IsLost => Over && Ink.IsLost(Parts, OverMode);
    }

    /// <summary>Things that are put together by themselves and then laid over the rest as one.</summary>
    internal sealed class PdfGroup
    {
        /// <summary>Which of the page's it is, in the order they come: the same whenever that is gone through again.</summary>
        public readonly int Number;

        /// <summary>What it is a part of itself; null: only of the page.</summary>
        public readonly PdfGroup Outer;

        /// <summary>How it is laid, as with any one thing (<see cref="PdfMark"/>); and what says where how much of it is seen, or null.</summary>
        public readonly double Cover;
        public readonly PdfBlend Blend;
        public readonly PdfMask Mask;

        /// <summary>
        /// Each thing in it takes the place of those that lie under it there. And whatever the ways are in which its things are laid,
        /// they mix only with one another, as if nothing lay under all of it.
        /// </summary>
        public readonly bool Knocks, IsApart;

        /// <summary>It is laid as it is, its things one over the other, and so is all it is a part of; something of it is seen.</summary>
        public readonly bool IsPlain, IsSeen;

        public PdfGroup(int number, PdfGroup outer, double cover, PdfBlend blend, PdfMask mask, bool knocks, bool isApart)
        {
            (Number, Outer, Cover, Blend, Mask, Knocks, IsApart) = (number, outer, cover, blend, mask, knocks, isApart);
            IsPlain = cover >= 1 && blend == PdfBlend.Normal && mask == null && !knocks && (outer == null || outer.IsPlain);
            IsSeen = cover > 0 && (outer == null || outer.IsSeen);
        }
    }

    /// <summary>
    /// Goes through what the pages are drawn with and tells of everything they paint: where, in what colour, how thin, how
    /// sharp. Frames and patterns in it too. Nothing is drawn: what lies under something else is told all the same.
    /// </summary>
    internal sealed class PdfPaint
    {
        /// <summary>
        /// A drawing in a drawing in a drawing; and how many steps a page may take, of which each of those is many: a small
        /// file can draw one in the other a billion times.
        /// </summary>
        private const int Deepest = 24;
        private const long MostSteps = 20000000;
        private const int Another = 100;

        /// <summary>Drawings in the drawing are kept unpacked for the next time, up to so many bytes.</summary>
        private const long MostKept = 64L << 20;

        /// <summary>The thinnest line there is, points: a nought is as thin as the printer can.</summary>
        private const double Thinnest = 0.15;

        /// <summary>From here on, points, it matters how a line ends.</summary>
        private const double Thick = 1.5;

        private const string Lacks = "words without what they need";

        /// <summary>The words that mean nothing here: marks for other programs, how lines are dashed.</summary>
        private static readonly HashSet<string> Passed = new HashSet<string>
        {
            "BX", "DP", "EX", "MP", "d", "d0", "d1", "i", "ri"
        };

        /// <summary>What a small picture among the strokes calls its parts.</summary>
        private static readonly Dictionary<string, string> Briefly = new Dictionary<string, string>
        {
            { "BPC", "BitsPerComponent" }, { "CS", "ColorSpace" }, { "D", "Decode" }, { "DP", "DecodeParms" }, { "F", "Filter" },
            { "H", "Height" }, { "IM", "ImageMask" }, { "W", "Width" }
        };

        private readonly PdfFile _file;
        private readonly PdfInks _inks;
        private readonly PdfFonts _fonts;
        private readonly PdfPictures _pictures;
        private readonly Dictionary<object, PdfShade> _shades = new Dictionary<object, PdfShade>();
        private readonly Dictionary<object, PdfFunction> _functions = new Dictionary<object, PdfFunction>();
        private readonly Dictionary<(PdfDict, Turn), PdfMask> _masks = new Dictionary<(PdfDict, Turn), PdfMask>();
        private readonly Looking _looking;
        private readonly Dictionary<PdfStream, byte[]> _forms = new Dictionary<PdfStream, byte[]>();
        private Action<PdfMark> _each;
        private bool _isAgain;
        private long _steps, _kept;
        private int _groups;

        /// <summary>Those of the layers it is in that are switched off: nothing of it is printed while there is one.</summary>
        private readonly Stack<object> _off = new Stack<object>();

        /// <summary>The pattern's shape while its tile is looked at: that is where all of it is.</summary>
        private List<Box> _tiled;

        /// <summary>The font whose letter is looked at, one that is a drawing itself; and all of those that are open now, one in another.</summary>
        private PdfFont _letter;
        private readonly HashSet<PdfStream> _letters = new HashSet<PdfStream>();

        /// <summary>The mask whose drawing is looked at, and where on the page anything is.</summary>
        private PdfMask _mask;
        private Box _media;

        /// <summary>What a program that shows the pages stumbles over, and how often: the file is broken.</summary>
        public readonly Dictionary<string, int> Faults = new Dictionary<string, int>();

        /// <summary>The layers that are switched off.</summary>
        public readonly PdfLayers Layers;

        /// <summary>How many notes, stamps and form fields lie on the pages that are printed with them.</summary>
        public int Notes { get; private set; }

        public PdfPaint(PdfFile file, Looking looking)
        {
            _file = file;
            _looking = looking;
            _inks = new PdfInks(file, Fault);
            _fonts = new PdfFonts(file, looking);
            _pictures = new PdfPictures(file, _inks, looking);
            Layers = new PdfLayers(file, looking);
        }

        private sealed class State
        {
            public Turn At = Turn.None;
            public Box Frame;
            public PdfClip Clip;
            public PdfInk Fill = PdfInk.Gray, Line = PdfInk.Gray;
            public double[] FillParts = { 0 }, LineParts = { 0 };
            public (PdfStream what, Turn at) FillTile, LineTile;

            /// <summary>The gradient at hand, and where its own space lies on the page.</summary>
            public (PdfShade shade, Turn at) FillShade, LineShade;
            public PdfPen Pen = new PdfPen { Width = 1, Limit = 10 };
            public bool FillOver, LineOver;
            public int OverMode;

            /// <summary>How much of it covers: shapes and pictures, and lines.</summary>
            public double FillCover = 1, LineCover = 1;

            /// <summary>In what way it is laid over what lies under it; and what says where how much of it is seen, or null.</summary>
            public PdfBlend Blend;
            public PdfMask Mask;

            public PdfGroup Group;

            public PdfFont Font;
            public double Size, Wide = 1, Letter, Word, Lead, Rise;
            public int Mode;

            public State Copy()
            {
                return (State)MemberwiseClone();
            }

            /// <summary>The same for what is a part of that: how all of that is laid is no matter of each part.</summary>
            public State In(PdfGroup group)
            {
                var state = Copy();
                state.Group = group;
                (state.FillCover, state.LineCover, state.Blend, state.Mask) = (1, 1, PdfBlend.Normal, null);
                return state;
            }

            /// <summary>From here on only what lies in that is seen.</summary>
            public void Narrow(PdfPath path, bool odd)
            {
                Frame = Cut(path.Whole, Frame) ?? Nowhere;
                if (!path.IsBox) Clip = new PdfClip(Clip, path, odd);
            }
        }

        /// <summary>One page, each thing it paints told as it comes; again: what is broken in it was told before.</summary>
        public void Page(PdfPage page, Action<PdfMark> each, bool isAgain = false)
        {
            _each = each;
            _isAgain = isAgain;
            _media = page.Media;
            _steps = 0;
            _groups = 0;
            _off.Clear();
            _masks.Clear();
            if (!isAgain) _pictures.Turn();
            if (page.Dict["Contents"] != null)
                using (var parts = Parts(page).GetEnumerator())
                    Draw(new PdfReader(() => parts.MoveNext() ? parts.Current : null, _looking), page.Resources,
                        new State { At = page.Turn, Frame = page.Media }, 0);
            foreach (var note in (_file.Get(page.Dict, "Annots") as List<object> ?? new List<object>()).Select(_file.Get).OfType<PdfDict>())
                Note(page, note);
        }

        /// <summary>What a page is drawn with is often in parts, each unpacked as its turn comes.</summary>
        private IEnumerable<byte[]> Parts(PdfPage page)
        {
            var contents = _file.Get(page.Dict, "Contents");
            foreach (var part in contents is List<object> parts ? parts.Select(_file.Get) : new[] { contents })
                if (part is PdfStream stream && _file.Read(stream) is byte[] data) yield return data;
                else Fault("a drawing that isn't in the file");
        }

        /// <summary>A note, a stamp, a field to fill in: one that is printed is a drawing, laid in its place on the page.</summary>
        private void Note(PdfPage page, PdfDict note)
        {
            const int hidden = 2, printed = 4;
            if (((int)_file.Number(note, "F", 0) & (hidden | printed)) != printed || _file.Name(note, "Subtype") == "Popup" ||
                IsOff(note["OC"])) return;
            var look = _file.Get(_file.Part(note, "AP"), "N");
            if (look is PdfDict states) look = _file.Get(states, _file.Name(note, "AS") ?? "");
            double[] place = _file.Numbers(note["Rect"], 4), own = _file.Numbers((look as PdfStream)?.Dict["BBox"], 4);
            if (!(look is PdfStream drawing) || place == null || own == null) return;
            var from = Turn.Of(_file.Numbers(drawing.Dict["Matrix"], 6)).On(Room(own));
            var to = Room(place);
            if (from.Width <= 0 || from.Height <= 0) return;
            if (!_isAgain) Notes++;
            double wide = to.Width / from.Width, high = to.Height / from.Height;
            var at = new Turn { A = wide, D = high, E = to.X0 - from.X0 * wide, F = to.Y0 - from.Y0 * high };
            Inner(drawing, new State { At = at.Then(page.Turn), Frame = page.Media }, page.Resources, 0);
        }

        private void Draw(PdfReader reader, PdfDict resources, State state, int depth)
        {
            var args = new List<object>();
            var kept = new Stack<State>();
            var layers = new Stack<bool>();
            var letters = new List<Box>();
            var path = new PdfPath(_looking);
            bool framed = false, odd = false;
            Turn text = Turn.None, line = Turn.None, begun = state.At;

            double[] Last(int count)
            {
                var numbers = args.OfType<double>().ToArray();
                return numbers.Length < count ? null : numbers.Skip(numbers.Length - count).ToArray();
            }
            double[] Numbers(int count)
            {
                var numbers = Last(count);
                if (numbers == null) Fault(Lacks);
                return numbers;
            }
            string Named() => args.Count == 0 ? null : (args[args.Count - 1] as PdfName)?.Text;
            object Resource(string kind, string what, string name)
            {
                var found = name == null ? null : _file.Get(_file.Part(resources, kind), name);
                if (kind == "XObject" ? found is PdfStream : PdfFile.Dict(found) != null) return found;
                Fault("a " + what + " that isn't in the file");
                return null;
            }

            void Colour(bool fill, PdfInk ink, double[] mix, (PdfStream, Turn) tile = default, (PdfShade, Turn) shade = default)
            {
                if (fill) (state.Fill, state.FillParts, state.FillTile, state.FillShade) = (ink, mix, tile, shade);
                else (state.Line, state.LineParts, state.LineTile, state.LineShade) = (ink, mix, tile, shade);
            }

            void Mixed(bool fill)
            {
                var ink = fill ? state.Fill : state.Line;
                var mix = Numbers(Math.Max(1, ink.Parts));
                if (mix != null) Colour(fill, ink, mix);
            }

            void Pattern(bool fill)
            {
                // Wherever it is used, it lies on what is drawn here as that lay when it began.
                var pattern = Resource("Pattern", "pattern", Named());
                var ink = fill ? state.Fill : state.Line;
                if (pattern is PdfStream tile)
                {
                    Colour(fill, ink, Last(Math.Max(1, ink.Parts)), (tile, begun));
                    return;
                }
                var shade = Shade(_file.Get(pattern as PdfDict, "Shading"), resources);
                Colour(fill, shade?.Ink ?? PdfInk.Unknown, null, default,
                    (shade, Turn.Of(_file.Numbers((pattern as PdfDict)?["Matrix"], 6)).Then(begun)));
            }

            void Paint(bool fill, bool stroke, bool apart = false)
            {
                path.End();
                var drawn = path; // it is looked at later, if at all
                var (group, blend, mask) = (state.Group, state.Blend, state.Mask);
                // Where a line is seen through, what its shape is filled with isn't under it.
                if (fill && stroke && (state.LineCover < 1 || blend != PdfBlend.Normal || mask != null))
                    (state.Group, state.Blend, state.Mask) = (AsOne(state, 1, true), PdfBlend.Normal, null);
                if (fill) Mark("shape", drawn.Boxes, state, true, depth, resources, drawn.Contours, apart, path: stroke ? null : drawn);
                if (stroke)
                {
                    var width = state.Pen.Width * state.At.Scale;
                    var pen = state.Pen;
                    pen.Width = Math.Max(width, Thinnest);
                    var boxes = width < Thick ? drawn.Boxes.Select(box => Grown(box, width / 2)).ToList() : new List<Box>();
                    var strips = width < Thick ? null : drawn.Strips(pen, boxes);
                    Mark("line", boxes, state, false, depth, resources, () => strips ?? (strips = drawn.Strips(pen)), false, width, path: drawn);
                }
                (state.Group, state.Blend, state.Mask) = (group, blend, mask);
                Leave();
            }

            void Leave()
            {
                path.End();
                if (framed) state.Narrow(path, odd);
                framed = false;
                path = new PdfPath(_looking);
            }

            void Say(byte[] said)
            {
                Step(1 + said.Length / 8);
                var font = state.Font;
                if (font == null)
                {
                    Fault("text without a font");
                    return;
                }
                double along = 0, from = double.MaxValue, to = double.MinValue; // the spaces round what is printed don't count
                var drawn = new List<(PdfStream letter, double at)>();
                for (var i = 0; i < said.Length; i++)
                {
                    int code = said[i];
                    if (font.Wide && i + 1 < said.Length) code = code << 8 | said[++i];
                    var ahead = along + (font.Widths.TryGetValue(code, out var width) ? width : font.Usual) / 1000 * state.Size;
                    if (font.Drawn?.Invoke(code) is PdfStream letter)
                    {
                        if (!_letters.Contains(letter)) drawn.Add((letter, along * state.Wide)); // one in its own drawing isn't shown
                    }
                    else if (!font.IsBlank(code)) (from, to) = (Math.Min(from, Math.Min(along, ahead)), Math.Max(to, Math.Max(along, ahead)));
                    along = ahead + state.Letter;
                    if (code == 32 && !font.Wide) along += state.Word;
                }
                along *= state.Wide;
                var printed = to >= from;
                (from, to) = printed ? (from * state.Wide, to * state.Wide) : (0, along);
                var on = text.Then(state.At);
                // Filled, drawn round, both, neither; from 4 on it is also a frame for what comes after it.
                var mode = state.Mode & 3;
                if (printed || drawn.Count > 0)
                {
                    var room = new List<Box>
                    {
                        on.On(new Box
                        {
                            X0 = Math.Min(from, to), X1 = Math.Max(from, to),
                            Y0 = state.Rise + font.Down / 1000 * state.Size, Y1 = state.Rise + font.Up / 1000 * state.Size
                        })
                    };
                    var size = Math.Abs(state.Size) * on.Scale;
                    if (printed && (mode == 0 || mode == 2)) Mark("text", room, state, true, depth, resources, null, font: font, size: size);
                    if (printed && (mode == 1 || mode == 2)) Mark("text", room, state, false, depth, resources, null, font: font, size: size);
                    if (state.Mode > 3) letters.AddRange(room);
                }
                if (mode != 3)
                    foreach (var (letter, at) in drawn)
                        Letter(letter, state, new Turn { A = state.Size * state.Wide, D = state.Size, E = at, F = state.Rise }.Then(on), resources, depth);
                text = new Turn { A = 1, D = 1, E = along }.Then(text);
            }

            void NextLine(double x, double y) => text = line = new Turn { A = 1, D = 1, E = x, F = y }.Then(line);

            while (true)
            {
                var one = reader.Next();
                if (one == PdfReader.End) break;
                if (!(one is PdfWord word))
                {
                    _looking.GoOn();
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
                        if ((n = Numbers(1)) != null) state.Pen.Width = Math.Abs(n[0]);
                        break;
                    case "J":
                        if ((n = Numbers(1)) != null) state.Pen.Cap = (int)n[0];
                        break;
                    case "j":
                        if ((n = Numbers(1)) != null) state.Pen.Join = (int)n[0];
                        break;
                    case "M":
                        if ((n = Numbers(1)) != null) state.Pen.Limit = n[0];
                        break;
                    case "gs":
                        if (Resource("ExtGState", "setting", Named()) is PdfDict how) Setting(state, how, resources, depth);
                        break;

                    // on which layer
                    case "BDC":
                    case "BMC":
                        var layer = args.Count > 1 && args[0] is PdfName kind && kind.Text == "OC" ? args[1] : null;
                        if (layer is PdfName called) layer = _file.Get(_file.Part(resources, "Properties"), called.Text);
                        layers.Push(Layers.Hides(layer));
                        if (layers.Peek()) _off.Push(layer);
                        break;
                    case "EMC":
                        if (layers.Count > 0 && layers.Pop()) _off.Pop();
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
                        if ((n = Numbers(4)) != null) path.Add(state.At.Corners(new Box { X0 = n[0], Y0 = n[1], X1 = n[0] + n[2], Y1 = n[1] + n[3] }));
                        break;
                    case "W":
                    case "W*":
                        framed = true;
                        odd = word.Text == "W*";
                        break;
                    case "n":
                        Leave();
                        break;
                    case "s":
                        path.Close();
                        goto case "S";
                    case "S":
                        Paint(false, true);
                        break;
                    case "f":
                    case "F":
                    case "f*":
                        Paint(true, false, word.Text == "f*");
                        break;
                    case "b":
                    case "b*":
                        path.Close();
                        goto case "B";
                    case "B":
                    case "B*":
                        Paint(true, true, word.Text.Length > 1);
                        break;

                    // in what colour
                    case "g":
                    case "G":
                        if ((n = Numbers(1)) != null) Colour(word.Text == "g", _inks.Here(PdfInk.Gray, resources), n);
                        break;
                    case "rg":
                    case "RG":
                        if ((n = Numbers(3)) != null) Colour(word.Text == "rg", _inks.Here(PdfInk.Rgb, resources), n);
                        break;
                    case "k":
                    case "K":
                        if ((n = Numbers(4)) != null) Colour(word.Text == "k", _inks.Here(PdfInk.Cmyk, resources), n);
                        break;
                    case "cs":
                    case "CS":
                        var ink = _inks.Of(args.LastOrDefault(), resources);
                        Colour(word.Text == "cs", ink, ink.First);
                        break;
                    case "sc":
                    case "SC":
                    case "scn":
                    case "SCN":
                        if (Named() != null) Pattern(word.Text[0] == 's');
                        else Mixed(word.Text[0] == 's');
                        break;

                    // pictures, and drawings in the drawing
                    case "sh":
                        if (Shade(Resource("Shading", "shade", Named()), resources) is PdfShade shade && !IsHidden())
                        {
                            var all = state.Frame;
                            Emit(new PdfMark
                            {
                                What = "shape", Ink = shade.Ink, Shade = shade, At = state.At,
                                Outline = () => new List<PdfContour> { new PdfContour(Turn.None.Corners(all)) }
                            }, new List<Box> { all }, state, true);
                        }
                        break;
                    case "Do":
                        if (!(Resource("XObject", "picture", Named()) is PdfStream inner) || IsHidden() || IsOff(inner.Dict["OC"])) break;
                        if (_file.Name(inner.Dict, "Subtype") == "Image") Picture(inner, state, resources, depth);
                        else Inner(inner, state, resources, depth);
                        break;
                    case "BI":
                        Picture(Inline(reader, resources), state, resources, depth);
                        break;

                    // text
                    case "BT":
                        text = line = Turn.None;
                        break;
                    case "ET":
                        if (letters.Count == 0) break;
                        foreach (var room in letters) path.Add(Turn.None.Corners(room));
                        (framed, odd) = (true, false);
                        letters.Clear();
                        Leave();
                        break;
                    case "Tf":
                        if ((n = Numbers(1)) == null) break;
                        state.Size = n[0];
                        state.Font = _fonts.Of(PdfFile.Dict(Resource("Font", "font", args.OfType<PdfName>().LastOrDefault()?.Text)));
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
                        else Fault(Lacks);
                        break;
                    case "TJ":
                        if (!(args.LastOrDefault() is List<object> pieces)) Fault(Lacks);
                        else foreach (var part in pieces)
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
            foreach (var _ in layers.Where(hides => hides)) _off.Pop(); // a layer that is never left ends with the drawing
            if (reader.Odd) Fault("a list or a text that isn't whole");
        }

        /// <summary>Whether what comes now lies on a layer that is switched off.</summary>
        private bool IsHidden()
        {
            if (_off.Count == 0) return false;
            Layers.Hid(_off.Peek());
            return true;
        }

        /// <summary>The same of a thing that says itself which layer it is on.</summary>
        private bool IsOff(object layer)
        {
            if (!Layers.Hides(layer)) return false;
            Layers.Hid(layer);
            return true;
        }

        private void Fault(string what)
        {
            if (_isAgain) return;
            Faults.TryGetValue(what, out var count);
            Faults[what] = count + 1;
        }

        // ------------------------------------------------------------ what is painted

        private void Mark(string what, List<Box> boxes, State state, bool fill, int depth, PdfDict resources, Func<List<PdfContour>> outline,
            bool odd = false, double width = 0, PdfFont font = null, PdfPath path = null, double size = 0)
        {
            if (IsHidden()) return;
            var tile = fill ? state.FillTile : state.LineTile;
            var (shade, at) = fill ? state.FillShade : state.LineShade;
            PdfMark In(PdfInk ink, double[] parts) => new PdfMark
            {
                What = tile.what == null ? what : "pattern", Ink = ink, Parts = parts, Width = width, Font = font, Size = size, Outline = outline,
                Odd = odd, Path = path
            };
            if (shade?.Under != null)
            {
                // What it leaves bare has a colour, and both are laid as one.
                state = state.In(AsOne(state, fill ? state.FillCover : state.LineCover));
                Emit(In(shade.Ink, shade.Under), boxes, state, fill);
            }
            var mark = In(fill ? state.Fill : state.Line, fill ? state.FillParts : state.LineParts);
            (mark.Shade, mark.At) = (shade, at);
            if (tile.what == null || _tiled != null)
            {
                Emit(mark, boxes, state, fill);
                return;
            }
            Tiles(tile, mark, boxes, state, fill, resources, depth);
        }

        /// <summary>A thing filled with a pattern: the pattern's own colours, pictures and lines, wherever the thing is.</summary>
        private void Tiles((PdfStream what, Turn at) tile, PdfMark mark, List<Box> boxes, State state, bool fill, PdfDict resources, int depth)
        {
            var with = new State { At = tile.at, Frame = Everywhere, Group = AsOne(state, fill ? state.FillCover : state.LineCover) };
            if (_file.Number(tile.what.Dict, "PaintType", 1) == 2) // it has no colours of its own: the one it was given
                (with.Fill, with.Line, with.FillParts, with.LineParts) = (mark.Ink, mark.Ink, mark.Parts, mark.Parts);
            mark.Parts = null;
            Emit(mark, boxes, state, fill);
            _tiled = mark.Boxes;
            if (_tiled.Count > 0) Inner(tile.what, with, resources, depth);
            _tiled = null;
        }

        private void Emit(PdfMark mark, List<Box> boxes, State state, bool fill)
        {
            void Within(Box frame) => mark.Boxes = boxes.Select(box => Cut(box, frame)).Where(box => box != null).Select(box => box.Value).ToList();
            mark.IsTile = _tiled != null;
            mark.Whole = boxes;
            if (_letter != null)
            {
                // What a letter is drawn with is text, which nobody expects to go on into the bleed.
                (mark.Font, mark.Outline) = (mark.Font ?? _letter, null);
                if (mark.What == "shape" || mark.What == "picture" && mark.Photo.Ink == null) mark.What = "text";
            }
            if (mark.IsTile) mark.Boxes = _tiled;
            else Within(state.Frame);
            if (mark.Boxes.Count > 0 && !mark.IsTile && mark.Shade != null)
            {
                // Where a gradient ends by itself there is nothing of what it fills.
                state = state.Copy();
                foreach (var (path, odd) in mark.Shade.Rooms(mark.At, state.Frame)) state.Narrow(path, odd);
                Within(state.Frame);
            }
            if (mark.Boxes.Count == 0) return;
            if (state.Mask != null) state = state.In(AsOne(state, fill ? state.FillCover : state.LineCover)); // a mask is put on what is whole
            (mark.Ink, mark.Parts) = mark.Ink.Plain(mark.Parts);
            (mark.Frame, mark.Clip) = (state.Frame, state.Clip);
            (mark.Over, mark.OverMode) = (fill ? state.FillOver : state.LineOver, state.OverMode);
            (mark.Cover, mark.Group) = (fill ? state.FillCover : state.LineCover, state.Group);
            mark.Blend = state.Blend;
            mark.Clear |= mark.Cover < 1 || mark.Blend != PdfBlend.Normal || mark.Group != null && !mark.Group.IsPlain;
            mark.IsMask = _mask != null;
            if (mark.IsMask && !mark.IsTile && mark.Outline != null) _looking.Put(_mask.Marks, mark, 400);
            _each(mark);
        }

        /// <summary>All that comes now, put together and then laid as one thing would be.</summary>
        private PdfGroup AsOne(State state, double cover, bool knocks = false, bool isApart = true)
        {
            if (state.Mask != null) Open(state.Mask);
            return new PdfGroup(++_groups, state.Group, cover, state.Blend, state.Mask, knocks, isApart);
        }

        /// <summary>Goes through what a mask is drawn with, once.</summary>
        private void Open(PdfMask mask)
        {
            if (mask.Marks != null) return;
            mask.Marks = new List<PdfMark>();
            var before = (_mask, _tiled);
            (_mask, _tiled) = (mask, null);
            Inner(mask.Drawing, new State { At = mask.At, Frame = _media }, mask.Resources, mask.Depth);
            (_mask, _tiled) = before;
        }

        /// <summary>A mask by what the file has of it, as it lies where it is set; null: none.</summary>
        private PdfMask Mask(object said, State state, PdfDict resources, int depth)
        {
            if (!(_file.Get(said) is PdfDict dict)) return null; // a word that says so
            if (_masks.TryGetValue((dict, state.At), out var mask)) return mask;
            if (!(_file.Get(dict, "G") is PdfStream drawing))
            {
                Fault("a mask that isn't in the file");
                return null;
            }
            mask = new PdfMask
            {
                Drawing = drawing, At = state.At, Resources = resources, Depth = depth + 1, Number = _masks.Count + 1, IsLight = _file.Name(dict, "S") != "Alpha"
            };
            if (mask.IsLight)
            {
                var space = _file.Part(drawing.Dict, "Group")?["CS"];
                var ink = space == null ? PdfInk.Gray : _inks.Of(space, resources);
                mask.Ground = ink.Parts == 0 && dict["BC"] == null ? PdfLook.Of(PdfInk.Gray, new double[1])
                    : PdfLook.Of(ink, dict["BC"] == null ? ink.First : _file.Numbers(dict["BC"], ink.Parts));
            }
            if (dict["TR"] != null && !(_file.Get(dict, "TR") is PdfName))
            {
                mask.Turned = PdfFunction.Of(_file, dict["TR"], 1, _functions);
                mask.IsLost = mask.Turned == null;
            }
            return _masks[(dict, state.At)] = mask;
        }

        private void Picture(PdfStream picture, State state, PdfDict resources, int depth)
        {
            var at = state.At;
            var all = new Box { X1 = 1, Y1 = 1 };
            if (_tiled == null && Cut(at.On(all), state.Frame) == null || IsHidden()) return;
            var photo = _pictures.Of(picture, resources);
            if (photo.Wide < 1 || photo.High < 1) return;
            if (photo.Mask != null || photo.Unsure)
            {
                state = state.Copy();
                state.Mask = null; // one of its own stands for any other
            }
            double wide = new Spot(0, 0).To(new Spot(at.A, at.B)) / 72, high = new Spot(0, 0).To(new Spot(at.C, at.D)) / 72;
            var tile = photo.Ink == null ? state.FillTile : default;
            var mark = new PdfMark
            {
                What = "picture", Ink = photo.Ink ?? state.Fill, Parts = photo.Ink == null ? state.FillParts : null, IsTiled = tile.what != null,
                // One dot of a single colour spread over a field is no coarse picture, nor is a row of them that makes a gradient.
                Dpi = photo.Wide == 1 || photo.High == 1 || photo.Wide * photo.High <= 4 || wide <= 0 || high <= 0 ? 0
                    : Math.Min(photo.Wide / wide, photo.High / high),
                Clear = _file.Get(picture.Dict, "SMask") is PdfStream,
                Photo = photo, At = at, Outline = () => new List<PdfContour> { new PdfContour(at.Corners(all)) }
            };
            var boxes = new List<Box> { at.On(all) };
            if (mark.IsTiled && _tiled == null) Tiles(tile, mark, boxes, state, true, resources, depth);
            else
            {
                if (mark.IsTiled) mark.Parts = null;
                Emit(mark, boxes, state, true);
            }
        }

        /// <summary>A letter that is a drawing with colours of its own, where the text has it.</summary>
        private void Letter(PdfStream letter, State state, Turn at, PdfDict resources, int depth)
        {
            if (depth >= Deepest) throw new InvalidDataException("it is nested too deep");
            if (IsHidden()) return;
            var (before, font) = (_letter, state.Font);
            var inner = state.Copy();
            inner.At = font.Own.Then(at);
            _letter = font;
            _letters.Add(letter);
            Step(Another / 10);
            if (Kept(letter) is byte[] data) Draw(new PdfReader(data, _looking), font.Resources ?? resources, inner, depth + 1);
            _letters.Remove(letter);
            _letter = before;
        }

        /// <summary>What a drawing in the drawing is drawn with, unpacked.</summary>
        private byte[] Kept(PdfStream drawing)
        {
            if (_forms.TryGetValue(drawing, out var data)) return data;
            data = _file.Read(drawing);
            if (data != null && (_kept += data.Length) <= MostKept) _forms[drawing] = data;
            return data;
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
                var room = new PdfPath(_looking);
                room.Add(inner.At.Corners(Room(frame)));
                if (Cut(room.Whole, state.Frame) == null) return;
                inner.Narrow(room, false);
            }
            var how = _file.Part(drawing.Dict, "Group");
            if (_file.Name(how, "S") == "Transparency")
            {
                bool Is(string what) => _file.Get(how, what) is bool said && said;
                var group = AsOne(state, state.FillCover, Is("K"), Is("I"));
                // One that is laid as it is, and mixes with what lies under it, is no more than its parts.
                var isMore = group.IsApart || group.Knocks || group.Cover < 1 || group.Blend != PdfBlend.Normal || group.Mask != null;
                inner = inner.In(isMore ? group : state.Group);
            }
            Step(Another);
            if (Kept(drawing) is byte[] data) Draw(new PdfReader(data, _looking), _file.Part(drawing.Dict, "Resources") ?? resources, inner, depth + 1);
        }

        /// <summary>A gradient by what the file has of it, looked through once; null: it isn't there.</summary>
        private PdfShade Shade(object said, PdfDict resources)
        {
            var dict = PdfFile.Dict(said);
            if (dict == null) return null;
            if (!_shades.TryGetValue(dict, out var shade))
                _shades[dict] = shade = new PdfShade(_file, said, _inks.Of(dict["ColorSpace"], resources), _functions, _looking);
            return shade;
        }

        private void Step(int steps)
        {
            _looking.GoOn();
            if ((_steps += steps) > MostSteps) throw new InvalidDataException("there is more in it than can be looked at");
        }

        /// <summary>A small picture written among the strokes, the words for its parts written out; the reader is left after it.</summary>
        private PdfStream Inline(PdfReader reader, PdfDict resources)
        {
            var items = new List<object>();
            for (var one = reader.Next(); one != PdfReader.End && !PdfReader.Says(one, "ID"); one = reader.Next()) items.Add(one);
            var said = new PdfDict(items);
            var dict = new PdfDict(said.Keys.OrderBy(Briefly.ContainsKey) // a part that is said both ways is as its brief word has it
                .SelectMany(key => new[] { new PdfName(Briefly.TryGetValue(key, out var whole) ? whole : key), said[key] }).ToList());
            var data = reader.Data;
            var picture = new PdfStream { Dict = dict, Data = data, At = Math.Min(data.Length, reader.At + 1) };
            // Its dots can spell its end (EI) too. When they are written as they are it is known how many there are, and one
            // written in letters has an end of its own; after the true end come words.
            var from = picture.At;
            var packed = _file.Filters(dict).FirstOrDefault().name;
            if (packed == "AHx" || packed == "ASCIIHexDecode" || packed == "A85" || packed == "ASCII85Decode")
                while (from < data.Length && data[from] != '>') from++;
            else if (packed == null)
            {
                var ink = _inks.Of(dict["ColorSpace"], resources);
                var bits = _file.Get(dict, "ImageMask") is bool only && only ? 1
                    : _file.Number(dict, "BitsPerComponent", 8) * (ink.Table != null ? 1 : ink.Parts);
                from = (int)Math.Min(data.Length, from + _file.Number(dict, "Height", 0) * Math.Ceiling(_file.Number(dict, "Width", 0) * bits / 8));
            }
            var end = End(data, from);
            if (end < 0) end = End(data, picture.At); // it has fewer than it says
            if (end < 0) Fault("a small picture without an end");
            picture.Length = (end < 0 ? data.Length : end) - picture.At;
            reader.At = end < 0 ? data.Length : end + 2;
            return picture;
        }

        /// <summary>Where the next word is that says a small picture is over; -1: nowhere.</summary>
        private static int End(byte[] data, int from)
        {
            for (var at = from; at + 1 < data.Length; at++)
            {
                if (data[at] != 'E' || data[at + 1] != 'I' || at + 2 < data.Length && !PdfReader.IsSpace(data[at + 2])) continue;
                var words = true;
                for (var i = at + 3; i < Math.Min(at + 15, data.Length) && words; i++)
                    words = data[i] <= 126 && (data[i] >= 32 || PdfReader.IsSpace(data[i]));
                if (words) return at;
            }
            return -1;
        }

        private void Setting(State state, PdfDict how, PdfDict resources, int depth)
        {
            state.Pen.Width = _file.Number(how, "LW", state.Pen.Width);
            state.Pen.Cap = (int)_file.Number(how, "LC", state.Pen.Cap);
            state.Pen.Join = (int)_file.Number(how, "LJ", state.Pen.Join);
            state.Pen.Limit = _file.Number(how, "ML", state.Pen.Limit);
            if (_file.Get(how, "OP") is bool line) state.LineOver = state.FillOver = line;
            if (_file.Get(how, "op") is bool fill) state.FillOver = fill;
            state.OverMode = (int)_file.Number(how, "OPM", state.OverMode);
            state.FillCover = _file.Number(how, "ca", state.FillCover);
            state.LineCover = _file.Number(how, "CA", state.LineCover);
            if (how["SMask"] != null) state.Mask = Mask(how["SMask"], state, resources, depth);
            if (_file.Get(how, "Font") is List<object> font && font.Count > 1)
            {
                state.Font = _fonts.Of(PdfFile.Dict(_file.Get(font[0])));
                state.Size = _file.Get(font[1]) as double? ?? state.Size;
            }
            var way = _file.Get(how, "BM");
            if (way == null) return;
            // Of several the first that is known; and one that isn't is as if there were none.
            state.Blend = (way is List<object> several ? several.Select(_file.Get) : new[] { way })
                .Select(one => PdfBlends.Of((one as PdfName)?.Text)).FirstOrDefault(one => one != null) ?? PdfBlend.Normal;
        }

        // ------------------------------------------------------------ where

        private static readonly Box Everywhere = new Box { X0 = -1e9, Y0 = -1e9, X1 = 1e9, Y1 = 1e9 };
        private static readonly Box Nowhere = new Box { X0 = 1, Y0 = 1, X1 = -1, Y1 = -1 };

        /// <summary>A rectangle as a file has it: any two corners that lie across.</summary>
        private static Box Room(double[] n)
        {
            return Turn.None.On(new Box { X0 = n[0], Y0 = n[1], X1 = n[2], Y1 = n[3] });
        }

        private static Box Grown(Box box, double by)
        {
            return new Box { X0 = box.X0 - by, Y0 = box.Y0 - by, X1 = box.X1 + by, Y1 = box.Y1 + by };
        }

        /// <summary>What of a box is in the frame; null: nothing.</summary>
        public static Box? Cut(Box box, Box frame)
        {
            var cut = new Box
            {
                X0 = Math.Max(box.X0, frame.X0), Y0 = Math.Max(box.Y0, frame.Y0),
                X1 = Math.Min(box.X1, frame.X1), Y1 = Math.Min(box.Y1, frame.Y1)
            };
            return cut.X0 <= cut.X1 && cut.Y0 <= cut.Y1 ? cut : (Box?)null;
        }
    }
}
