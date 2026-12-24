using System;
using System.IO;
using CorelMcp.Json;
using CorelMcp.Config;
using CorelMcp.Corel;
using corel = Corel.Interop.VGCore;

namespace CorelMcp.Tools
{
    /// <summary>Document lifecycle tools.</summary>
    public static class DocumentTools
    {
        public static void Register(ToolRegistry registry)
        {
            registry.Define(
                "create_document",
                "Create a new CorelDRAW document. Sets the document unit (default mm) and returns document info.",
                Schema.Object(new JsonObject
                {
                    ["unit"] = Schema.Str("Document unit: mm, cm, inch, px or pt. Default mm.")
                }),
                args =>
                {
                    var unit = ToolArgs.String(args, "unit", "mm");
                    return CorelBridge.Run(() =>
                    {
                        var app = CorelBridge.Application;
                        var doc = app.CreateDocument();
                        doc.Unit = ParseUnit(unit);
                        if (doc.Dirty) doc.Dirty = false; // nothing is drawn in it yet
                        var info = CorelJson.DocumentToJson(doc, true);
                        Log.Info("Created document '" + info["name"] + "' (" + unit + ").");
                        return info;
                    });
                });

            registry.Define(
                "open_document",
                "Open an existing .cdr file and return its info. CorelDRAW does not keep the " +
                "document unit in the file when it was set programmatically — the document " +
                "reopens in inches — so pass 'unit' to set it again after opening.",
                Schema.Required(("path", Schema.Str("Absolute path to the .cdr file.")))
                    .WithOptional(("unit", Schema.Str("Unit to apply after opening: mm, cm, inch, px or pt."))),
                args =>
                {
                    var path = PathPolicy.EnsureAllowed(ToolArgs.String(args, "path"), "path");
                    var unit = ToolArgs.String(args, "unit", null);
                    return CorelBridge.Run(() =>
                    {
                        var doc = Open(CorelBridge.Application, path);
                        doc.Activate();
                        if (!string.IsNullOrEmpty(unit)) SetUnit(doc, ParseUnit(unit));
                        var info = CorelJson.DocumentToJson(doc, true);
                        Log.Info("Opened document '" + path + "'.");
                        return info;
                    });
                });

            registry.Define(
                "save_document",
                "Save the active document to its current file name.",
                Schema.Object(new JsonObject()),
                args => CorelBridge.Run<JsonValue>(() =>
                {
                    var doc = RequireActiveDocument();
                    var note = SaveInPlace(doc);
                    Log.Info("Saved document '" + doc.Name + "'.");
                    return Told(doc, note);
                }));

            registry.Define(
                "save_document_as",
                "Save the active document under a new path, leaving the original file untouched. The document stays open, " +
                "as the new file; with 'version' it stays the old one, and a copy for an older CorelDRAW is written.",
                Schema.Required(("path", Schema.Str("Destination file path, e.g. C:\\out\\drawing.cdr")))
                    .WithOptional(("version", Schema.Str(
                        "The oldest CorelDRAW that must open the copy: X4 to X8, a year from 2017 on, or its number " +
                        "(17 is X7). What that one can't edit is kept as it looks."))),
                args =>
                {
                    var version = ToolArgs.String(args, "version", null);
                    var path = PathPolicy.EnsureWritable(ToolArgs.String(args, "path"), "path");
                    if (!IsOwnFormat(path))
                        throw new ToolArgumentException(
                            "'path' must end in .cdr, CorelDRAW's own format; export writes the others.");
                    return CorelBridge.Run<JsonValue>(() =>
                    {
                        var doc = RequireActiveDocument();
                        if (!string.IsNullOrEmpty(version)) return SaveCopy(doc, path, version);
                        string note = null;
                        if (string.Equals(doc.FullFileName, path, StringComparison.OrdinalIgnoreCase)) note = SaveInPlace(doc);
                        else SaveTo(doc, path);
                        Log.Info("Saved document as '" + path + "'.");
                        return Told(doc, note);
                    });
                });

            registry.Define(
                "close_document",
                "Close the active document. One with changes needs 'save': true writes them into its file first, " +
                "false gives them up.",
                Schema.Object(new JsonObject
                {
                    ["save"] = Schema.Bool("true: save the changes first. false: close without them.")
                }),
                args =>
                {
                    // What can't be read as yes or no is no answer: it takes whichever fallback it is given.
                    var save = ToolArgs.Bool(args, "save", false);
                    var answered = save == ToolArgs.Bool(args, "save", true);
                    return CorelBridge.Run<JsonValue>(() =>
                    {
                        var app = CorelBridge.Application;
                        var doc = RequireActiveDocument();
                        var name = doc.Name;
                        var note = save ? SaveInPlace(doc) : null;
                        if (doc.Dirty)
                        {
                            if (!answered)
                                throw new ToolArgumentException(
                                    "'" + name + "' has changes that no file has: say 'save': true to keep them, or " +
                                    "false to give them up.");
                            doc.Dirty = false; // else CorelDRAW asks, in a window
                        }
                        int open = app.Documents.Count;
                        doc.Close();
                        if (app.Documents.Count >= open)
                            throw new InvalidOperationException("CorelDRAW did not close '" + name + "'.");
                        Log.Info("Closed document '" + name + "'.");
                        var said = new JsonObject { ["closed"] = true, ["name"] = name };
                        if (note != null) said["note"] = note;
                        return said;
                    });
                });

            registry.Define(
                "list_documents",
                "List the documents open in CorelDRAW, with their paths, page counts and which one is active.",
                Schema.Object(new JsonObject()),
                args => CorelBridge.Run<JsonValue>(() =>
                {
                    var app = CorelBridge.Application;
                    var active = app.ActiveDocument;
                    var array = new JsonArray();
                    int count = app.Documents.Count;
                    for (int i = 1; i <= count; i++)
                    {
                        var doc = app.Documents[i];
                        bool isActive = active != null && doc == active;
                        array.Add(CorelJson.DocumentToJson(doc, isActive));
                    }
                    return new JsonObject { ["count"] = count, ["documents"] = array };
                }));

            registry.Define(
                "get_document_info",
                "Get info about the active document (name, path, unit, page count).",
                Schema.Object(new JsonObject()),
                args => CorelBridge.Run<JsonValue>(() =>
                {
                    var doc = RequireActiveDocument();
                    return CorelJson.DocumentToJson(doc, true);
                }));

            registry.Define(
                "add_page",
                "Append one or more pages to the active document.",
                Schema.Object(new JsonObject { ["count"] = Schema.Integer("Number of pages to add. Default 1.") }),
                args =>
                {
                    var count = ToolArgs.Int(args, "count", 1);
                    return CorelBridge.Run<JsonValue>(() =>
                    {
                        var doc = RequireActiveDocument();
                        doc.AddPages(count);
                        Log.Info("Added " + count + " page(s).");
                        return new JsonObject { ["added"] = count, ["pages"] = doc.Pages.Count };
                    });
                });

            registry.Define(
                "get_pages",
                "List the pages of the active document: 1-based index, name, width and height in document units, and which page is active.",
                Schema.Object(new JsonObject()),
                args => CorelBridge.Run<JsonValue>(() =>
                {
                    var doc = RequireActiveDocument();
                    var array = new JsonArray();
                    int count = doc.Pages.Count;
                    for (int i = 1; i <= count; i++) array.Add(CorelJson.PageToJson(doc.Pages[i]));
                    return new JsonObject { ["count"] = count, ["pages"] = array };
                }));
        }

        /// <summary>
        /// Whether saving writes CorelDRAW's own format over the file the document has: not one never saved, nor one
        /// opened from another format (a client's DXF).
        /// </summary>
        internal static bool HasItsFile(corel.Document doc)
        {
            return !string.IsNullOrEmpty(doc.FilePath) && IsOwnFormat(doc.FullFileName);
        }

        private static bool IsOwnFormat(string path)
        {
            return string.Equals(Path.GetExtension(path), ".cdr", StringComparison.OrdinalIgnoreCase);
        }

        private static JsonObject Told(corel.Document doc, string note)
        {
            var said = new JsonObject { ["saved"] = true, ["fileName"] = doc.FileName, ["path"] = doc.FullFileName };
            if (note != null) said["note"] = note;
            return said;
        }

        /// <summary>
        /// Save into the document's own file. Without one CorelDRAW would open a window and ask. Returns what whoever has an
        /// older CorelDRAW must know of the file: that it was for theirs, and is no more.
        /// </summary>
        private static string SaveInPlace(corel.Document doc)
        {
            if (!HasItsFile(doc))
                throw new InvalidOperationException(
                    "'" + doc.Name + "' has no .cdr file of its own yet. Use save_document_as with a path.");
            var why = PathPolicy.WhyKept(doc.FullFileName);
            if (why != null)
                throw new InvalidOperationException(
                    "'" + doc.FullFileName + "' " + why + ". Use save_document_as with a path " +
                    PathPolicy.Elsewhere() + ".");
            var older = CdrVersion.Older(doc);
            Save(doc);
            PathPolicy.Wrote(doc.FullFileName);
            if (older == null || CdrVersion.Of(doc.FullFileName) == older) return null;
            return "The file was one of CorelDRAW " + CdrVersion.Name(older.Value) + ", which opens it no more: it is this " +
                   "version's now. save_document_as with 'version' writes a copy that it opens.";
        }

        /// <summary>
        /// Save into the document's own file. A failure when CorelDRAW did not, or not the whole of it: that it says in a
        /// window and to no caller.
        /// </summary>
        internal static void Save(corel.Document doc)
        {
            var path = doc.FullFileName;
            var before = ExportTools.Written(path);
            doc.Save();
            if (ExportTools.Written(path) != before) Saved(doc, path);
            else if (doc.Dirty)
                throw new IOException(
                    "CorelDRAW did not save '" + path + "': the file may be read-only, or open in another program. Use " +
                    "save_document_as with another path.");
        }

        /// <summary>Save as a file of its own at a path; a failure when CorelDRAW wrote none there, or a part of one.</summary>
        internal static void SaveTo(corel.Document doc, string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var before = ExportTools.Written(path);
            doc.SaveAs(path, null);
            if (ExportTools.Written(path) == before)
                throw new IOException(
                    "CorelDRAW wrote no file at '" + path + "'" + (before == null ? "" : ": the one there may be " +
                    "read-only, or open in another program") + ".");
            Saved(doc, path);
            PathPolicy.Wrote(path);
        }

        /// <summary>A copy that an older CorelDRAW opens. The document stays its own file, saved or not as it was.</summary>
        private static JsonValue SaveCopy(corel.Document doc, string path, string version)
        {
            var app = CorelBridge.Application;
            var wanted = CdrVersion.Parse(version, app.VersionMajor);
            NotOpen(app, path);
            var options = app.CreateStructSaveAsOptions();
            options.Filter = corel.cdrFilter.cdrCDR;
            options.Range = corel.cdrExportRange.cdrAllPages;
            options.Version = (corel.cdrFileVersion)wanted;
            options.Overwrite = true;
            options.KeepAppearance = true;
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var before = ExportTools.Written(path);
            var changed = doc.Dirty;
            try { doc.SaveAsCopy(path, options); }
            finally { if (doc.Dirty != changed) doc.Dirty = changed; }
            if (ExportTools.Written(path) == before || WholeFile.Is(path, "cdr") == false)
                throw new IOException("CorelDRAW did not write the copy for version " + CdrVersion.Name(wanted) + ".");
            var written = CdrVersion.Of(path);
            if (written > wanted)
                throw new IOException(
                    "CorelDRAW wrote the copy for version " + CdrVersion.Name(written.Value) + ", not " +
                    CdrVersion.Name(wanted) + ".");
            PathPolicy.Wrote(path);
            Log.Info("Wrote a copy for version " + wanted + ": '" + path + "'.");
            return new JsonObject
            {
                ["saved"] = true, ["copy"] = true, ["path"] = path, ["fileVersion"] = CdrVersion.Name(wanted)
            };
        }

        /// <summary>The file just written has the document as it stands, unless a part of it is missing.</summary>
        private static void Saved(corel.Document doc, string path)
        {
            if (!(WholeFile.Is(path, "cdr") ?? !doc.Dirty))
                throw new IOException(
                    "CorelDRAW did not finish saving '" + path + "': what is there may be half a drawing. The disk may " +
                    "be full; use save_document_as with another path.");
            if (doc.Dirty) doc.Dirty = false;
        }

        /// <summary>
        /// Give the numbers of scripts another unit: the drawing is the same, and has nothing more to save than before.
        /// </summary>
        internal static void SetUnit(corel.Document doc, corel.cdrUnit unit)
        {
            var changed = doc.Dirty;
            doc.Unit = unit;
            if (!changed && doc.Dirty) doc.Dirty = false;
        }

        /// <summary>
        /// The document of a file: the one that is open already, with what was drawn in it, or opened now. Nobody has
        /// changed one that has just opened, though a file of an older version may say so.
        /// </summary>
        internal static corel.Document Open(corel.Application app, string path)
        {
            var doc = Find(app, path);
            if (doc != null) return doc;
            if (!File.Exists(path)) throw new FileNotFoundException("There is no file at '" + path + "'.");
            doc = app.OpenDocument(path, 0);
            if (doc == null)
                throw new IOException(
                    "CorelDRAW did not open '" + path + "': it may be damaged, a newer version's, or no drawing.");
            if (doc.Dirty) doc.Dirty = false;
            return doc;
        }

        /// <summary>A copy never goes over the file of a document that is open.</summary>
        internal static void NotOpen(corel.Application app, string path)
        {
            if (Find(app, path) != null)
                throw new ToolArgumentException("'" + path + "' is open in CorelDRAW: give the copy another path.");
        }

        /// <summary>The open document of a file; null when it isn't open.</summary>
        internal static corel.Document Find(corel.Application app, string path)
        {
            for (int i = 1; i <= app.Documents.Count; i++)
            {
                var doc = app.Documents[i];
                if (string.Equals(doc.FullFileName, path, StringComparison.OrdinalIgnoreCase)) return doc;
            }
            return null;
        }

        internal static corel.Document RequireActiveDocument()
        {
            var doc = CorelBridge.Application.ActiveDocument;
            if (doc == null)
                throw new InvalidOperationException("There is no active document. Use create_document or open_document first.");
            return doc;
        }

        internal static corel.cdrUnit ParseUnit(string unit)
        {
            switch ((unit ?? "mm").Trim().ToLowerInvariant())
            {
                case "mm":
                case "millimeter":
                case "millimeters": return corel.cdrUnit.cdrMillimeter;
                case "cm":
                case "centimeter":
                case "centimeters": return corel.cdrUnit.cdrCentimeter;
                case "in":
                case "inch":
                case "inches": return corel.cdrUnit.cdrInch;
                case "px":
                case "pixel":
                case "pixels": return corel.cdrUnit.cdrPixel;
                case "pt":
                case "point":
                case "points": return corel.cdrUnit.cdrPoint;
                default:
                    throw new ToolArgumentException("Unknown unit '" + unit + "'. Use mm, cm, inch, px or pt.");
            }
        }
    }
}
