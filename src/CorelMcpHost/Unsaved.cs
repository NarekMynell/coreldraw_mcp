using System;
using System.IO;
using System.Linq;
using CorelMcp.Config;
using CorelMcp.Json;
using CorelMcp.Tools;
using corel = Corel.Interop.VGCore;

namespace CorelMcp.Host
{
    /// <summary>
    /// What was drawn and not saved yet, put into files of the given folder. A document that has its own there goes into
    /// it. Any other becomes a new one: one never saved, one opened from another format (a client's DXF), from another
    /// folder or from a read-only one, whose file stays as it came, and one whose own file can't be written.
    /// </summary>
    internal static class Unsaved
    {
        private const string Extension = ".cdr";

        /// <summary>Save every document that has changed; one that can't be is told, and holds up no other.</summary>
        public static JsonObject Save(corel.Application app, string folder)
        {
            folder = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar);
            var saved = new JsonArray();
            var copies = new JsonArray();
            var failed = new JsonArray();
            for (var i = 1; i <= app.Documents.Count; i++)
            {
                var doc = app.Documents[i];
                if (!doc.Dirty) continue;
                try
                {
                    var own = DocumentTools.HasItsFile(doc) ? doc.FullFileName : null;
                    if (own != null && MayChange(own, folder) && IntoItsFile(doc))
                    {
                        saved.Add(own);
                        continue;
                    }
                    Directory.CreateDirectory(folder);
                    var path = FreePath(folder, doc.Name);
                    doc.SaveAs(path, null);
                    if (!File.Exists(path)) throw new IOException("CorelDRAW wrote no file");
                    saved.Add(path);
                    if (own != null) copies.Add(new JsonObject { ["of"] = own, ["file"] = path });
                }
                catch (Exception ex) when (!CorelConnection.IsGone(ex))
                {
                    Log.Warn("Could not save '" + doc.Name + "': " + ex.Message);
                    failed.Add(new JsonObject { ["name"] = doc.Name, ["error"] = ex.Message });
                }
            }
            return new JsonObject { ["saved"] = saved, ["copies"] = copies, ["failed"] = failed };
        }

        /// <summary>The answer when there is no CorelDRAW to save anything in.</summary>
        public static JsonObject Nothing()
        {
            return new JsonObject
            {
                ["saved"] = new JsonArray(), ["copies"] = new JsonArray(), ["failed"] = new JsonArray()
            };
        }

        private static bool MayChange(string file, string folder)
        {
            return PathPolicy.IsInside(Path.GetFullPath(file), folder) && !PathPolicy.IsReadOnly(file);
        }

        /// <summary>Whether a document went into its own file: not into a locked one, or one another program holds.</summary>
        private static bool IntoItsFile(corel.Document doc)
        {
            try
            {
                doc.Save();
                return !doc.Dirty;
            }
            catch (Exception ex) when (!CorelConnection.IsGone(ex))
            {
                Log.Warn("Could not write '" + doc.Name + "', so a copy is kept: " + ex.Message);
                return false;
            }
        }

        internal static string FreePath(string folder, string name)
        {
            var invalid = Path.GetInvalidFileNameChars();
            var bare = new string((name ?? "").Select(one => invalid.Contains(one) ? '_' : one).ToArray());
            // "Plate 1.5 mm" keeps its .5: only an ending that names a format goes.
            var ending = Path.GetExtension(bare);
            if (ending.Length > 1 && ending.Skip(1).All(char.IsLetterOrDigit) && ending.Skip(1).Any(char.IsLetter))
                bare = Path.GetFileNameWithoutExtension(bare);
            bare = bare.Trim(' ', '.');
            if (bare.Length == 0) bare = "Drawing";
            var path = Path.Combine(folder, bare + Extension);
            for (var number = 2; File.Exists(path); number++)
                path = Path.Combine(folder, bare + " (" + number + ")" + Extension);
            return path;
        }
    }
}
