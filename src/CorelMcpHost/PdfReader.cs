using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace CorelMcp.Host
{
    /// <summary>A name in a PDF (/DeviceCMYK), told from a text of the same letters.</summary>
    internal sealed class PdfName
    {
        public readonly string Text;

        public PdfName(string text)
        {
            Text = text;
        }
    }

    /// <summary>A word that is no value: what a page is drawn with (re, f), or what holds the file together (obj, R).</summary>
    internal sealed class PdfWord
    {
        public readonly string Text;

        public PdfWord(string text)
        {
            Text = text;
        }
    }

    /// <summary>Another object of the file, by its number.</summary>
    internal sealed class PdfRef
    {
        public readonly int Number;

        public PdfRef(int number)
        {
            Number = number;
        }
    }

    internal sealed class PdfDict
    {
        private readonly Dictionary<string, object> _parts = new Dictionary<string, object>(StringComparer.Ordinal);

        /// <summary>Of names and values by turns; what stands where a name belongs is passed over.</summary>
        public PdfDict(List<object> items)
        {
            for (var i = 0; i + 1 < items.Count; i++)
                if (items[i] is PdfName name) _parts[name.Text] = items[++i];
        }

        /// <summary>As the file has it, a reference too; null when there is none.</summary>
        public object this[string key] => _parts.TryGetValue(key, out var value) ? value : null;

        public IEnumerable<string> Keys => _parts.Keys;
    }

    /// <summary>A part of the file as bytes, packed as its filters say.</summary>
    internal sealed class PdfStream
    {
        public PdfDict Dict;

        /// <summary>What it lies in: the file, or a page's drawing.</summary>
        public byte[] Data;
        public int At;
        public int Length;

        /// <summary>What opens it; null: it isn't locked.</summary>
        public Func<byte[], byte[]> Opens;

        /// <summary>The file ends before it does.</summary>
        public bool Cut;
    }

    /// <summary>The values and words of a PDF one after another: the file's own and those of its pages are written alike.</summary>
    internal sealed class PdfReader
    {
        /// <summary>What comes after the last one.</summary>
        public static readonly object End = new object();

        /// <summary>
        /// A list in a list in a list, and how much is in it all together: no program writes more, a file made to harm could.
        /// </summary>
        private const int Deepest = 64;
        private const int MostItems = 2000000;

        private readonly Func<byte[]> _more;
        private readonly Looking _looking;
        private int _end;
        private readonly Dictionary<int, PdfWord> _short = new Dictionary<int, PdfWord>();

        public byte[] Data { get; private set; }
        public int At;

        /// <summary>What opens the texts; null: they aren't locked.</summary>
        public Func<byte[], byte[]> Opens;

        /// <summary>How many values were in the last one that was read, itself aside.</summary>
        public int Items { get; private set; }

        /// <summary>Something wasn't written as it should be: a word in a list, a value without its name, a text without its end.</summary>
        public bool Odd { get; private set; }

        public PdfReader(byte[] data, Looking looking, int at = 0, int end = -1)
        {
            Data = data;
            _looking = looking;
            At = Math.Max(0, at);
            _end = end < 0 ? data.Length : Math.Min(end, data.Length);
        }

        /// <summary>
        /// What is written in several parts, each asked for as the one before it ends (null: there is none any more). A list
        /// may go on from one into the next.
        /// </summary>
        public PdfReader(Func<byte[]> more, Looking looking)
        {
            Data = new byte[0];
            _looking = looking;
            _more = more;
        }

        public object Next(int depth = 0)
        {
            if (depth == 0) Items = 0;
            for (Skip(); At >= _end; Skip())
            {
                var part = _more == null ? null : _more();
                if (part == null) return End;
                Data = part;
                At = 0;
                _end = part.Length;
            }
            switch ((char)Data[At])
            {
                case '/':
                    At++;
                    return new PdfName(Name());
                case '(':
                    At++;
                    return Said(Text());
                case '[':
                    At++;
                    return Until("]", depth);
                case '<':
                    At++;
                    if (At >= _end || Data[At] != '<') return Said(Hex());
                    At++;
                    var pairs = Until(">>", depth);
                    Odd |= pairs.Count % 2 > 0;
                    for (var i = 0; i < pairs.Count; i += 2) Odd |= !(pairs[i] is PdfName);
                    return new PdfDict(pairs);
                case '>':
                    At += At + 1 < _end && Data[At + 1] == '>' ? 2 : 1;
                    return new PdfWord(">>");
                case ']':
                case ')':
                case '{':
                case '}':
                    return new PdfWord(((char)Data[At++]).ToString());
            }
            var start = At;
            while (At < _end && IsRegular(Data[At])) At++;
            return Value(start);
        }

        private byte[] Said(byte[] text)
        {
            return Opens == null ? text : Opens(text);
        }

        /// <summary>Whether that is this word.</summary>
        public static bool Says(object value, string word)
        {
            return value is PdfWord said && said.Text == word;
        }

        public static bool IsSpace(byte one)
        {
            return one == ' ' || one == '\n' || one == '\r' || one == '\t' || one == '\f' || one == 0;
        }

        private static bool IsRegular(byte one)
        {
            return !IsSpace(one) && "()<>[]{}/%".IndexOf((char)one) < 0;
        }

        private void Skip()
        {
            while (At < _end)
            {
                if (Data[At] == '%')
                    while (At < _end && Data[At] != '\n' && Data[At] != '\r') At++;
                else if (IsSpace(Data[At])) At++;
                else return;
            }
        }

        /// <summary>A number, one of the three values that are words, or a word.</summary>
        private object Value(int start)
        {
            double whole = 0, step = 1;
            bool number = true, point = false, digits = false;
            var at = start;
            var minus = Data[at] == '-';
            if (minus || Data[at] == '+') at++;
            for (; at < At && number; at++)
            {
                var one = Data[at];
                if (one == '.' && !point) point = true;
                else if (one >= '0' && one <= '9')
                {
                    digits = true;
                    whole = whole * 10 + (one - '0');
                    if (point) step *= 10;
                }
                else number = false;
            }
            if (number && digits) return (minus ? -whole : whole) / step;

            // The same few operators come again and again: each is made once.
            var length = At - start;
            if (length > 3) return Named(Encoding.ASCII.GetString(Data, start, length));
            var key = 0;
            for (var i = start; i < At; i++) key = key << 8 | Data[i];
            if (!_short.TryGetValue(key, out var word))
                _short[key] = word = new PdfWord(Encoding.ASCII.GetString(Data, start, length));
            return word;
        }

        private static object Named(string word)
        {
            return word == "true" ? true : word == "false" ? false : word == "null" ? null : (object)new PdfWord(word);
        }

        private string Name()
        {
            var name = new List<byte>();
            while (At < _end && IsRegular(Data[At]))
            {
                var one = Data[At++];
                int high, low;
                if (one == '#' && At + 1 < _end && (high = Digit(Data[At])) >= 0 && (low = Digit(Data[At + 1])) >= 0)
                {
                    one = (byte)(high << 4 | low);
                    At += 2;
                }
                name.Add(one);
            }
            return Encoding.UTF8.GetString(name.ToArray());
        }

        private byte[] Text()
        {
            var text = new PdfBytes(_looking);
            var open = 1;
            while (At < _end)
            {
                _looking.GoOn();
                var one = Data[At++];
                if (one == '(') open++;
                else if (one == ')' && --open == 0) break;
                else if (one == '\\' && At < _end)
                {
                    one = Data[At++];
                    var at = "nrtbf".IndexOf((char)one);
                    if (at >= 0) one = (byte)"\n\r\t\b\f"[at];
                    else if (one >= '0' && one <= '7')
                    {
                        var code = one - '0';
                        for (var i = 0; i < 2 && At < _end && Data[At] >= '0' && Data[At] <= '7'; i++) code = code * 8 + Data[At++] - '0';
                        one = (byte)code;
                    }
                    else if (one == '\r' || one == '\n')
                    {
                        if (one == '\r' && At < _end && Data[At] == '\n') At++;
                        continue; // the text goes on in the next line
                    }
                }
                text.Add(one);
            }
            Odd |= open > 0;
            return text.All();
        }

        /// <summary>Letters written in digits, up to the sign that they are over, which has to come where they are a text.</summary>
        public byte[] Hex(bool isText = true)
        {
            var text = new PdfBytes(_looking);
            var high = -1;
            while (At < _end && Data[At] != '>')
            {
                var digit = Digit(Data[At++]);
                if (digit < 0)
                {
                    Odd |= !IsSpace(Data[At - 1]);
                    continue;
                }
                if (high >= 0) text.Add((byte)(high << 4 | digit));
                high = high >= 0 ? -1 : digit;
            }
            Odd |= isText && At >= _end;
            At++;
            if (high >= 0) text.Add((byte)(high << 4));
            return text.All();
        }

        private static int Digit(byte one)
        {
            return one >= '0' && one <= '9' ? one - '0' : one >= 'a' && one <= 'f' ? one - 'a' + 10 :
                one >= 'A' && one <= 'F' ? one - 'A' + 10 : -1;
        }

        private List<object> Until(string closing, int depth)
        {
            if (depth >= Deepest) throw new InvalidDataException("it is nested too deep");
            var items = new List<object>();
            while (true)
            {
                _looking.GoOn();
                var start = At;
                var item = Next(depth + 1);
                if (Says(item, closing)) return items;
                if (item == End)
                {
                    Odd = true;
                    return items;
                }
                var last = items.Count - 1;
                if (Says(item, "R") && last > 0 && items[last] is double && items[last - 1] is double number)
                {
                    items.RemoveRange(last - 1, 2);
                    items.Add(new PdfRef((int)number));
                }
                else if (Says(item, "endobj") || Says(item, "stream"))
                {
                    At = start; // it was never closed
                    Odd = true;
                    return items;
                }
                else if (item is PdfWord) Odd = true;
                else items.Add(item);
                if (++Items > MostItems) throw new InvalidDataException("there is more in it than can be looked at");
            }
        }
    }
}
