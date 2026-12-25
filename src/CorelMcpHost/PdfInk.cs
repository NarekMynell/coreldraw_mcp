using System;
using System.Collections.Generic;
using System.Linq;

namespace CorelMcp.Host
{
    /// <summary>What a colour is made of: a printer's four inks, a screen's three lights, or an ink with its own name.</summary>
    internal sealed class PdfInk
    {
        private static readonly string[] Four = { "Cyan", "Magenta", "Yellow", "Black" };

        public static readonly PdfInk Gray = new PdfInk("gray", 1), Rgb = new PdfInk("rgb", 3), Cmyk = new PdfInk("cmyk", 4, Four);
        public static readonly PdfInk Lab = new PdfInk("lab", 3), Unknown = new PdfInk("unknown", 0);

        /// <summary>The same where the file says itself how they look, by a profile as a rule: the others look as each press makes them.</summary>
        public static readonly PdfInk OwnGray = new PdfInk("gray", 1), OwnRgb = new PdfInk("rgb", 3), OwnCmyk = new PdfInk("cmyk", 4, Four);

        /// <summary>The colour of marks for the press, every ink there is, full; and one that prints nothing at all.</summary>
        public const string Every = "All", None = "None";

        /// <summary>The books of colours printers mix their inks by.</summary>
        private static readonly string[] Books = { "PANTONE", "PMS", "HKS", "TOYO", "DIC", "FOCOLTONE", "TRUMATCH", "RAL" };

        /// <summary>One of these is in the names of inks that say where something is cut (CutContour, Dieline), in whatever language they are.</summary>
        private static readonly string[] Cutting =
        {
            "cut", "contour", "kontur", "die", "stanz", "schneid", "knife", "trim", "plot", "контур", "рез", "выруб", "կտր"
        };

        /// <summary>So little of an ink, or of light, is none.</summary>
        private const double Hair = 0.004;

        public readonly string Kind;

        /// <summary>How many numbers a colour is written with; 0: one, a place in <see cref="Table"/>, or nobody knows.</summary>
        public readonly int Parts;

        /// <summary>The inks with names of their own in it (a Pantone, CutContour).</summary>
        public readonly string[] Named;

        /// <summary>One of them is called as a colour in such a book is (PANTONE 286 C): it is for the press, whatever is drawn in it.</summary>
        public readonly bool IsBook;

        /// <summary>One of them is called as what a plotter or a die cuts along is: thin lines in it are never for the press.</summary>
        public readonly bool IsCut;

        /// <summary>Whose names its numbers go by, of the four inks too; and which of its numbers each of the four is, or -1.</summary>
        private readonly string[] _names;
        private readonly int[] _press;
        private string _called;

        /// <summary>The colours that numbers stand for, one after another, a byte for each part, and what these are written in.</summary>
        public byte[] Table;
        public PdfInk Of;

        public PdfInk(string kind, int parts, params string[] names)
        {
            Kind = kind;
            Parts = parts;
            _names = names;
            _press = Four.Select(one => Array.IndexOf(names, one)).ToArray();
            Named = names.Where(one => !Four.Contains(one) && one != None).ToArray();
            IsBook = Named.Any(IsOfBook);
            IsCut = !IsBook && Named.Any(one => Cutting.Any(word => one.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0));
        }

        private static bool IsOfBook(string name)
        {
            return Books.Any(book => name.StartsWith(book, StringComparison.OrdinalIgnoreCase) && (name.Length == book.Length || !char.IsLetter(name[book.Length])));
        }

        /// <summary>Whether an ink makes another colour of what is printed over it: not one that is there for that, as white or silver is on a film.</summary>
        public static bool IsColour(string name)
        {
            return Four.Contains(name) || IsOfBook(name);
        }

        /// <summary>Inks called by their names.</summary>
        public static PdfInk By(string[] names)
        {
            return new PdfInk(names.All(one => Four.Contains(one) || one == None) ? "cmyk" : "spot", names.Length, names);
        }

        /// <summary>One whose colours stand in a table.</summary>
        public PdfInk With(byte[] table)
        {
            return new PdfInk(Kind, 0, _names) { Table = table, Of = this };
        }

        /// <summary>The colour a page begins with in it: black, or inks called by their names full.</summary>
        public double[] First => IsFour ? new double[] { 0, 0, 0, 1 } :
            Table != null ? new double[1] : Enumerable.Repeat(IsInks ? 1.0 : 0, Parts).ToArray();

        /// <summary>Whether it is written as the four inks, not by their names.</summary>
        private bool IsFour => this == Cmyk || this == OwnCmyk;

        /// <summary>Whether it is written in inks: the more, the darker.</summary>
        public bool IsInks => Kind == "cmyk" || Kind == "spot";

        /// <summary>A colour by itself: one that is a place in a table is what stands there.</summary>
        public (PdfInk ink, double[] parts) Plain(double[] parts)
        {
            if (Table == null) return (this, parts);
            if (parts == null || parts.Length == 0) return (Of, null);
            var from = (int)Math.Max(0, Math.Min(Table.Length, parts[0])) * Of.Parts;
            return (Of, Of.Parts == 0 || from + Of.Parts > Table.Length ? null
                : Table.Skip(from).Take(Of.Parts).Select((one, i) => Kind != "lab" ? one / 255.0 : i == 0 ? one / 2.55 : one - 128.0).ToArray());
        }

        /// <summary>Whether nothing is printed in that colour: the paper stays bare.</summary>
        public bool IsBare(double[] parts)
        {
            if (parts == null || parts.Length < Parts || Parts == 0) return false;
            return Kind == "gray" || Kind == "rgb" ? parts.All(one => one >= 1 - Hair) :
                Kind == "lab" ? parts[0] >= 100 - Hair : parts.Where((one, i) => _names[i] != None).All(one => one <= Hair);
        }

        /// <summary>Whether it is black alone, or a grey of that, whatever it is written in.</summary>
        public bool IsBlack(double[] parts)
        {
            return Kind == "gray" || Kind == "cmyk" && parts != null && parts.Length >= Parts &&
                   parts.Where((one, i) => i < _names.Length && _names[i] != "Black" && _names[i] != None).All(one => one <= Hair);
        }

        /// <summary>
        /// Whether a colour printed over another, where nothing is taken out under it, changes nothing: no ink of its own, and
        /// what is there stays. The four inks stay only when the page asks for it (overprint mode 1); any other white takes
        /// them out.
        /// </summary>
        public bool IsLost(double[] parts, int mode)
        {
            return IsInks && IsBare(parts) && (IsFour ? mode == 1 : Kind == "spot" || Parts < 4);
        }

        /// <summary>
        /// The inks a colour speaks of, each with how much of it there is (no number: nobody can tell). One it has none of is taken out
        /// where it is printed over that; those it leaves as they are (<see cref="IsLost"/>) aren't told. What isn't written in inks is
        /// made of the four.
        /// </summary>
        public IEnumerable<(string ink, double much)> Speaks(double[] parts, bool isOver, int mode)
        {
            if (Kind == "gray") return Four.Select((one, i) => (one, i < 3 ? 0 : parts == null ? double.NaN : 1 - parts[0]));
            if (!IsInks) return Four.Select(one => (one, IsBare(parts) ? 0 : double.NaN));
            var inks = _names.Select((one, i) => (one, much: parts == null || parts.Length <= i ? double.NaN : parts[i])).Where(one => one.Item1 != None);
            return isOver && mode == 1 && IsFour ? inks.Where(one => !(one.much <= 0)) : inks;
        }

        /// <summary>A colour in red, green and blue, roughly; null for one whose look isn't told here.</summary>
        public double[] Lights(double[] parts)
        {
            if (parts == null || parts.Length < Parts || Parts == 0) return null;
            if (Kind == "gray") return new[] { parts[0], parts[0], parts[0] };
            if (Kind == "rgb") return new[] { parts[0], parts[1], parts[2] };
            if (Kind != "cmyk") return null;
            var lights = new double[] { 1, 1, 1 };
            for (var i = 0; i < Parts; i++)
            {
                var ink = Array.IndexOf(Four, _names[i]);
                for (var light = 0; light < 3; light++)
                    if (ink == light || ink == 3) lights[light] *= 1 - parts[i];
            }
            return lights;
        }

        /// <summary>
        /// How much of each of the four inks a colour is, 0 to 1; no number: it says nothing of that one. Of what isn't written in inks
        /// nobody knows how much there will be, and none is told; grey is black.
        /// </summary>
        public void Press(double[] parts, float[] inks)
        {
            for (var i = 0; i < 4; i++)
            {
                if (Kind == "gray") inks[i] = i < 3 || parts == null ? 0 : (float)(1 - parts[0]);
                else inks[i] = !IsInks ? 0 : _press[i] < 0 ? float.NaN : parts == null || parts.Length <= _press[i] ? 0 : (float)parts[_press[i]];
                if (inks[i] < 0 || inks[i] > 1) inks[i] = inks[i] < 0 ? 0 : 1;
            }
        }

        /// <summary>Whether any of the four is in it by its name.</summary>
        public bool IsPress => IsInks && _press.Any(one => one >= 0);

        /// <summary>
        /// The same as three numbers that can be laid beside another's of the same <paramref name="name"/> (null: red, green and
        /// blue; else inks of their own by how much of them there is, or how dark a Lab colour is and its hue); null: nobody can
        /// tell.
        /// </summary>
        public double[] Look(double[] parts, out string name)
        {
            name = null;
            var lights = Lights(parts);
            if (lights != null || parts == null || Parts == 0 || Parts > 3 || parts.Length < Parts) return lights;
            name = _called ?? (_called = string.Join("\n", new[] { Kind }.Concat(_names)));
            return Enumerable.Range(0, 3).Select(i => i >= Parts ? 0 : Kind != "lab" ? parts[i] : i == 0 ? 1 - parts[i] / 100 : parts[i] / 100).ToArray();
        }
    }

    /// <summary>The colour spaces a file writes its colours in.</summary>
    internal sealed class PdfInks
    {
        private readonly PdfFile _file;
        private readonly Action<string> _fault;
        private readonly Dictionary<object, PdfInk> _known = new Dictionary<object, PdfInk>();

        /// <param name="file">Where they are.</param>
        /// <param name="fault">Told what is missing in it.</param>
        public PdfInks(PdfFile file, Action<string> fault)
        {
            _file = file;
            _fault = fault;
        }

        public PdfInk Of(object space, PdfDict resources, int depth = 0)
        {
            space = _file.Get(space);
            if (space is PdfName name)
                switch (name.Text)
                {
                    case "CalGray":
                        return PdfInk.OwnGray;
                    case "DeviceGray":
                    case "G":
                        return Here(PdfInk.Gray, resources, depth);
                    case "CalRGB":
                        return PdfInk.OwnRgb;
                    case "DeviceRGB":
                    case "RGB":
                        return Here(PdfInk.Rgb, resources, depth);
                    case "DeviceCMYK":
                    case "CMYK":
                        return Here(PdfInk.Cmyk, resources, depth);
                    default:
                        var named = depth > 8 ? null : _file.Get(_file.Part(resources, "ColorSpace"), name.Text);
                        if (named != null) return Of(named, resources, depth + 1);
                        if (name.Text != "Pattern") _fault("a colour space that isn't in the file");
                        return PdfInk.Unknown;
                }
            if (!(space is List<object> list) || list.Count == 0 || depth > 8) return PdfInk.Unknown;
            if (!_known.TryGetValue(list, out var ink)) _known[list] = ink = Listed(list, resources, depth);
            return ink;
        }

        /// <summary>Grey, red, green and blue, or the four inks, as each press makes them; or what a drawing has that stands for them in it.</summary>
        public PdfInk Here(PdfInk device, PdfDict resources, int depth = 0)
        {
            var spaces = depth > 8 ? null : _file.Part(resources, "ColorSpace");
            var own = _file.Get(spaces, device == PdfInk.Gray ? "DefaultGray" : device == PdfInk.Rgb ? "DefaultRGB" : "DefaultCMYK");
            var ink = own is List<object> ? Of(own, resources, depth + 1) : device;
            return ink.Parts == device.Parts ? ink : device;
        }

        private PdfInk Listed(List<object> list, PdfDict resources, int depth)
        {
            var second = list.Count > 1 ? _file.Get(list[1]) : null;
            switch ((_file.Get(list[0]) as PdfName)?.Text)
            {
                case "ICCBased":
                    if (second is PdfStream profile) _file.Read(profile); // whether all of it is there
                    var parts = _file.Number(PdfFile.Dict(second), "N", 0);
                    return parts == 1 ? PdfInk.OwnGray : parts == 3 ? PdfInk.OwnRgb : parts == 4 ? PdfInk.OwnCmyk : PdfInk.Unknown;
                case "Lab":
                    return PdfInk.Lab;
                case "Indexed":
                case "I":
                    // A table of colours: what is written is a place in it, so its first one says nothing of white.
                    var of = Of(second, resources, depth + 1);
                    var table = list.Count > 3 ? _file.Get(list[3]) : null;
                    return of.With(table as byte[] ?? (table is PdfStream packed ? _file.Read(packed) : null) ?? new byte[0]);
                case "Separation":
                case "DeviceN":
                    return PdfInk.By((second is List<object> several ? several.Select(_file.Get) : new[] { second })
                        .OfType<PdfName>().Select(one => one.Text).ToArray());
                case "Pattern": // with the colour space of tiles that have no colours of their own
                    return second == null ? PdfInk.Unknown : Of(second, resources, depth + 1);
                default:
                    return Of(list[0], resources, depth + 1);
            }
        }
    }
}
