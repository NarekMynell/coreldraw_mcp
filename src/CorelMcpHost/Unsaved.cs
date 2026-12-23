using System;
using System.IO;
using System.Linq;
using CorelMcp.Json;
using corel = Corel.Interop.VGCore;

namespace CorelMcp.Host
{
    /// <summary>
    /// What was drawn and not saved yet, put into files. A CorelDRAW document that has a file goes into it; any other
    /// goes into the given folder as a new one: one never saved, and one opened from another format (a client's DXF),
    /// whose file stays as it came.
    /// </summary>
    internal static class Unsaved
    {
        private const string Extension = ".cdr";

        /// <summary>Save every document that has changed; one that can't be is told, and holds up no other.</summary>
        public static JsonObject Save(corel.Application app, string folder)
        {
            var saved = new JsonArray();
            var failed = new JsonArray();
            for (var i = 1; i <= app.Documents.Count; i++)
            {
                var doc = app.Documents[i];
                if (!doc.Dirty) continue;
                try
                {
                    if (HasItsFile(doc)) doc.Save();
                    else
                    {
                        Directory.CreateDirectory(folder);
                        doc.SaveAs(FreePath(folder, doc.Name), null);
                    }
                    saved.Add(doc.FullFileName);
                }
                catch (Exception ex) when (!CorelConnection.IsGone(ex))
                {
                    Log.Warn("Could not save '" + doc.Name + "': " + ex.Message);
                    failed.Add(new JsonObject { ["name"] = doc.Name, ["error"] = ex.Message });
                }
            }
            return new JsonObject { ["saved"] = saved, ["failed"] = failed };
        }

        /// <summary>The answer when there is no CorelDRAW to save anything in.</summary>
        public static JsonObject Nothing()
        {
            return new JsonObject { ["saved"] = new JsonArray(), ["failed"] = new JsonArray() };
        }

        /// <summary>Whether saving writes CorelDRAW's own format over the file it was opened from.</summary>
        public static bool HasItsFile(corel.Document doc)
        {
            return !string.IsNullOrEmpty(doc.FilePath) &&
                   string.Equals(Path.GetExtension(doc.FullFileName), Extension, StringComparison.OrdinalIgnoreCase);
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
