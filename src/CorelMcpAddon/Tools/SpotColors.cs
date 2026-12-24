using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using CorelMcp.Corel;
using corel = Corel.Interop.VGCore;

namespace CorelMcp.Tools
{
    /// <summary>
    /// Colours a press or a machine knows by their names: an ink of its own (PANTONE 286 C), the line a plotter cuts
    /// (CutContour). CorelDRAW takes such a colour from a palette alone, so one that no palette has gets a palette here.
    /// </summary>
    internal static class SpotColors
    {
        /// <summary>Where the palettes made here are.</summary>
        internal static string Folder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CorelMcp", "palettes");

        /// <summary>The colour spaces a palette's file defines: the names of its inks.</summary>
        private static readonly Regex Defined = new Regex("<cs\\b[^>]*?\\sname=\"([^\"]*)\"");

        /// <summary>
        /// The colour of this name: the drawing's own, so that one name is one ink in it; else one of a palette that is
        /// loaded; else one from the palette files of CorelDRAW and of whoever draws here. One that none has is made, when
        /// it is said how it looks: a colour of a palette's file, as <see cref="Look"/> writes it.
        /// </summary>
        public static corel.Color Find(string name, string look)
        {
            name = name.Trim();
            if (name.Length == 0 || name.Any(char.IsControl)) throw new ToolArgumentException("A spot colour needs a name of plain letters.");
            var app = CorelBridge.Application;
            var loaded = app.PaletteManager;
            var color = In(name, () => app.ActiveDocument?.Palette);
            for (var i = 1; color == null && i <= loaded.PaletteCount; i++)
            {
                var at = i;
                color = In(name, () => loaded.GetPalette(at));
            }
            if (color != null) return color;

            var known = Files(app).ToList().AsParallel().AsOrdered().SelectMany(Names).ToList(); // some 40 000 of them
            foreach (var one in known.Where(one => Key(one.name) == Key(name))
                         .OrderBy(one => one.borrowed).ThenBy(one => one.file.IndexOf("Previous", StringComparison.OrdinalIgnoreCase) >= 0))
            {
                color = In(one.name, () => loaded.LoadPalette(one.file));
                if (color != null) return color;
            }
            if (look == null)
                throw new ToolArgumentException("No palette here has a spot colour named '" + name + "'" + Nearest(known.Select(one => one.name), name) +
                                                ". To make it, say how it looks as well, by 'cmyk' or 'color'.");
            return In(name, () => loaded.LoadPalette(Made(name, look))) ??
                   throw new InvalidOperationException("CorelDRAW did not take the palette made for the spot colour '" + name + "'.");
        }

        /// <summary>How a colour looks, as a palette's file has it: "CMYK" or "RGB", and its parts from 0 to 1.</summary>
        public static string Look(string space, params double[] parts)
        {
            return "<color cs=\"" + space + "\" tints=\"" + string.Join(",", parts.Select(one =>
                Math.Round(one, 6).ToString(CultureInfo.InvariantCulture))) + "\"/>";
        }

        /// <summary>The names of the inks in a drawing's own palette: those it is drawn with, or was.</summary>
        public static List<string> Of(corel.Document doc)
        {
            var names = new List<string>();
            try
            {
                var palette = doc.Palette;
                for (var i = 1; palette != null && i <= palette.ColorCount; i++)
                {
                    var color = palette.get_Color(i);
                    if (color.IsSpot) names.Add(color.SpotColorName);
                }
            }
            catch (Exception ex)
            {
                Log.Warn("The document's palette can't be read: " + ex.Message);
            }
            return names.Where(one => !string.IsNullOrEmpty(one)).Distinct().ToList();
        }

        /// <summary>A name as it is compared: a shop writes PANTONE 286C, or Pantone 286 c.</summary>
        public static string Key(string name)
        {
            return new string(name.Where(one => !char.IsWhiteSpace(one)).ToArray()).ToUpperInvariant();
        }

        /// <summary>The spot colour of this name in a palette; null when it has none, or can't be asked.</summary>
        private static corel.Color In(string name, Func<corel.Palette> find)
        {
            try
            {
                var palette = find();
                var at = palette == null ? 0 : palette.FindColor(name);
                var color = at <= 0 ? null : palette.get_Color(at);
                return color != null && color.IsSpot && Key(color.SpotColorName ?? name) == Key(name) ? color : null;
            }
            catch (Exception ex)
            {
                Log.Warn("A palette could not be asked for '" + name + "': " + ex.Message);
                return null;
            }
        }

        /// <summary>The palettes' files: first those of whoever draws here, then the ones that came with CorelDRAW.</summary>
        private static IEnumerable<string> Files(corel.Application app)
        {
            var folders = new Func<string>[]
            {
                () => Path.Combine(app.UserDataPath, "Palettes"),
                () => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), @"Corel\Corel Content\Palettes"),
                () => Path.Combine(app.SetupPath, @"Color\Palettes\Spot")
            };
            foreach (var folder in folders)
            {
                string[] files;
                try
                {
                    var path = folder();
                    files = Directory.Exists(path) ? Directory.GetFiles(path, "*.xml", SearchOption.AllDirectories) : new string[0];
                }
                catch (Exception ex)
                {
                    Log.Warn("Palettes could not be looked for: " + ex.Message);
                    continue;
                }
                foreach (var file in files.OrderBy(one => one, StringComparer.OrdinalIgnoreCase)) yield return file;
            }
        }

        /// <summary>The inks a palette's file has, and whether it has one from another palette.</summary>
        private static List<(string file, string name, bool borrowed)> Names(string file)
        {
            string text;
            try { text = File.ReadAllText(file); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                Log.Warn("The palette " + file + " can't be read: " + ex.Message);
                return new List<(string, string, bool)>();
            }
            var borrowed = new HashSet<string>();
            if (text.Contains("originalPaletteGuid"))
                borrowed.UnionWith(Regex.Matches(text, "<color\\b[^>]*\\soriginalPaletteGuid=[^>]*>").Cast<Match>()
                    .Select(one => Regex.Match(one.Value, "\\scs=\"([^\"]*)\"").Groups[1].Value));
            return Defined.Matches(text).Cast<Match>().Select(one => one.Groups[1].Value)
                .Select(name => (file, WebUtility.HtmlDecode(name), borrowed.Contains(name))).ToList();
        }

        /// <summary>The names that begin most like the one that isn't there: PANTONE 286 is C, U or M.</summary>
        private static string Nearest(IEnumerable<string> known, string name)
        {
            var key = Key(name);
            var alike = known.Distinct().Select(one =>
                {
                    var other = Key(one);
                    var same = 0;
                    while (same < key.Length && same < other.Length && key[same] == other[same]) same++;
                    return (one, same, over: other.Length);
                })
                .Where(one => one.same >= 3 && one.same * 2 > key.Length).OrderByDescending(one => one.same).ThenBy(one => one.over)
                .Select(one => one.one).Take(5).ToList();
            return alike.Count == 0 ? "" : "; nearest: " + string.Join(", ", alike);
        }

        /// <summary>
        /// The file of a palette with this one colour, written as CorelDRAW's own are. The same name and look are the same
        /// palette in every drawing, and so one ink when a shape goes from one into another.
        /// </summary>
        private static string Made(string name, string look)
        {
            Guid id;
            using (var hash = MD5.Create()) id = new Guid(hash.ComputeHash(Encoding.UTF8.GetBytes("CorelMcp spot colour\n" + name + "\n" + look)));
            var file = Path.Combine(Folder, id + ".xml");
            if (File.Exists(file)) return file;
            var said = WebUtility.HtmlEncode(name);
            Directory.CreateDirectory(Folder);
            var draft = file + "." + Guid.NewGuid().ToString("N");
            File.WriteAllText(draft,
                "<?xml version=\"1.0\"?>\r\n" +
                "<palette name=\"" + said + "\" guid=\"" + id + "\" prefix=\"\" locked=\"true\">\r\n" +
                "\t<colorspaces>\r\n\t\t<cs name=\"" + said + "\" fixedID=\"1\" version=\"1500\">" + look + "</cs>\r\n\t</colorspaces>\r\n" +
                "\t<colors><page><color name=\"" + said + "\" cs=\"" + said + "\" tints=\"1\"/></page></colors>\r\n" +
                "</palette>\r\n");
            try { File.Move(draft, file); }
            catch (IOException) { File.Delete(draft); } // another server has just made it
            return file;
        }
    }
}
