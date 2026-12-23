using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using CorelMcp.Corel;
using CorelMcp.Json;
using CorelMcp.Tools;

namespace CorelMcp.Host
{
    /// <summary>
    /// The fonts installed on this PC and the letters they have. CorelDRAW says nothing of a letter its font lacks:
    /// another font's, or an empty box, stands in its place. Asked of Windows, so no CorelDRAW is needed.
    /// </summary>
    internal static class Fonts
    {
        /// <summary>Of the fonts asked for by name, as many that lack letters are told of.</summary>
        private const int MostLacking = 20;

        public static void Register(ToolRegistry registry)
        {
            registry.Define(
                "list_fonts",
                "The fonts installed on this PC; with a text, only those that have every letter of it. Ask before you " +
                "set Armenian, Cyrillic or other text that is not Latin in a font: CorelDRAW does not say when a font " +
                "lacks its letters.",
                Schema.Object(new JsonObject()).WithOptional(
                    ("text", Schema.Str("The text to be set, or its alphabet.")),
                    ("contains", Schema.Str("Only fonts with this in their name."))),
                args => List(ToolArgs.String(args, "text", ""), ToolArgs.String(args, "contains", "")));
        }

        private static JsonObject List(string text, string contains)
        {
            var asked = Installed()
                .Where(name => name.IndexOf(contains, StringComparison.CurrentCultureIgnoreCase) >= 0).ToList();
            var have = new JsonArray();
            var lack = new JsonArray();
            foreach (var one in Missing(asked, text))
            {
                if (one.letters == "") have.Add(one.font);
                else if (contains != "" && lack.Count < MostLacking)
                    lack.Add(new JsonObject { ["font"] = one.font, ["lacks"] = one.letters });
            }
            var said = new JsonObject { ["count"] = have.Count, ["fonts"] = have };
            if (lack.Count > 0) said["lacking"] = lack;
            return said;
        }

        /// <summary>
        /// Say so in the answer when a text was set in a font that isn't there or lacks its letters: the one the call
        /// named, else the one CorelDRAW chose.
        /// </summary>
        public static void Watch(ToolRegistry registry)
        {
            foreach (var name in new[] { "create_text", "create_paragraph_text" })
            {
                ToolDescriptor tool;
                if (!registry.TryGet(name, out tool)) continue;
                var inner = tool.Handler;
                tool.Handler = args =>
                {
                    var result = inner(args);
                    var text = ToolArgs.String(args, "text", "");
                    var font = ToolArgs.String(args, "font", null);
                    if (font == null && text.Any(letter => letter >= 0x80))
                        font = CorelBridge.Run(() =>
                            CorelJson.Safe(() => CorelBridge.Application.ActiveShape.Text.Story.Font));
                    if (!string.IsNullOrEmpty(font)) Tell(font, text);
                    return result;
                };
            }
        }

        private static void Tell(string font, string text)
        {
            var known = Missing(new[] { font }, text);
            if (known.Count == 0)
                Notes.Add("Windows has no font \"" + font + "\": unless it is CorelDRAW's own, the text stands in " +
                          "another. list_fonts has the names.");
            else if (known[0].letters != "")
                Notes.Add("\"" + font + "\" lacks these letters of the text: " + known[0].letters +
                          ". Pick another with list_fonts.");
        }

        /// <summary>The names of the installed fonts, as CorelDRAW and every program lists them.</summary>
        public static List<string> Installed()
        {
            var names = new SortedSet<string>(StringComparer.CurrentCultureIgnoreCase);
            var any = new LogFont { Charset = AnyLetters };
            using (var screen = new Screen())
            {
                EnumFontFamiliesEx(screen.Dc, ref any, (ref LogFont font, IntPtr metrics, uint type, IntPtr mine) =>
                {
                    // Those with @ are the same fonts turned for writing downwards.
                    if ((type & Outlines) != 0 && !font.FaceName.StartsWith("@", StringComparison.Ordinal))
                        names.Add(font.FaceName);
                    return 1;
                }, IntPtr.Zero, 0);
            }
            return names.ToList();
        }

        /// <summary>For each of these fonts that is installed, the letters of the text it lacks, each once.</summary>
        public static List<(string font, string letters)> Missing(IEnumerable<string> fonts, string text)
        {
            // Windows can't be asked this way about what takes two characters (an emoji).
            var letters = new string(text
                .Where(one => !char.IsWhiteSpace(one) && !char.IsControl(one) && !char.IsSurrogate(one)).Distinct().ToArray());
            var found = new List<(string, string)>();
            using (var screen = new Screen())
            {
                foreach (var font in fonts)
                {
                    var asked = new LogFont { Charset = AnyLetters, FaceName = font, Height = -32 };
                    var made = CreateFontIndirect(ref asked);
                    if (made == IntPtr.Zero) continue;
                    var before = SelectObject(screen.Dc, made);
                    try
                    {
                        // Windows gives another font for a name it doesn't know, and says which.
                        var face = new StringBuilder(64);
                        GetTextFace(screen.Dc, face.Capacity, face);
                        if (!string.Equals(face.ToString(), font, StringComparison.CurrentCultureIgnoreCase)) continue;
                        if (letters == "")
                        {
                            found.Add((font, ""));
                            continue;
                        }
                        var glyphs = new ushort[letters.Length];
                        if (GetGlyphIndices(screen.Dc, letters, letters.Length, glyphs, MarkMissing) == GdiError) continue;
                        found.Add((font, new string(letters.Where((_, i) => glyphs[i] == NoGlyph).ToArray())));
                    }
                    finally
                    {
                        SelectObject(screen.Dc, before);
                        DeleteObject(made);
                    }
                }
            }
            return found;
        }

        /// <summary>Something to select fonts into, that draws nothing.</summary>
        private sealed class Screen : IDisposable
        {
            public readonly IntPtr Dc = CreateCompatibleDC(IntPtr.Zero);

            public void Dispose()
            {
                DeleteDC(Dc);
            }
        }

        private const byte AnyLetters = 1;

        /// <summary>TrueType and OpenType, whose letters are outlines; not the old raster and vector fonts.</summary>
        private const uint Outlines = 2 | 4;

        private const uint MarkMissing = 1;
        private const uint GdiError = 0xFFFFFFFF;
        private const ushort NoGlyph = 0xFFFF;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct LogFont
        {
            public int Height;
            public int Width;
            public int Escapement;
            public int Orientation;
            public int Weight;
            public byte Italic;
            public byte Underline;
            public byte StrikeOut;
            public byte Charset;
            public byte OutPrecision;
            public byte ClipPrecision;
            public byte Quality;
            public byte PitchAndFamily;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string FaceName;
        }

        private delegate int EachFont(ref LogFont font, IntPtr metrics, uint type, IntPtr mine);

        [DllImport("gdi32.dll")]
        private static extern IntPtr CreateCompatibleDC(IntPtr dc);

        [DllImport("gdi32.dll")]
        private static extern bool DeleteDC(IntPtr dc);

        [DllImport("gdi32.dll", CharSet = CharSet.Unicode, EntryPoint = "EnumFontFamiliesExW")]
        private static extern int EnumFontFamiliesEx(IntPtr dc, ref LogFont asked, EachFont each, IntPtr mine, uint flags);

        [DllImport("gdi32.dll", CharSet = CharSet.Unicode, EntryPoint = "CreateFontIndirectW")]
        private static extern IntPtr CreateFontIndirect(ref LogFont font);

        [DllImport("gdi32.dll")]
        private static extern IntPtr SelectObject(IntPtr dc, IntPtr made);

        [DllImport("gdi32.dll")]
        private static extern bool DeleteObject(IntPtr made);

        [DllImport("gdi32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetTextFaceW")]
        private static extern int GetTextFace(IntPtr dc, int count, StringBuilder name);

        [DllImport("gdi32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetGlyphIndicesW")]
        private static extern uint GetGlyphIndices(IntPtr dc, string text, int count, [Out] ushort[] glyphs, uint flags);
    }
}
