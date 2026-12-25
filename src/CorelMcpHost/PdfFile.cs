using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace CorelMcp.Host
{
    /// <summary>A page: its boxes in points as it is shown, whatever unit it is drawn in.</summary>
    internal sealed class PdfPage
    {
        /// <summary>How many mm a point is.</summary>
        public const double Mm = 25.4 / 72;

        public PdfDict Dict;
        public PdfDict Resources;

        /// <summary>
        /// All of it; what it is cut to, all of it too when the file names nothing; what is printed round that, no more than that
        /// when the file names nothing.
        /// </summary>
        public Box Media, Trim, Bleed;

        /// <summary>The file says where it is cut; and how far it is printed round that.</summary>
        public bool Named, Bled;

        /// <summary>From what it is drawn in to points as it is shown: turned, and larger when its unit is.</summary>
        public Turn Turn;
    }

    /// <summary>
    /// A PDF opened for reading: its objects by number and its pages, whatever way it is packed. One whose table of
    /// contents is broken is read from end to end instead, as every program that shows PDFs does.
    /// </summary>
    internal sealed class PdfFile
    {
        /// <summary>More than this is not looked at: nobody waits minutes, or gives a server all of a PC's memory.</summary>
        private const long MostBytes = 400L << 20;
        private const long MostItems = 10000000;
        private const int MostPlaces = 1 << 23; // the standard's own limit
        private const int MostPages = 10000;
        private const int Deepest = 60;

        private readonly byte[] _data;
        private readonly Looking _looking;
        private readonly PdfPacking _packing;

        /// <summary>Where each object begins (-1: it was taken out), or which object it is packed in.</summary>
        private Dictionary<int, (int at, int within)> _places = new Dictionary<int, (int, int)>();
        private readonly Dictionary<int, object> _loaded = new Dictionary<int, object>();
        private readonly Dictionary<int, (byte[] data, Dictionary<int, int> places)> _packed =
            new Dictionary<int, (byte[], Dictionary<int, int>)>();
        private readonly HashSet<PdfStream> _broken = new HashSet<PdfStream>();
        private bool _searched;
        private PdfLock _lock;
        private int _depth, _odd;
        private long _items;

        public PdfDict Trailer { get; private set; }

        public PdfFile(string path, Looking looking)
        {
            _looking = looking;
            _packing = new PdfPacking(this, looking);
            using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                if (file.Length > MostBytes) throw new InvalidDataException("it is too large to be looked at");
                byte[] From(int from, long length)
                {
                    looking.Room(length);
                    file.Position = from;
                    var data = new byte[length];
                    for (int read, at = 0; at < data.Length; at += read)
                        if ((read = file.Read(data, at, data.Length - at)) == 0) throw new InvalidDataException("it ends too soon");
                    return data;
                }
                const string first = "%PDF-";
                _data = From(0, Math.Min(file.Length, 1024 + first.Length));
                var begins = Find(first, 0);
                if (begins < 0) throw new InvalidDataException("it doesn't begin as one");
                // Places in it are counted from there, whatever a mailbox or a printer has put before it.
                _data = From(begins, file.Length - begins);
            }
            try
            {
                Follow();
            }
            catch (Exception ex) when (ex is InvalidDataException || ex is OverflowException)
            {
                Search();
            }
            if (Part(Trailer, "Root") == null) Search();
            if (Part(Trailer, "Root") == null) throw Empty();
        }

        private InvalidDataException Empty()
        {
            return new InvalidDataException(Trailer != null && Locked ? "a password locks it" : "no pages can be found in it");
        }

        /// <summary>Whether a password holds it shut: its texts and drawings can't be read then.</summary>
        public bool Locked => _lock == null && Get(Trailer["Encrypt"]) != null;

        /// <summary>The lock on it that needs no password; null: there is none.</summary>
        public PdfLock Lock => _lock;

        /// <summary>
        /// How many of the parts that were read break off before their end, were changed since they were packed, or aren't
        /// written as they should be.
        /// </summary>
        public int Broken => _broken.Count + _odd;

        /// <summary>Its table of contents was no good: what is in it was looked for from end to end.</summary>
        public bool Searched => _searched;

        /// <summary>In what ways the parts of it are packed that were asked for, as it calls them.</summary>
        public HashSet<string> Ways { get; } = new HashSet<string>();

        /// <summary>How many pages it says it has, and doesn't.</summary>
        public int Missing { get; private set; }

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

        /// <summary>A text for people: in UTF-16 when it says so.</summary>
        public static string Said(byte[] text)
        {
            return text.Length > 1 && text[0] == 0xfe && text[1] == 0xff
                ? Encoding.BigEndianUnicode.GetString(text, 2, text.Length - 2)
                : Encoding.GetEncoding(28591).GetString(text);
        }

        // ------------------------------------------------------------ pages

        /// <param name="exchanged">It says it keeps a print shops' standard: by these a page may have, in place of the box it
        /// is cut to, that of its art. In any other file this is no more than how far the drawing reaches.</param>
        public List<PdfPage> Pages(bool exchanged = false)
        {
            var pages = new List<PdfPage>();
            var ahead = new Stack<(PdfDict node, PdfDict[] above)>();
            var seen = new HashSet<PdfDict>();
            var root = Part(Part(Trailer, "Root"), "Pages");
            var gone = 0;
            ahead.Push((root, new PdfDict[0]));
            while (ahead.Count > 0)
            {
                _looking.GoOn();
                var (node, above) = ahead.Pop();
                if (node == null) gone++;
                if (node == null || !seen.Add(node) || above.Length > Deepest) continue;
                var line = new[] { node }.Concat(above).ToArray();
                if (Get(node, "Kids") is List<object> kids)
                    foreach (var kid in Enumerable.Reverse(kids)) ahead.Push((Dict(Get(kid)), line));
                else pages.Add(Page(line, exchanged));
                if (pages.Count > MostPages) throw new InvalidDataException("it has more pages than can be looked at");
            }
            if (pages.Count == 0) throw Empty();
            Missing = (int)Math.Max(gone, Math.Min(int.MaxValue, Number(root, "Count", 0) - pages.Count));
            return pages;
        }

        /// <summary>A page, what it doesn't say itself from the nodes above it.</summary>
        private PdfPage Page(PdfDict[] line, bool exchanged)
        {
            object Of(string key) => line.Select(node => Get(node, key)).FirstOrDefault(value => value != null);
            // With the clock, by a quarter for each 90.
            var quarters = (((int)Math.Round((Of("Rotate") as double? ?? 0) / 90 % 4)) + 4) % 4;
            var unit = Math.Max(1e-6, Number(line[0], "UserUnit", 1));
            var turn = new Turn { A = unit, D = unit };
            for (var i = 0; i < quarters; i++) turn = turn.Then(new Turn { B = -1, C = 1 });
            var media = new Box { X0 = double.MinValue, Y0 = double.MinValue, X1 = double.MaxValue, Y1 = double.MaxValue };
            Box? Room(string key)
            {
                var numbers = Numbers(Of(key), 4);
                if (numbers == null) return null;
                var box = turn.On(new Box { X0 = numbers[0], Y0 = numbers[1], X1 = numbers[2], Y1 = numbers[3] });
                // What reaches past the paper ends with it.
                box = new Box
                {
                    X0 = Math.Max(box.X0, media.X0), Y0 = Math.Max(box.Y0, media.Y0),
                    X1 = Math.Min(box.X1, media.X1), Y1 = Math.Min(box.Y1, media.Y1)
                };
                return box.Width > 0 && box.Height > 0 ? box : (Box?)null;
            }
            media = Room("MediaBox") ?? turn.On(new Box { X1 = 612, Y1 = 792 }); // a letter, by the standard
            var named = Room("TrimBox") ?? (exchanged ? Room("ArtBox") : null);
            var trim = named ?? Room("CropBox") ?? media;
            var bleed = Room("BleedBox");
            return new PdfPage
            {
                Dict = line[0],
                Resources = Dict(Of("Resources")),
                Media = media,
                Trim = trim,
                Named = named != null,
                // Room for marks round a page is no bleed: only what the file calls one.
                Bleed = bleed ?? trim,
                Bled = bleed != null,
                Turn = turn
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
            ahead.Push(Whole(new PdfReader(_data, _looking, last + 9).Next()));
            while (ahead.Count > 0)
            {
                var at = ahead.Pop();
                if (!seen.Add(at)) continue;
                var trailer = Table(at);
                Trailer = Trailer ?? trailer;
                foreach (var key in new[] { "Prev", "XRefStm" }) // the one pushed last is read first
                    if (trailer[key] is double next) ahead.Push(Whole(next));
            }
            Unlock();
        }

        /// <summary>Opens it when no password is needed for that. What was read of it by then was read as it is written.</summary>
        private void Unlock()
        {
            _lock = null;
            if (!(Part(Trailer, "Encrypt") is PdfDict said)) return;
            _lock = PdfLock.Of(this, said, (Get(Trailer, "ID") as List<object>)?.Select(Get).FirstOrDefault() as byte[] ?? new byte[0], _looking);
            _loaded.Clear();
            _packed.Clear();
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
            var reader = new PdfReader(_data, _looking, at);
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
            _looking.GoOn();
            if (_places.ContainsKey(number)) return;
            if (_places.Count == MostPlaces) throw new InvalidDataException("there is more in it than can be looked at");
            _places[number] = (at, within);
        }

        /// <summary>Every object found by looking for its beginning, a later one of the same number in place of an earlier.</summary>
        private void Search()
        {
            if (_searched) return;
            _searched = true;
            _places = new Dictionary<int, (int, int)>();
            _loaded.Clear();
            _packed.Clear();
            _odd = 0;
            for (var at = Find("obj", 0); at >= 0; at = Find("obj", at + 3))
            {
                _looking.GoOn();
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
            _lock = null;
            PdfDict trailer = null, table = null, catalog = null;
            for (var at = Find("trailer", 0); at >= 0; at = Find("trailer", at + 7))
                if (new PdfReader(_data, _looking, at + 7).Next() is PdfDict one && one["Root"] != null) trailer = one;
            var packed = new List<int>();
            foreach (var number in _places.Keys.ToList())
            {
                var value = Load(number);
                var dict = Dict(value);
                var type = Name(dict, "Type");
                if (type == "XRef" && dict["Root"] != null) table = dict; // the last is the newest, as of the trailers
                else if (type == "ObjStm" && value is PdfStream) packed.Add(number);
                else if (type == "Catalog") catalog = catalog ?? new PdfDict(new List<object> { new PdfName("Root"), new PdfRef(number) });
            }
            Trailer = trailer ?? table ?? catalog ?? throw Empty();
            Unlock();
            foreach (var number in packed)
                foreach (var inner in Packing(number).places) Put(inner.Key, inner.Value, number);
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
            _looking.GoOn();
            _depth++;
            try
            {
                if (place.within < 0) value = Object(place.at, number);
                else
                {
                    var (data, places) = Packing(place.within);
                    if (data != null && places.TryGetValue(number, out var at)) value = Value(new PdfReader(data, _looking, at));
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

        /// <summary>A value that is kept, as long as there isn't too much of them.</summary>
        private object Value(PdfReader reader)
        {
            var value = reader.Next();
            if ((_items += reader.Items) > MostItems) throw new InvalidDataException("there is more in it than can be looked at");
            if (reader.Odd) _odd++;
            return value;
        }

        /// <summary>The object that begins there; another one than was looked for is no answer.</summary>
        private object Object(int at, int expected)
        {
            var reader = new PdfReader(_data, _looking, at);
            var number = reader.Next();
            if (!(number is double said) || !(reader.Next() is double later) || !PdfReader.Says(reader.Next(), "obj") ||
                expected >= 0 && said != expected)
                throw new InvalidDataException("its table of contents is broken");
            reader.Opens = _lock?.Texts((int)said, (int)later);
            var value = Value(reader);
            var after = reader.At;
            if (value is double other && reader.Next() is double && PdfReader.Says(reader.Next(), "R")) return new PdfRef((int)other);
            reader.At = after;
            if (!(value is PdfDict dict) || !PdfReader.Says(reader.Next(), "stream")) return value;
            var start = reader.At;
            if (start < _data.Length && _data[start] == '\r') start++;
            if (start < _data.Length && _data[start] == '\n') start++;
            var length = Number(dict, "Length", -1);
            var end = start + length;
            var stream = new PdfStream { Dict = dict, Data = _data, At = start, Length = (int)length, Opens = _lock?.Stream(dict, (int)said, (int)later) };
            if (length >= 0 && end <= _data.Length && PdfReader.Says(new PdfReader(_data, _looking, (int)end).Next(), "endstream")) return stream;
            var found = Find("endstream", start); // it is another length than it says
            (stream.Length, stream.Cut) = ((found < 0 ? _data.Length : found) - start, found < 0);
            return stream;
        }

        /// <summary>An object that others are packed in: its bytes, and where in them each begins.</summary>
        private (byte[] data, Dictionary<int, int> places) Packing(int number)
        {
            if (_packed.TryGetValue(number, out var packing)) return packing;
            _packed[number] = packing = (null, new Dictionary<int, int>());
            if (!(Load(number) is PdfStream stream) || !((packing.data = Read(stream)) is byte[] data)) return packing;
            var first = (int)Number(stream.Dict, "First", 0);
            var reader = new PdfReader(data, _looking, 0, Math.Max(0, first));
            for (var i = Number(stream.Dict, "N", 0); i > 0 && reader.Next() is double one && reader.Next() is double at; i--)
            {
                _looking.GoOn();
                packing.places[(int)one] = first + (int)at;
            }
            return _packed[number] = packing;
        }

        // ------------------------------------------------------------ what streams hold

        /// <summary>
        /// What a stream holds, unpacked, as far as it goes where it breaks off; null when a picture's own packing (JPEG)
        /// hides it.
        /// </summary>
        public byte[] Read(PdfStream stream)
        {
            var data = Bytes(stream);
            _packing.Breaks = false;
            foreach (var (filter, how) in Filters(stream.Dict))
                if ((data = _packing.Undone(data, filter, how)) == null) break;
            if (_packing.Breaks || stream.Cut) _broken.Add(stream);
            return data;
        }

        /// <summary>The same up to where a picture's own packing begins, and whether all of it is there.</summary>
        public byte[] Unwrapped(PdfStream stream, out bool whole)
        {
            return Undone(stream, Filters(stream.Dict), out whole);
        }

        private byte[] Undone(PdfStream stream, IEnumerable<(string name, PdfDict how)> filters, out bool whole)
        {
            var data = Bytes(stream);
            _packing.Breaks = false;
            foreach (var (filter, how) in filters)
            {
                var next = _packing.Undone(data, filter, how);
                if (next == null) break;
                data = next;
            }
            whole = !_packing.Breaks && !stream.Cut;
            return data;
        }

        private byte[] Bytes(PdfStream stream)
        {
            _looking.Room(stream.Length);
            var data = new byte[stream.Length];
            Buffer.BlockCopy(stream.Data, stream.At, data, 0, data.Length);
            return stream.Opens == null ? data : stream.Opens(data);
        }

        /// <summary>The ways a stream is packed in, the one to undo first at the beginning, and what each needs to know.</summary>
        public List<(string name, PdfDict how)> Filters(PdfDict dict)
        {
            var how = All(Get(dict, "DecodeParms")).Select(Dict).ToList();
            var ways = All(Get(dict, "Filter")).Select((one, i) => ((one as PdfName)?.Text ?? "", i < how.Count ? how[i] : null)).ToList();
            Ways.UnionWith(ways.Select(way => way.Item1));
            return ways;
        }

        /// <summary>
        /// What a stream holds, piece by piece, so that the largest picture needn't lie in memory; <paramref name="breaks"/>
        /// is told when it breaks off. The piece is good until the next one is asked for.
        /// </summary>
        public IEnumerable<(byte[] data, int length)> Flow(PdfStream stream, Action breaks)
        {
            var filters = Filters(stream.Dict);
            var last = filters.LastOrDefault();
            if (last.name != "FlateDecode" && last.name != "Fl")
            {
                var all = Unwrapped(stream, out var whole);
                yield return (all, all.Length);
                if (!whole) breaks();
                yield break;
            }
            byte[] data = stream.Data;
            int at = stream.At, length = stream.Length;
            if (filters.Count > 1 || stream.Opens != null)
            {
                data = Undone(stream, filters.Take(filters.Count - 1), out var whole);
                if (!whole) breaks();
                (at, length) = (0, data.Length);
            }
            var (kind, row, dot) = _packing.Rows(last.how);
            var by = _packing.Bits(last.how);
            using (var flate = new PdfFlate(data, at, length))
            {
                // By rows when each is told from the one above it: a byte before each says how.
                var head = kind > 2 ? 1 : 0;
                _looking.Room(3L * row);
                byte[] part = new byte[kind == 0 || row == 0 ? 1 << 16 : row + head], above = new byte[row], here = new byte[row];
                while (true)
                {
                    _looking.GoOn();
                    var filled = 0;
                    for (int read; filled < part.Length && (read = flate.Read(part, filled, part.Length - filled)) > 0;) filled += read;
                    if (filled <= head) break;
                    if (kind == 0) yield return (part, filled);
                    else if (row > 0)
                    {
                        Array.Clear(here, 0, row);
                        Buffer.BlockCopy(part, head, here, 0, filled - head);
                        if (kind == 2) PdfPacking.PutBack(here, dot, by, filled);
                        else PdfPacking.PutBack(here, above, part[0], dot, filled - head);
                        yield return (here, filled - head);
                        (above, here) = (here, above);
                    }
                }
                if (flate.Breaks || stream.Cut || kind != 0 && row == 0) breaks();
            }
        }

        private IEnumerable<object> All(object value)
        {
            return value == null ? new object[0] : value is List<object> list ? list.Select(Get) : new[] { value };
        }
    }
}
