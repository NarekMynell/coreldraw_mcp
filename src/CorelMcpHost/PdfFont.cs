using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace CorelMcp.Host
{
    internal sealed class PdfFont
    {
        public string Name;

        /// <summary>Its letters are in the file.</summary>
        public bool Inside;

        /// <summary>A letter takes two bytes.</summary>
        public bool Wide;

        /// <summary>Whether a code is a space, which leaves the paper bare.</summary>
        public Func<int, bool> IsBlank;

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
        private static readonly string[] Spaces = { "space", "nbspace", "nonbreakingspace", "uni0020", "uni00A0", ".notdef" };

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
            var called = Called(dict);
            var drawings = kind == "Type3" ? _file.Part(dict, "CharProcs") : null;
            if (kind == "Type3") Drawings(font, dict, drawings, called);
            Blanks(font, dict, drawings, called);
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

        /// <summary>The letters that a font's codes stand for, as far as it names them itself.</summary>
        private Dictionary<int, string> Called(PdfDict dict)
        {
            var called = new Dictionary<int, string>();
            var code = 0;
            foreach (var one in _file.Get(_file.Part(dict, "Encoding"), "Differences") as List<object> ?? new List<object>())
            {
                _looking.GoOn();
                if (_file.Get(one) is double number) code = (int)number;
                else if (_file.Get(one) is PdfName name) called[code++] = name.Text;
            }
            return called;
        }

        /// <summary>
        /// A code is a space by the name of its letter, or by what the font says it reads as; and where it says neither, by itself. A font
        /// of a few letters may number them from 1 on, or from 32 on.
        /// </summary>
        private void Blanks(PdfFont font, PdfDict dict, PdfDict drawings, Dictionary<int, string> called)
        {
            var known = new Dictionary<int, bool>();
            Dictionary<int, bool> reads = null;
            var usual = _file.Name(dict, "Encoding") ?? _file.Name(_file.Part(dict, "Encoding"), "BaseEncoding");
            bool Is(int code)
            {
                called.TryGetValue(code, out var name);
                if (drawings != null && name != null) return !(_file.Get(drawings, name) is PdfStream);
                if (Spaces.Contains(name)) return true;
                if ((reads = reads ?? Reads(dict)).TryGetValue(code, out var isSpace)) return isSpace;
                return name == null && !font.Wide && (code == 32 || code < 32 && !font.Inside || code == 160 && usual == "WinAnsiEncoding");
            }
            font.IsBlank = code => known.TryGetValue(code, out var isBlank) ? isBlank : known[code] = Is(code);
        }

        /// <summary>
        /// Of the codes for which a font says what they read as, which are spaces and which are not. It is there for who copies the text:
        /// a list that breaks off is no fault of what is printed.
        /// </summary>
        private Dictionary<int, bool> Reads(PdfDict dict)
        {
            var reads = new Dictionary<int, bool>();
            if (!(_file.Get(dict, "ToUnicode") is PdfStream map)) return reads;
            var most = 300000; // ranges said over and over would take for ever
            int Code(object one) => one is byte[] said && said.Length > 0 && said.Length < 4 ? said.Aggregate(0, (sum, next) => sum << 8 | next) : -1;
            void Put(int code, object text, int further)
            {
                _looking.GoOn();
                most--;
                if (code < 0 || !(text is byte[] said) || said.Length == 0) return;
                var letters = said.Length == 1 ? ((char)said[0]).ToString() : Encoding.BigEndianUnicode.GetString(said);
                reads[code] = letters.Select((letter, i) => i == letters.Length - 1 ? (char)(letter + further) : letter)
                    .All(letter => char.IsWhiteSpace(letter) || letter == '\u200B' || letter == '\uFEFF');
            }
            var words = new PdfReader(_file.Unwrapped(map, out _), _looking);
            var before = new List<object>();
            for (var one = words.Next(); one != PdfReader.End && most > 0; one = words.Next())
            {
                if (!(one is PdfWord word))
                {
                    _looking.Put(before, one, 8);
                    continue;
                }
                if (word.Text == "endbfchar")
                    for (var i = 0; i + 1 < before.Count; i += 2) Put(Code(before[i]), before[i + 1], 0);
                else if (word.Text == "endbfrange")
                    for (var i = 0; i + 2 < before.Count; i += 3)
                    {
                        int first = Code(before[i]), last = Math.Min(Code(before[i + 1]), first + 65535);
                        var each = before[i + 2] as List<object>;
                        for (var code = first; code <= last && (each == null || code - first < each.Count) && most > 0; code++)
                            Put(code, each == null ? before[i + 2] : each[code - first], each == null ? code - first : 0);
                    }
                before.Clear();
            }
            return reads;
        }

        private void Drawings(PdfFont font, PdfDict dict, PdfDict all, Dictionary<int, string> called)
        {
            font.Own = _file.Numbers(dict["FontMatrix"], 6) is double[] own ? Turn.Of(own) : new Turn { A = 0.001, D = 0.001 };
            font.Resources = _file.Part(dict, "Resources");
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
