using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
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
        public int At;
        public int Length;
    }

    /// <summary>A page: its boxes in its own points, and how many mm one of these is.</summary>
    internal sealed class PdfPage
    {
        public PdfDict Dict;
        public PdfDict Resources;

        /// <summary>All of it; what it is cut to, all of it too when the file names nothing; what is printed round that.</summary>
        public Box Media, Trim, Bleed;

        /// <summary>The file says where it is cut.</summary>
        public bool Named;
        public double Mm;

        /// <summary>Shown on its side.</summary>
        public bool Turned;
    }

    /// <summary>The values and words of a PDF one after another: the file's own and those of its pages are written alike.</summary>
    internal sealed class PdfReader
    {
        /// <summary>What comes after the last one.</summary>
        public static readonly object End = new object();

        /// <summary>A list in a list in a list, and how long one is: no program writes more, a file made to harm could.</summary>
        private const int Deepest = 64;
        private const int MostItems = 2000000;

        public readonly byte[] Data;
        public int At;
        private readonly int _end;
        private readonly Dictionary<int, PdfWord> _short = new Dictionary<int, PdfWord>();

        public PdfReader(byte[] data, int at = 0, int end = -1)
        {
            Data = data;
            At = Math.Max(0, at);
            _end = end < 0 ? data.Length : Math.Min(end, data.Length);
        }

        public object Next(int depth = 0)
        {
            Skip();
            if (At >= _end) return End;
            switch ((char)Data[At])
            {
                case '/':
                    At++;
                    return new PdfName(Name());
                case '(':
                    At++;
                    return Text();
                case '[':
                    At++;
                    return Until("]", depth);
                case '<':
                    At++;
                    if (At >= _end || Data[At] != '<') return Hex();
                    At++;
                    return new PdfDict(Until(">>", depth));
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
            var text = new List<byte>();
            for (var open = 1; At < _end;)
            {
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
            return text.ToArray();
        }

        private byte[] Hex()
        {
            var text = new List<byte>();
            var high = -1;
            while (At < _end && Data[At] != '>')
            {
                var digit = Digit(Data[At++]);
                if (digit < 0) continue;
                if (high >= 0) text.Add((byte)(high << 4 | digit));
                high = high >= 0 ? -1 : digit;
            }
            At++;
            if (high >= 0) text.Add((byte)(high << 4));
            return text.ToArray();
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
                var start = At;
                var item = Next(depth + 1);
                if (item == End || Says(item, closing)) return items;
                var last = items.Count - 1;
                if (Says(item, "R") && last > 0 && items[last] is double && items[last - 1] is double number)
                {
                    items.RemoveRange(last - 1, 2);
                    items.Add(new PdfRef((int)number));
                }
                else if (Says(item, "endobj") || Says(item, "stream"))
                {
                    At = start; // it was never closed
                    return items;
                }
                else if (!(item is PdfWord)) items.Add(item);
                if (items.Count > MostItems) throw new InvalidDataException("there is more in it than can be looked at");
            }
        }
    }

    /// <summary>
    /// A PDF opened for reading: its objects by number and its pages, whatever way it is packed. One whose table of
    /// contents is broken is read from end to end instead, as every program that shows PDFs does.
    /// </summary>
    internal sealed class PdfFile
    {
        /// <summary>More than this is not looked at: nobody waits minutes, or gives a server all of a PC's memory.</summary>
        private const long MostBytes = 400L << 20;
        private const long MostUnpacked = 600L << 20;
        private const int MostPages = 10000;
        private const int Deepest = 60;

        private readonly byte[] _data;

        /// <summary>Where each object begins (-1: it was taken out), or which object it is packed in.</summary>
        private readonly Dictionary<int, (int at, int within)> _places = new Dictionary<int, (int, int)>();
        private readonly Dictionary<int, object> _loaded = new Dictionary<int, object>();
        private readonly Dictionary<int, (byte[] data, Dictionary<int, int> places)> _packed =
            new Dictionary<int, (byte[], Dictionary<int, int>)>();
        private readonly HashSet<int> _broken = new HashSet<int>();
        private bool _searched, _breaks;
        private int _depth;
        private long _unpacked;

        public PdfDict Trailer { get; private set; }

        public PdfFile(string path)
        {
            using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                if (file.Length > MostBytes) throw new InvalidDataException("it is too large to be looked at");
                _data = new byte[file.Length];
                for (int read, at = 0; at < _data.Length; at += read)
                    if ((read = file.Read(_data, at, _data.Length - at)) == 0) throw new InvalidDataException("it ends too soon");
            }
            var begins = Find("%PDF-", 0);
            if (begins < 0 || begins > 1024) throw new InvalidDataException("it doesn't begin as one");
            try
            {
                Follow();
            }
            catch (Exception ex) when (ex is InvalidDataException || ex is OverflowException)
            {
                Search();
            }
            if (Part(Trailer, "Root") == null) Search();
            if (Part(Trailer, "Root") == null) throw new InvalidDataException("it has no pages");
        }

        /// <summary>Whether a password holds it shut: its texts and drawings can't be read then.</summary>
        public bool Locked => Get(Trailer["Encrypt"]) != null;

        /// <summary>How many of the parts that were read break off before their end.</summary>
        public int Broken => _broken.Count;

        // ------------------------------------------------------------ values

        /// <summary>A value itself, wherever in the file it is.</summary>
        public object Get(object value)
        {
            for (var i = 0; value is PdfRef other; i++)
            {
                if (i > 32) return null;
                value = Load(other.Number);
            }
            return value;
        }

        public object Get(PdfDict dict, string key)
        {
            return dict == null ? null : Get(dict[key]);
        }

        /// <summary>A dictionary, a stream's own too; null for anything else.</summary>
        public PdfDict Part(PdfDict dict, string key)
        {
            return Dict(Get(dict, key));
        }

        public static PdfDict Dict(object value)
        {
            return value as PdfDict ?? (value as PdfStream)?.Dict;
        }

        public string Name(PdfDict dict, string key)
        {
            return (Get(dict, key) as PdfName)?.Text;
        }

        public double Number(PdfDict dict, string key, double usual)
        {
            return Get(dict, key) is double number ? number : usual;
        }

        /// <summary>The numbers of a list; null when it is none, or has fewer.</summary>
        public double[] Numbers(object value, int count)
        {
            var list = Get(value) as List<object>;
            var numbers = list?.Select(Get).OfType<double>().ToArray();
            return numbers == null || numbers.Length < count ? null : numbers;
        }

        // ------------------------------------------------------------ pages

        public List<PdfPage> Pages()
        {
            var pages = new List<PdfPage>();
            var ahead = new Stack<(PdfDict node, PdfDict[] above)>();
            var seen = new HashSet<PdfDict>();
            ahead.Push((Part(Part(Trailer, "Root"), "Pages"), new PdfDict[0]));
            while (ahead.Count > 0)
            {
                var (node, above) = ahead.Pop();
                if (node == null || !seen.Add(node) || above.Length > Deepest) continue;
                var line = new[] { node }.Concat(above).ToArray();
                if (Get(node, "Kids") is List<object> kids)
                    foreach (var kid in Enumerable.Reverse(kids)) ahead.Push((Dict(Get(kid)), line));
                else pages.Add(Page(line));
                if (pages.Count > MostPages) throw new InvalidDataException("it has more pages than can be looked at");
            }
            if (pages.Count == 0) throw new InvalidDataException("it has no pages");
            return pages;
        }

        /// <summary>A page, what it doesn't say itself from the nodes above it.</summary>
        private PdfPage Page(PdfDict[] line)
        {
            object Said(string key) => line.Select(node => Get(node, key)).FirstOrDefault(value => value != null);
            Box? Of(string key)
            {
                var numbers = Numbers(Said(key), 4);
                if (numbers == null) return null;
                var box = new Box
                {
                    X0 = Math.Min(numbers[0], numbers[2]), Y0 = Math.Min(numbers[1], numbers[3]),
                    X1 = Math.Max(numbers[0], numbers[2]), Y1 = Math.Max(numbers[1], numbers[3])
                };
                return box.Width > 0 && box.Height > 0 ? box : (Box?)null;
            }
            var media = Of("MediaBox") ?? new Box { X1 = 612, Y1 = 792 }; // a letter, by the standard
            var named = Of("TrimBox") ?? Of("ArtBox");
            var trim = named ?? Of("CropBox") ?? media;
            var turn = (int)(Said("Rotate") as double? ?? 0);
            return new PdfPage
            {
                Dict = line[0],
                Resources = Dict(Said("Resources")),
                Media = media,
                Trim = trim,
                Named = named != null,
                // Room for marks round a page is no bleed: only what the file calls one.
                Bleed = Of("BleedBox") ?? trim,
                Mm = Math.Max(1e-6, Number(line[0], "UserUnit", 1)) * 25.4 / 72,
                Turned = turn % 180 != 0
            };
        }

        // ------------------------------------------------------------ where things are

        /// <summary>By the tables of contents, the newest first: what it says of an object holds.</summary>
        private void Follow()
        {
            var last = Last("startxref");
            if (last < 0) throw new InvalidDataException("it has no table of contents");
            var ahead = new Stack<int>();
            var seen = new HashSet<int>();
            ahead.Push(Whole(new PdfReader(_data, last + 9).Next()));
            while (ahead.Count > 0)
            {
                var at = ahead.Pop();
                if (!seen.Add(at)) continue;
                var trailer = Table(at);
                Trailer = Trailer ?? trailer;
                foreach (var key in new[] { "Prev", "XRefStm" }) // the one pushed last is read first
                    if (trailer[key] is double next) ahead.Push(Whole(next));
            }
        }

        private static int Whole(object value)
        {
            return value is double number && number >= 0 && number <= int.MaxValue
                ? (int)number
                : throw new InvalidDataException("its table of contents is broken");
        }

        /// <summary>One table, written out or packed in a stream; returns what stands under it.</summary>
        private PdfDict Table(int at)
        {
            var reader = new PdfReader(_data, at);
            if (!PdfReader.Says(reader.Next(), "xref")) return Packed(at);
            while (true)
            {
                var first = reader.Next();
                if (PdfReader.Says(first, "trailer"))
                    return reader.Next() as PdfDict ?? throw new InvalidDataException("its table of contents is broken");
                var count = Whole(reader.Next());
                for (var i = 0; i < count; i++)
                {
                    var place = Whole(reader.Next());
                    reader.Next();
                    Put(Whole(first) + i, PdfReader.Says(reader.Next(), "n") ? place : -1, -1);
                }
            }
        }

        private PdfDict Packed(int at)
        {
            var stream = Object(at, -1) as PdfStream;
            var widths = stream == null ? null : Numbers(stream.Dict["W"], 3);
            if (widths == null || widths.Any(one => one < 0 || one > 8)) throw new InvalidDataException("its table of contents is broken");
            var bytes = Read(stream) ?? new byte[0];
            var spans = Numbers(stream.Dict["Index"], 2) ?? new[] { 0, Number(stream.Dict, "Size", 0) };
            var place = 0;
            double Field(int field, double usual)
            {
                double value = 0;
                for (var i = 0; i < (int)widths[field]; i++) value = value * 256 + bytes[place++];
                return widths[field] == 0 ? usual : value;
            }
            var size = (int)widths.Take(3).Sum();
            for (var span = 0; span + 1 < spans.Length; span += 2)
                for (var i = 0; i < spans[span + 1] && size > 0 && place + size <= bytes.Length; i++)
                {
                    var kind = Field(0, 1);
                    double where = Field(1, 0), more = Field(2, 0);
                    var number = Whole(spans[span] + i);
                    if (kind == 2) Put(number, (int)more, Whole(where));
                    else Put(number, kind == 1 ? Whole(where) : -1, -1);
                }
            return stream.Dict;
        }

        private void Put(int number, int at, int within)
        {
            if (!_places.ContainsKey(number)) _places[number] = (at, within);
        }

        /// <summary>Every object found by looking for its beginning, a later one of the same number in place of an earlier.</summary>
        private void Search()
        {
            if (_searched) return;
            _searched = true;
            _places.Clear();
            _loaded.Clear();
            _packed.Clear();
            for (var at = Find("obj", 0); at >= 0; at = Find("obj", at + 3))
            {
                var back = at - 1;
                double Digits()
                {
                    while (back >= 0 && PdfReader.IsSpace(_data[back])) back--;
                    double number = 0, step = 1;
                    var any = false;
                    for (; back >= 0 && _data[back] >= '0' && _data[back] <= '9'; back--, step *= 10, any = true)
                        number += (_data[back] - '0') * step;
                    return any ? number : -1;
                }
                if (Digits() < 0) continue;
                var found = Digits();
                if (found >= 0 && found <= int.MaxValue) _places[(int)found] = (back + 1, -1);
            }
            PdfDict trailer = null;
            for (var at = Find("trailer", 0); at >= 0; at = Find("trailer", at + 7))
                if (new PdfReader(_data, at + 7).Next() is PdfDict one && one["Root"] != null) trailer = one;
            foreach (var number in _places.Keys.ToList())
            {
                var value = Load(number);
                var dict = Dict(value);
                var type = Name(dict, "Type");
                if (type == "XRef" && dict["Root"] != null) trailer = trailer ?? dict;
                else if (type == "ObjStm" && value is PdfStream)
                    foreach (var inner in Packing(number).places) Put(inner.Key, inner.Value, number);
                else if (type == "Catalog" && trailer == null)
                    trailer = new PdfDict(new List<object> { new PdfName("Root"), new PdfRef(number) });
            }
            Trailer = trailer ?? throw new InvalidDataException("it has no pages");
        }

        private int Find(string word, int from)
        {
            for (var at = Math.Max(0, from); (at = Array.IndexOf(_data, (byte)word[0], at)) >= 0; at++)
                if (Is(word, at)) return at;
            return -1;
        }

        private int Last(string word)
        {
            for (var at = _data.Length - word.Length; at >= 0; at--)
                if (Is(word, at)) return at;
            return -1;
        }

        private bool Is(string word, int at)
        {
            if (at < 0 || at + word.Length > _data.Length) return false;
            for (var i = 0; i < word.Length; i++)
                if (_data[at + i] != word[i]) return false;
            return true;
        }

        // ------------------------------------------------------------ objects

        private object Load(int number)
        {
            if (_loaded.TryGetValue(number, out var value)) return value;
            _loaded[number] = null; // one that needs itself to be read is nothing
            if (!_places.TryGetValue(number, out var place) || place.at < 0 || _depth > Deepest) return null;
            _depth++;
            try
            {
                if (place.within < 0) value = Object(place.at, number);
                else
                {
                    var (data, places) = Packing(place.within);
                    if (data != null && places.TryGetValue(number, out var at)) value = new PdfReader(data, at).Next();
                }
            }
            catch (InvalidDataException) when (!_searched)
            {
                Search(); // the table of contents points beside it
                return Load(number);
            }
            finally
            {
                _depth--;
            }
            return _loaded[number] = value;
        }

        /// <summary>The object that begins there; another one than was looked for is no answer.</summary>
        private object Object(int at, int expected)
        {
            var reader = new PdfReader(_data, at);
            var number = reader.Next();
            if (!(number is double said) || !(reader.Next() is double) || !PdfReader.Says(reader.Next(), "obj") ||
                expected >= 0 && said != expected)
                throw new InvalidDataException("its table of contents is broken");
            var value = reader.Next();
            var after = reader.At;
            if (value is double other && reader.Next() is double && PdfReader.Says(reader.Next(), "R")) return new PdfRef((int)other);
            reader.At = after;
            if (!(value is PdfDict dict) || !PdfReader.Says(reader.Next(), "stream")) return value;
            var start = reader.At;
            if (start < _data.Length && _data[start] == '\r') start++;
            if (start < _data.Length && _data[start] == '\n') start++;
            var length = Number(dict, "Length", -1);
            var end = start + length;
            if (length >= 0 && end <= _data.Length && PdfReader.Says(new PdfReader(_data, (int)end).Next(), "endstream"))
                return new PdfStream { Dict = dict, At = start, Length = (int)length };
            var found = Find("endstream", start); // it is another length than it says
            return new PdfStream { Dict = dict, At = start, Length = (found < 0 ? _data.Length : found) - start };
        }

        /// <summary>An object that others are packed in: its bytes, and where in them each begins.</summary>
        private (byte[] data, Dictionary<int, int> places) Packing(int number)
        {
            if (_packed.TryGetValue(number, out var packing)) return packing;
            _packed[number] = packing = (null, new Dictionary<int, int>());
            if (!(Load(number) is PdfStream stream) || !((packing.data = Read(stream)) is byte[] data)) return packing;
            var first = (int)Number(stream.Dict, "First", 0);
            var reader = new PdfReader(data, 0, Math.Max(0, first));
            for (var i = Number(stream.Dict, "N", 0); i > 0 && reader.Next() is double one && reader.Next() is double at; i--)
                packing.places[(int)one] = first + (int)at;
            return _packed[number] = packing;
        }

        // ------------------------------------------------------------ what streams hold

        /// <summary>
        /// What a stream holds, unpacked, as far as it goes where it breaks off; null when a picture's own packing (JPEG)
        /// hides it.
        /// </summary>
        public byte[] Read(PdfStream stream)
        {
            var filters = All(Get(stream.Dict, "Filter")).Select(one => (one as PdfName)?.Text).ToList();
            var how = All(Get(stream.Dict, "DecodeParms")).Select(Dict).ToList();
            var data = new byte[stream.Length];
            Buffer.BlockCopy(_data, stream.At, data, 0, data.Length);
            _breaks = false;
            for (var i = 0; i < filters.Count && data != null; i++)
                data = Unpack(data, filters[i], i < how.Count ? how[i] : null);
            if (_breaks) _broken.Add(stream.At);
            return data;
        }

        private IEnumerable<object> All(object value)
        {
            return value == null ? new object[0] : value is List<object> list ? list.Select(Get) : new[] { value };
        }

        private byte[] Unpack(byte[] data, string filter, PdfDict how)
        {
            switch (filter)
            {
                case "FlateDecode":
                case "Fl":
                    return Unpredicted(Inflate(data), how);
                case "LZWDecode":
                case "LZW":
                    return Unpredicted(Lzw(data, Number(how, "EarlyChange", 1) != 0), how);
                case "ASCII85Decode":
                case "A85":
                    return Ascii85(data);
                case "ASCIIHexDecode":
                case "AHx":
                    return (byte[])new PdfReader(new[] { (byte)'<' }.Concat(data).Concat(new[] { (byte)'>' }).ToArray()).Next();
                case "RunLengthDecode":
                case "RL":
                    return RunLength(data);
                case "Crypt":
                    return data;
                default:
                    return null;
            }
        }

        private void Count(long bytes)
        {
            if ((_unpacked += bytes) > MostUnpacked) throw new InvalidDataException("it unpacks to more than can be looked at");
        }

        private byte[] Inflate(byte[] data)
        {
            if (data.Length < 3) return new byte[0];
            using (var packed = new PackedStream(data, 2)) // after the two bytes that say how it is packed
            using (var stream = new DeflateStream(packed, CompressionMode.Decompress))
            using (var whole = new MemoryStream())
            {
                var part = new byte[64]; // little at a time: of a part in which it breaks off nothing is given
                while (true)
                {
                    var read = 0;
                    try
                    {
                        read = stream.Read(part, 0, part.Length);
                    }
                    catch (InvalidDataException)
                    {
                        _breaks = true;
                    }
                    if (read == 0) break;
                    Count(read);
                    whole.Write(part, 0, read);
                }
                if (packed.Short) _breaks = true;
                return whole.ToArray();
            }
        }

        /// <summary>Packed bytes that remember whether more was asked for than there is.</summary>
        private sealed class PackedStream : MemoryStream
        {
            /// <summary>More was asked for when all had been given: its end is missing.</summary>
            public bool Short;

            public PackedStream(byte[] data, int from) : base(data, from, data.Length - from) { }

            public override int Read(byte[] buffer, int offset, int count)
            {
                var read = base.Read(buffer, offset, count);
                if (read == 0) Short = true;
                return read;
            }
        }

        private byte[] Lzw(byte[] data, bool early)
        {
            var whole = new List<byte>();
            var table = new List<byte[]>();
            byte[] before = null;
            int bits = 9, held = 0, count = 0;
            void Clear()
            {
                table.Clear();
                for (var i = 0; i < 258; i++) table.Add(i < 256 ? new[] { (byte)i } : new byte[0]);
                bits = 9;
                before = null;
            }
            Clear();
            foreach (var one in data)
            {
                held = held << 8 | one;
                count += 8;
                if (count < bits) continue;
                var code = held >> (count - bits) & ((1 << bits) - 1);
                count -= bits;
                held &= (1 << count) - 1;
                if (code == 257) break;
                if (code == 256)
                {
                    Clear();
                    continue;
                }
                if (code > table.Count || code == table.Count && before == null)
                {
                    _breaks = true;
                    break;
                }
                var entry = code < table.Count ? table[code] : before.Concat(new[] { before[0] }).ToArray();
                if (before != null && table.Count < 4096) table.Add(before.Concat(new[] { entry[0] }).ToArray());
                Count(entry.Length);
                whole.AddRange(entry);
                before = entry;
                var next = table.Count + (early ? 1 : 0);
                bits = next >= 2048 ? 12 : next >= 1024 ? 11 : next >= 512 ? 10 : 9;
            }
            return whole.ToArray();
        }

        private static byte[] Ascii85(byte[] data)
        {
            var whole = new List<byte>();
            var group = new List<uint>();
            void Flush()
            {
                if (group.Count < 2) return;
                var bytes = group.Count - 1;
                while (group.Count < 5) group.Add(84);
                var value = group.Aggregate(0u, (sum, one) => unchecked(sum * 85 + one));
                for (var i = 0; i < bytes; i++) whole.Add((byte)(value >> (24 - 8 * i)));
                group.Clear();
            }
            foreach (var one in data)
            {
                if (one == '~') break;
                if (one == 'z' && group.Count == 0) whole.AddRange(new byte[4]);
                if (one < '!' || one > 'u') continue;
                group.Add((uint)(one - '!'));
                if (group.Count == 5) Flush();
            }
            Flush();
            return whole.ToArray();
        }

        private byte[] RunLength(byte[] data)
        {
            var whole = new List<byte>();
            for (var at = 0; at < data.Length && data[at] != 128;)
            {
                int length = data[at++], many = length < 128 ? length + 1 : 257 - length;
                Count(many);
                for (var i = 0; i < many && at < data.Length; i++) whole.Add(length < 128 ? data[at++] : data[at]);
                if (length > 128) at++;
            }
            return whole.ToArray();
        }

        /// <summary>Rows that were written as their difference from the row above or the dot before, put back.</summary>
        private byte[] Unpredicted(byte[] data, PdfDict how)
        {
            var kind = (int)Number(how, "Predictor", 1);
            if (kind < 2) return data;
            var bits = Number(how, "Colors", 1) * Number(how, "BitsPerComponent", 8);
            var dot = (int)Math.Max(1, Math.Ceiling(bits / 8));
            var row = (int)Math.Ceiling(Number(how, "Columns", 1) * bits / 8);
            if (row < 1 || row > 1 << 26)
            {
                _breaks = true;
                return new byte[0];
            }
            if (kind == 2)
            {
                if (Number(how, "BitsPerComponent", 8) == 8)
                    for (var at = 0; at < data.Length; at++)
                        if (at % row >= dot) data[at] += data[at - dot];
                return data;
            }
            var whole = new byte[(data.Length + row) / (row + 1) * row];
            for (int from = 0, to = 0; from < data.Length; to += row)
            {
                var way = data[from++];
                for (var i = 0; i < row && from < data.Length; i++, from++)
                {
                    int left = i >= dot ? whole[to + i - dot] : 0, above = to >= row ? whole[to + i - row] : 0;
                    var corner = i >= dot && to >= row ? whole[to + i - row - dot] : 0;
                    whole[to + i] = (byte)(data[from] + (way == 1 ? left : way == 2 ? above : way == 3 ? (left + above) / 2 :
                        way == 4 ? Paeth(left, above, corner) : 0));
                }
            }
            return whole;
        }

        private static int Paeth(int left, int above, int corner)
        {
            var guess = left + above - corner;
            int a = Math.Abs(guess - left), b = Math.Abs(guess - above), c = Math.Abs(guess - corner);
            return a <= b && a <= c ? left : b <= c ? above : corner;
        }
    }
}
