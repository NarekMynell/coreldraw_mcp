using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using CorelMcp.Host;
using CorelMcp.Json;

namespace CorelMcpHost.Tests
{
    /// <summary>A PDF written object by object, as programs write them: with a table of contents, or packed.</summary>
    internal sealed class PdfMade
    {
        private readonly List<byte[]> _objects = new List<byte[]>();
        public string Trailer = "";

        /// <summary>How many objects there are: the number of the last one.</summary>
        public int Count => _objects.Count;

        public int Add(string said)
        {
            _objects.Add(Latin(said));
            return _objects.Count;
        }

        /// <summary>Another object in the place of that one.</summary>
        public void Change(int number, string said)
        {
            _objects[number - 1] = Latin(said);
        }

        public int Stream(string dict, string data)
        {
            return Stream(dict, Latin(data));
        }

        public int Stream(string dict, byte[] data, int? length = null)
        {
            _objects.Add(Latin("<< " + dict + " /Length " + (length ?? data.Length) + " >>\nstream\n").Concat(data)
                .Concat(Latin("\nendstream")).ToArray());
            return _objects.Count;
        }

        public static byte[] Latin(string said)
        {
            return Encoding.GetEncoding(28591).GetBytes(said);
        }

        /// <summary>
        /// One after another with the table at the end; <paramref name="off"/>: how wrong the table is;
        /// <paramref name="exchanged"/>: two objects it takes for each other.
        /// </summary>
        public byte[] Bytes(int off = 0, (int one, int other)? exchanged = null)
        {
            var whole = new List<byte>(Latin("%PDF-1.4\n%âãÏÓ\n"));
            var places = new List<int>();
            for (var i = 0; i < _objects.Count; i++)
            {
                places.Add(whole.Count);
                whole.AddRange(Latin(i + 1 + " 0 obj\n").Concat(_objects[i]).Concat(Latin("\nendobj\n")));
            }
            var table = whole.Count;
            if (exchanged is var (one, other))
                (places[one - 1], places[other - 1]) = (places[other - 1], places[one - 1]);
            whole.AddRange(Latin("xref\n0 " + (_objects.Count + 1) + "\n0000000000 65535 f \n" +
                string.Concat(places.Select(place => (place + off).ToString("D10") + " 00000 n \n")) + "trailer\n<< /Size " +
                (_objects.Count + 1) + " /Root 1 0 R " + Trailer + " >>\nstartxref\n" + table + "\n%%EOF\n"));
            return whole.ToArray();
        }

        /// <summary>What is no stream packed into one, and the table packed too, each of its rows told from the one above.</summary>
        public byte[] Packed()
        {
            var whole = new List<byte>(Latin("%PDF-1.5\n"));
            var rows = new Dictionary<int, byte[]> { { 0, new byte[] { 0, 0, 0, 0 } } };
            void Row(int number, int kind, int where, int more) => rows[number] = new[] { (byte)kind, (byte)(where >> 8), (byte)where, (byte)more };
            void Put(int number, byte[] said)
            {
                Row(number, 1, whole.Count, 0);
                whole.AddRange(Latin(number + " 0 obj\n").Concat(said).Concat(Latin("\nendobj\n")));
            }
            bool IsStream(byte[] said) => Encoding.GetEncoding(28591).GetString(said).Contains("\nstream\n");
            var inside = Enumerable.Range(1, _objects.Count).Where(number => !IsStream(_objects[number - 1])).ToList();
            foreach (var number in Enumerable.Range(1, _objects.Count).Except(inside)) Put(number, _objects[number - 1]);
            int pack = _objects.Count + 1, table = pack + 1;
            string head = "", body = "";
            foreach (var number in inside)
            {
                head += number + " " + body.Length + " ";
                body += Encoding.GetEncoding(28591).GetString(_objects[number - 1]) + "\n";
                Row(number, 2, pack, inside.IndexOf(number));
            }
            var data = Deflated(Latin(head + body));
            Put(pack, Latin("<< /Type /ObjStm /N " + inside.Count + " /First " + head.Length + " /Filter /FlateDecode /Length " + data.Length +
                            " >>\nstream\n").Concat(data).Concat(Latin("\nendstream")).ToArray());
            var at = whole.Count;
            Row(table, 1, at, 0);
            var above = new byte[4];
            var written = new List<byte>();
            for (var number = 0; number <= table; number++)
            {
                written.Add(2); // up
                for (var i = 0; i < 4; i++) written.Add((byte)(rows[number][i] - above[i]));
                above = rows[number];
            }
            data = Deflated(written.ToArray());
            whole.AddRange(Latin(table + " 0 obj\n<< /Type /XRef /W [1 2 1] /Size " + (table + 1) + " /Root 1 0 R " + Trailer +
                " /Filter /FlateDecode /DecodeParms << /Predictor 12 /Columns 4 >> /Length " + data.Length + " >>\nstream\n").Concat(data)
                .Concat(Latin("\nendstream\nendobj\nstartxref\n" + at + "\n%%EOF\n")));
            return whole.ToArray();
        }

        public static byte[] Deflated(byte[] data)
        {
            using (var whole = new MemoryStream())
            {
                whole.WriteByte(0x78);
                whole.WriteByte(0x9c);
                using (var stream = new DeflateStream(whole, CompressionMode.Compress, true)) stream.Write(data, 0, data.Length);
                return whole.ToArray();
            }
        }
    }

    /// <summary>Cards drawn in a few words, and what the check says of them.</summary>
    public abstract class PdfTests : IDisposable
    {
        private readonly string _path = Path.Combine(Path.GetTempPath(), "CorelMcpTests-" + Guid.NewGuid().ToString("N") + ".pdf");

        /// <summary>A card of 90 x 50 mm with 3 mm of bleed, blue out to the bleed's edge.</summary>
        protected const string Blue = "1 0.6 0 0 k -3 -3 96 56 re f ";

        protected const string Ends = "what reaches the cut line ends there, and a cut a hair off leaves a white edge: draw it on into the bleed: ";
        protected const string Changes = "past the cut line lies something else than inside it, and a cut a hair off shows a thin line of it: " +
            "draw what is inside on into the bleed: ";
        protected const string Lies = "something thin lies along the cut line, and a cut a hair off leaves a part of it: take it away or move it: ";
        protected const string May = "something ends at the cut line, and whether what follows in the bleed looks the same can't be told here: look at it: ";
        protected const string Stops = "some of it goes past the cut line, but not to the bleed's edge, so it is cut through: " +
            "draw it on, or move it in if it is to stay whole: ";
        protected const string Touches = "something comes just to the cut line (a thin line's end, a round), and a cut a hair off leaves a gap or takes some of it: " +
            "draw it on into the bleed or move it in: ";
        protected const string Short = "what goes past the cut line ends before the bleed does, and a cut that is off leaves a white edge: " +
            "draw it on to the bleed's edge: ";
        protected const string Pattern = "the edge of a pattern runs along the cut line, and a cut a hair off shows a thin line beside it: " +
            "move the pattern if that matters: ";
        protected const string Bare = "it has no bleed, and what is printed reaches the edge: ";

        public void Dispose()
        {
            File.Delete(_path);
        }

        protected static string Points(params double[] mm)
        {
            return string.Join(" ", mm.Select(one => (one * 72 / 25.4).ToString("0.####", CultureInfo.InvariantCulture)));
        }

        /// <summary>
        /// Pages of a card, each drawn in mm from the corner it is cut at, with what they are drawn with beside them.
        /// </summary>
        private protected static PdfMade Card(string drawing, string resources = "", double bleed = 3, string boxes = null, int pages = 1)
        {
            var made = new PdfMade();
            made.Add("<< /Type /Catalog /Pages 2 0 R >>");
            made.Add("<< /Type /Pages /Count " + pages + " /Kids [" + string.Join(" ", Enumerable.Range(0, pages).Select(i => 4 + i + " 0 R")) +
                     "] /MediaBox [0 0 " + Points(90 + 2 * bleed, 50 + 2 * bleed) + "] /Resources << " + resources + " >> >>");
            var scale = Points(1);
            made.Stream("", "q " + scale + " 0 0 " + scale + " " + Points(bleed, bleed) + " cm " + drawing + " Q");
            for (var i = 0; i < pages; i++)
                made.Add("<< /Type /Page /Parent 2 0 R /Contents 3 0 R " + (boxes ??
                    "/TrimBox [" + Points(bleed, bleed, 90 + bleed, 50 + bleed) + "] /BleedBox [0 0 " + Points(90 + 2 * bleed, 50 + 2 * bleed) + "]") +
                    " >>");
            return made;
        }

        /// <summary>One that says it keeps a print shops' standard, and what press it is made for.</summary>
        private protected static PdfMade Keeps(PdfMade made, string standard, string press = "/OutputConditionIdentifier (FOGRA39) /DestOutputProfile # 0 R",
            string profile = "/N 4")
        {
            var number = made.Stream(profile, "a profile");
            made.Trailer += " /Info << /GTS_PDFXVersion (" + standard + ") >>";
            made.Change(1, "<< /Type /Catalog /Pages 2 0 R /OutputIntents [<< /S /GTS_PDFX " + press.Replace("#", number.ToString()) + " >>] >>");
            return made;
        }

        /// <summary>A page of 100 x 100 points with a drawing that is packed so.</summary>
        private protected static PdfMade Drawn(string how, byte[] data, int? length = null)
        {
            var made = new PdfMade();
            made.Add("<< /Pages 2 0 R >>");
            made.Add("<< /Kids [3 0 R] >>");
            made.Add("<< /MediaBox [0 0 100 100] /Contents [4 0 R] >>");
            made.Stream(how, data, length);
            return made;
        }

        /// <summary>Where it is written, for what reads files itself.</summary>
        private protected string Written(PdfMade made)
        {
            File.WriteAllBytes(_path, made.Bytes());
            return _path;
        }

        private protected JsonObject Look(byte[] bytes, PdfPlan plan = null, Looking looking = null)
        {
            File.WriteAllBytes(_path, bytes);
            return PdfCheck.Of(_path, plan ?? new PdfPlan(), looking);
        }

        private protected JsonObject Look(PdfMade made, PdfPlan plan = null)
        {
            return Look(made.Bytes(), plan);
        }

        /// <summary>A circle of that size round 0, 0.</summary>
        protected static string Round(double by)
        {
            var bow = by * 0.5523;
            return FormattableString.Invariant($"{by} 0 m {by} {bow} {bow} {by} 0 {by} c {-bow} {by} {-by} {bow} {-by} 0 c ") +
                   FormattableString.Invariant($"{-by} {-bow} {-bow} {-by} 0 {-by} c {bow} {-by} {by} {-bow} {by} 0 c h ");
        }

        protected static string All(JsonObject said, string key = "problems")
        {
            return said[key] == null ? "" : string.Join(" | ", ((JsonArray)said[key]).Select(one => one.AsString()));
        }

        /// <summary>
        /// All that is wrong with it, what is told of the cut line in a word, and where that is unless it is 10 to 30 mm up the
        /// left side. Notes only when they tell of the cut line.
        /// </summary>
        private protected string Cut(PdfMade made, PdfPlan plan = null)
        {
            var words = new[]
            {
                ("ends", Ends), ("changes", Changes), ("line", Lies), ("may change", May), ("stops", Stops), ("touches", Touches), ("short", Short),
                ("pattern", Pattern), ("bare", Bare)
            };
            var said = Look(made, plan);
            var told = new[] { "problems", "notes" }.SelectMany(key => said[key] == null ? new string[0] :
                ((JsonArray)said[key]).Select(one => one.AsString()).Where(one => key == "problems" || words.Any(word => one.StartsWith(word.Item2))));
            return string.Join(", ", told.Select(one => words.Aggregate(one, (whole, word) => whole.Replace(word.Item2, word.Item1 + " "))
                .Replace(" left from 10 to 30 mm", "")));
        }

        protected static string Inks(JsonObject said)
        {
            var inks = (JsonObject)said["colors"];
            return string.Join(", ", inks.Keys.Select(key => key + " " + inks[key].Value<int>()));
        }
    }
}
