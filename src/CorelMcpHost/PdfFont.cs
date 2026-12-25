using System;
using System.Collections.Generic;
using System.Linq;

namespace CorelMcp.Host
{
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

        /// <summary>
        /// Where its letters are drawings in the file (Type 3): the one of a code, when it has colours of its own as a picture has,
        /// and isn't printed in the text's; else null. How their own space lies in that of the text, and what they are drawn with.
        /// </summary>
        public Func<int, PdfStream> Drawn;
        public Turn Own;
        public PdfDict Resources;
    }

    /// <summary>The fonts of a file: which there are, and how much room their letters take.</summary>
    internal sealed class PdfFonts
    {
        private static readonly string[] Files = { "FontFile", "FontFile2", "FontFile3" };

        private readonly PdfFile _file;
        private readonly Looking _looking;
        private readonly Dictionary<PdfDict, PdfFont> _known = new Dictionary<PdfDict, PdfFont>();

        public PdfFonts(PdfFile file, Looking looking)
        {
            _file = file;
            _looking = looking;
        }

        public PdfFont Of(PdfDict dict)
        {
            if (dict == null) return null;
            if (_known.TryGetValue(dict, out var font)) return font;
            _known[dict] = font = new PdfFont { Name = Plain(_file.Name(dict, "BaseFont") ?? _file.Name(dict, "Name") ?? "?") };
            var kind = _file.Name(dict, "Subtype");
            var inner = (_file.Get(dict, "DescendantFonts") as List<object>)?.Select(_file.Get).OfType<PdfDict>().FirstOrDefault();
            font.Wide = kind == "Type0";
            var about = _file.Part(inner ?? dict, "FontDescriptor");
            var letters = Files.Select(one => _file.Get(about, one) as PdfStream).FirstOrDefault(one => one != null);
            font.Inside = kind == "Type3" || letters != null;
            if (kind == "Type3") Drawings(font, dict);
            if (letters != null) _file.Read(letters); // whether all of them are there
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
            for (var i = 0; i < widths.Length; i++) Put(font, first + i, widths[i] * scale);
            return font;
        }

        private void Drawings(PdfFont font, PdfDict dict)
        {
            font.Own = _file.Numbers(dict["FontMatrix"], 6) is double[] own ? Turn.Of(own) : new Turn { A = 0.001, D = 0.001 };
            font.Resources = _file.Part(dict, "Resources");
            var all = _file.Part(dict, "CharProcs");
            var called = new Dictionary<int, string>();
            var code = 0;
            foreach (var one in _file.Get(_file.Part(dict, "Encoding"), "Differences") as List<object> ?? new List<object>())
            {
                _looking.GoOn();
                if (_file.Get(one) is double number) code = (int)number;
                else if (_file.Get(one) is PdfName name) called[code++] = name.Text;
            }
            var known = new Dictionary<int, PdfStream>();
            font.Drawn = which =>
            {
                if (!known.TryGetValue(which, out var letter))
                    known[which] = letter = called.TryGetValue(which, out var name) && _file.Get(all, name) is PdfStream there && IsByItself(there) ? there : null;
                return letter;
            };
        }

        /// <summary>Whether a letter's drawing begins as those do that have colours of their own (d0, the others d1), or nothing is in it.</summary>
        private bool IsByItself(PdfStream letter)
        {
            var words = new PdfReader(_file.Read(letter) ?? new byte[0], _looking);
            string Next()
            {
                object one;
                do one = words.Next();
                while (one != PdfReader.End && !(one is PdfWord));
                return (one as PdfWord)?.Text;
            }
            var first = Next();
            return first == null || first == "d0" || first == "d1" && Next() == null;
        }

        /// <summary>How wide one letter is: a thousand fonts can have the same long list.</summary>
        private void Put(PdfFont font, int code, double width)
        {
            _looking.GoOn();
            font.Widths[code] = width;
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
                    for (var at = 0; at < widths.Length; at++, most--) Put(font, (int)first + at, widths[at]);
                    i++;
                }
                else if (i + 2 < list.Count && list[i + 1] is double last && list[i + 2] is double width)
                {
                    for (var code = Math.Max(0, (int)first); code <= Math.Min(last, 65535); code++, most--) Put(font, code, width);
                    i += 2;
                }
            }
        }

        /// <summary>ABCDEF+Arial-BoldMT, a part of a font put in the file, by the font's own name.</summary>
        private static string Plain(string name)
        {
            return name.Length > 7 && name[6] == '+' && name.Take(6).All(char.IsUpper) ? name.Substring(7) : name;
        }
    }
}
