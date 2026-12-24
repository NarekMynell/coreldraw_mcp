using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using CorelMcp.Corel;
using CorelMcp.Json;
using CorelMcp.Tools;
using corel = Corel.Interop.VGCore;

namespace CorelMcp.Host
{
    /// <summary>
    /// A QR code or a barcode. CorelDRAW has both in its menus and neither in its object model, so it is worked out here
    /// and drawn as one curve: the outlines of what is dark, none inside it, which a press, a plotter and a laser take alike.
    /// </summary>
    internal sealed class Barcode
    {
        /// <summary>The widths of light and dark in each digit of an EAN, and which of its first six are turned about.</summary>
        private static readonly string[] Digits = "3211 2221 2122 1411 1132 1231 1114 1312 1213 3112".Split(' ');
        private static readonly int[] Turned = { 0x00, 0x0B, 0x0D, 0x0E, 0x13, 0x19, 0x1C, 0x15, 0x16, 0x1A };

        /// <summary>The widths of dark and light in each sign of Code 128, by its value.</summary>
        private static readonly string[] Signs = (
            "212222 222122 222221 121223 121322 131222 122213 122312 132212 221213 221312 231212 112232 122132 122231 113222 " +
            "123122 123221 223211 221132 221231 213212 223112 312131 311222 321122 321221 312212 322112 322211 212123 212321 " +
            "232121 111323 131123 131321 112313 132113 132311 211313 231113 231311 112133 112331 132131 113123 113321 133121 " +
            "313121 211331 231131 213113 213311 213131 311123 311321 331121 312113 312311 332111 314111 221411 431111 111224 " +
            "111422 121124 121421 141122 141221 112214 112412 122114 122411 142112 142211 241211 221114 413111 241112 134111 " +
            "111242 121142 121241 114212 124112 124211 411212 421112 421211 212141 214121 412121 111143 111341 131141 114113 " +
            "114311 411113 411311 113141 114131 311141 411131 211412 211214 211232").Split(' ');

        private const string End = "2331112";
        private const int ToPairs = 99, ToLetters = 100, FromLetters = 104, FromPairs = 105;

        /// <summary>How far the bars at the ends and in the middle of an EAN reach below the others, in modules.</summary>
        private const int Longer = 5;

        /// <summary>What it is, as a person calls it.</summary>
        private readonly string _kind;

        /// <summary>What is read off it: the text, with the check digit of an EAN.</summary>
        public readonly string Text;

        /// <summary>What is dark, by columns from the left and rows from the top; a column is a module, its smallest part.</summary>
        public readonly bool[,] Dark;

        /// <summary>How much of a QR code may be spoiled; bars have none.</summary>
        public readonly string Correction;

        private bool IsQr { get { return Correction != null; } }

        /// <summary>The light it wants at its sides, in modules, and the smallest module that is read well, in millimetres.</summary>
        private readonly int _quiet;
        private readonly double _least;

        /// <summary>How high bars are when nobody says, by their width.</summary>
        private readonly double _high;

        private Barcode(string kind, string text, bool[,] dark, int quiet, double least, double high, string correction = null)
        {
            (_kind, Text, Dark, _quiet, _least, _high, Correction) = (kind, text, dark, quiet, least, high, correction);
        }

        public static void Register(ToolRegistry registry)
        {
            registry.Define(
                "create_barcode",
                "Draw a QR code or a barcode on the active layer: one black curve without an outline. CorelDRAW gives " +
                "scripts no way to its own. The answer says how wide its smallest part is (module) and how much light it " +
                "needs on every side (quietZone). The digits under a barcode are text of their own.",
                Schema.Required(
                    ("text", Schema.Name("What is read off it: an address, a serial number, 12 or 13 digits for ean13.")),
                    ("x", Schema.Number("Its left edge, the light round it left out.")),
                    ("y", Schema.Number("Its bottom edge.")),
                    ("width", Schema.Number("How wide it is.")))
                    .WithOptional(
                        ("kind", Schema.Str("qr (default), ean13, ean8 or code128.")),
                        ("height", Schema.Number("How high the bars are. A QR code is as high as it is wide.")),
                        ("correction", Schema.Str("How much of a QR code may be spoiled: L 7 %, M 15 % (default), Q 25 %, " +
                                                  "H 30 % (scratched, or a logo in it). It gets more where there is room."))),
                args => CorelBridge.Run<JsonValue>(() =>
                {
                    var layer = ShapeTools.RequireActiveLayer();
                    var code = Of(ToolArgs.String(args, "text"), ToolArgs.String(args, "kind", null),
                                  ToolArgs.String(args, "correction", null));
                    var width = ToolArgs.Number(args, "width");
                    var shape = code.Draw(ToolArgs.Number(args, "x"), ToolArgs.Number(args, "y"), width,
                                          ToolArgs.Number(args, "height", double.NaN));
                    var said = CorelJson.ShapeToJson(shape, CorelJson.IndexOn(layer, shape));
                    var module = width / code.Dark.GetLength(0);
                    said["module"] = module;
                    said["quietZone"] = module * code._quiet;
                    if (code.IsQr) said["correction"] = code.Correction;
                    else if (code.Text != ToolArgs.String(args, "text")) said["digits"] = code.Text;
                    return said;
                }));
        }

        // ------------------------------------------------------------ what is dark

        public static Barcode Of(string text, string kind = null, string correction = null)
        {
            if (string.IsNullOrWhiteSpace(text)) throw new ToolArgumentException("'text' is empty: nothing could be read off it.");
            var asked = new string((kind ?? "qr").ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());
            if (asked == "qr" || asked == "qrcode")
            {
                var level = (correction ?? "M").Trim().ToUpperInvariant();
                if (level.Length != 1 || QrCode.Levels.IndexOf(level[0]) < 0)
                    throw new ToolArgumentException("'correction' is L, M, Q or H, not '" + correction + "'.");
                var code = QrCode.Of(text, level[0]);
                return new Barcode("QR", text, code.Dark, QrCode.Border, 0.4, 1, code.Level.ToString());
            }
            if (correction != null) throw new ToolArgumentException("'correction' is for a QR code; bars have none.");
            if (asked == "ean13") return Ean(text, 13);
            if (asked == "ean8") return Ean(text, 8);
            if (asked == "code128") return new Barcode("Code 128", text, Bars(Code128(text)), 10, 0.25, 0.25);
            throw new ToolArgumentException("'kind' is qr, ean13, ean8 or code128, not '" + kind + "'.");
        }

        private static Barcode Ean(string text, int length)
        {
            text = text.Trim();
            if (text.Any(one => one < '0' || one > '9') || text.Length != length && text.Length != length - 1)
                throw new ToolArgumentException("An EAN-" + length + " is " + length + " digits (the last one, which checks the " +
                                                "others, may be left out), not '" + text + "'.");
            var sum = 0;
            for (var i = 0; i < length - 1; i++) sum += (text[i] - '0') * ((length - i) % 2 == 0 ? 3 : 1);
            var whole = text.Substring(0, length - 1) + (10 - sum % 10) % 10;
            if (text.Length == length && text != whole)
                throw new ToolArgumentException("The last digit of " + text + " doesn't fit the others: one of them is wrong, or " +
                                                "it is " + whole + ".");

            // Its first digit has no bars: the other six before the middle tell it by which of them are turned about.
            var half = length / 2;
            var turned = length == 13 ? Turned[whole[0] - '0'] : 0;
            var left = whole.Substring(length % 2, half).Select((one, i) =>
                (turned >> half - 1 - i & 1) == 0 ? Digits[one - '0'] : new string(Enumerable.Reverse(Digits[one - '0']).ToArray()));
            var right = whole.Substring(length % 2 + half).Select(one => Digits[one - '0']);
            var widths = "111" + string.Concat(left) + "11111" + string.Concat(right) + "111";
            var dark = Bars(widths, 2);
            int wide = dark.GetLength(0), middle = 3 + 7 * half;
            for (var x = 3; x < wide - 3; x++)
                if (x < middle || x >= middle + 5) dark[x, 1] = false;
            return new Barcode("EAN-" + length, whole, dark, length == 13 ? 11 : 7, 0.264, 0.78);
        }

        /// <summary>The signs of a text, as few as say it: letters one by one, digits in pairs where that is shorter.</summary>
        private static string Code128(string text)
        {
            var strange = text.FirstOrDefault(one => one < ' ' || one > '~');
            if (strange != 0)
                throw new ToolArgumentException("Code 128 has Latin letters, digits and signs, and no '" + strange +
                                                "': a QR code (kind qr) has any letters.");
            // How many signs the rest of the text takes, from each letter on, in letters and in pairs.
            var most = text.Length * 2 + 2;
            int[] letters = new int[text.Length + 1], pairs = new int[text.Length + 1];
            bool Pair(int i) => i + 1 < text.Length && char.IsDigit(text[i]) && char.IsDigit(text[i + 1]);
            for (var i = text.Length - 1; i >= 0; i--)
            {
                int one = 1 + letters[i + 1], two = Pair(i) ? 1 + pairs[i + 2] : most;
                letters[i] = Math.Min(one, two + 1);
                pairs[i] = Math.Min(two, one + 1);
            }
            var inPairs = pairs[0] < letters[0];
            var values = new List<int> { inPairs ? FromPairs : FromLetters };
            for (var i = 0; i < text.Length;)
            {
                var pair = Pair(i) && 1 + pairs[i + 2] + (inPairs ? 0 : 1) <= 1 + letters[i + 1] + (inPairs ? 1 : 0);
                if (pair != inPairs) values.Add(pair ? ToPairs : ToLetters);
                values.Add(pair ? (text[i] - '0') * 10 + text[i + 1] - '0' : text[i] - ' ');
                i += pair ? 2 : 1;
                inPairs = pair;
            }
            values.Add(values.Select((one, i) => one * Math.Max(i, 1)).Sum() % 103);
            return string.Concat(values.Select(one => Signs[one])) + End;
        }

        /// <summary>Bars as rows of squares, from the widths of dark and light in turn.</summary>
        private static bool[,] Bars(string widths, int rows = 1)
        {
            var dark = new bool[widths.Sum(one => one - '0'), rows];
            var x = 0;
            for (var i = 0; i < widths.Length; i++)
                for (var one = 0; one < widths[i] - '0'; one++, x++)
                    for (var y = 0; y < rows; y++) dark[x, y] = i % 2 == 0;
            return dark;
        }

        // ------------------------------------------------------------ how it is drawn

        /// <summary>
        /// The outlines of what is dark, corner by corner, in columns and rows: round the dark one way, round the light in
        /// it the other. No two run along each other; two squares that only touch at a corner stay two.
        /// </summary>
        internal static List<List<(int x, int y)>> Outlines(bool[,] dark)
        {
            bool At(int x, int y) => x >= 0 && y >= 0 && x < dark.GetLength(0) && y < dark.GetLength(1) && dark[x, y];
            var outlines = new List<List<(int x, int y)>>();
            var walked = new HashSet<(int x, int y)>(); // the squares whose upper edge is in one
            for (var fromY = 0; fromY < dark.GetLength(1); fromY++)
                for (var fromX = 0; fromX < dark.GetLength(0); fromX++)
                {
                    if (!At(fromX, fromY) || At(fromX, fromY - 1) || !walked.Add((fromX, fromY))) continue;
                    var outline = new List<(int x, int y)>();
                    int x = fromX, y = fromY, dx = 1, dy = 0;
                    do
                    {
                        x += dx;
                        y += dy;
                        // The dark is on the right hand: the way turns there as it ends, and to the left as it goes on ahead.
                        bool Ahead(int hand) => At(x + (dx - hand * dy - 1) / 2, y + (dy + hand * dx - 1) / 2);
                        var turn = !Ahead(1) ? 1 : Ahead(-1) ? -1 : 0;
                        if (turn != 0)
                        {
                            outline.Add((x, y));
                            (dx, dy) = (-turn * dy, turn * dx);
                        }
                        if (dx == 1) walked.Add((x, y));
                    }
                    while (x != fromX || y != fromY || dx != 1);
                    outlines.Add(outline);
                }
            return outlines;
        }

        /// <summary>Draw it on the active layer, its lower left corner at a point; bars as high as is usual when nobody says.</summary>
        public corel.Shape Draw(double left, double bottom, double width, double height)
        {
            var usual = double.IsNaN(height);
            if (IsQr && !usual) throw new ToolArgumentException("'height' is for bars: a QR code is as high as it is wide.");
            if (!(width > 0) || !usual && !(height > 0))
                throw new ToolArgumentException("'" + (width > 0 ? "height" : "width") + "' must be more than 0.");
            var app = CorelBridge.Application;
            var doc = DocumentTools.RequireActiveDocument();
            int columns = Dark.GetLength(0), rows = Dark.GetLength(1);
            double module = width / columns, high = usual ? width * _high : height;
            // The lower of an EAN's two rows is of its longer bars alone.
            double Up(int row) => IsQr ? high * (rows - row) / rows
                : row == 0 ? high : row == rows ? 0 : Math.Min(Longer * module, high / 2);

            var curve = app.CreateCurve(doc);
            foreach (var outline in Outlines(Dark))
            {
                var path = curve.CreateSubPath(left + outline[0].x * module, bottom + Up(outline[0].y));
                foreach (var corner in outline.Skip(1))
                    path.AppendLineSegment(left + corner.x * module, bottom + Up(corner.y), false);
                path.Closed = true;
            }
            var shape = ShapeTools.RequireActiveLayer().CreateCurve(curve);
            shape.Fill.ApplyUniformFill(app.CreateCMYKColor(0, 0, 0, 100));
            shape.Outline.SetNoOutline();
            shape.Name = _kind + " " + (Text.Length > 60 ? Text.Substring(0, 60) + "…" : Text);

            var narrow = Units.ToMillimeters(module, doc);
            if (narrow < _least * 0.999)
                Notes.Add(string.Format(CultureInfo.InvariantCulture, "The smallest part of the {0} code is {1:0.###} mm wide; under " +
                          "{2} mm {3} begin to fail. {4:0.#} mm is wide enough for this text.", _kind, narrow, _least,
                          IsQr ? "phones" : "scanners", Math.Ceiling(Math.Round(columns * _least * 10, 6)) / 10));
            return shape;
        }

        /// <summary>Row by row, 1 where it is dark.</summary>
        public override string ToString()
        {
            return string.Join("\n", Enumerable.Range(0, Dark.GetLength(1)).Select(y =>
                string.Concat(Enumerable.Range(0, Dark.GetLength(0)).Select(x => Dark[x, y] ? '1' : '0'))));
        }
    }
}
