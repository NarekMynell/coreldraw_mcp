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
            var fresh = new JsonArray();
            var failed = new JsonArray();
            for (var i = 1; i <= app.Documents.Count; i++)
            {
                var name = "document " + i;
                try
                {
                    var doc = app.Documents[i];
                    name = doc.Name;
                    if (!doc.Dirty) continue;
                    var from = string.IsNullOrEmpty(doc.FilePath) ? null : doc.FullFileName;
                    if (DocumentTools.HasItsFile(doc) && MayChange(from, folder) && IntoItsFile(doc))
                    {
                        saved.Add(from);
                        continue;
                    }
                    var path = FreePath(folder, name);
                    DocumentTools.SaveTo(doc, path);
                    saved.Add(path);
                    fresh.Add(new JsonObject { ["of"] = from, ["file"] = path });
                }
                catch (Exception ex) when (!CorelConnection.IsGone(ex))
                {
                    Log.Warn("Could not save '" + name + "': " + ex.Message);
                    failed.Add(new JsonObject { ["name"] = name, ["error"] = ex.Message });
                }
            }
            return new JsonObject { ["saved"] = saved, ["new"] = fresh, ["failed"] = failed };
        }

        /// <summary>The answer when there is no CorelDRAW to save anything in.</summary>
        public static JsonObject Nothing()
        {
            return new JsonObject
            {
                ["saved"] = new JsonArray(), ["new"] = new JsonArray(), ["failed"] = new JsonArray()
            };
        }

        private static bool MayChange(string file, string folder)
        {
            return PathPolicy.IsInside(Path.GetFullPath(file), folder) && PathPolicy.WhyKept(file) == null;
        }

        /// <summary>Whether a document went into its own file: not into a locked one, or one another program holds.</summary>
        private static bool IntoItsFile(corel.Document doc)
        {
            try
            {
                DocumentTools.Save(doc);
                return true;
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
