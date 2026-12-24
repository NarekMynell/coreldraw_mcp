using System;
using System.Collections.Generic;
using CorelMcp.Config;
using CorelMcp.Corel;
using CorelMcp.Host;
using CorelMcp.Json;

namespace CorelMcp.Tools
{
    /// <summary>
    /// The tools this server has beside the engine's: code and the object model for whoever draws, the state of the
    /// server, and what the Opus app needs. It takes the place of the add-on's own ServerTools, which speak of its
    /// HTTP endpoint.
    /// </summary>
    public static class ServerTools
    {
        /// <summary>The longest code may run, unless the call says otherwise, and at most.</summary>
        private const int UsualSeconds = 120;
        private const int MostSeconds = 900;

        /// <summary>The most steps one call takes back.</summary>
        private const int MostUndone = 50;

        public static void Register(ToolRegistry registry)
        {
            if (HostContext.Settings.Code)
                registry.Define(
                    "run_code",
                    "Run C# in CorelDRAW's object model: whatever CorelDRAW can do, in one call and one undo step. In " +
                    "scope: app, doc, page, layer (the active ones), print(value), Spot(\"CutContour\") for a spot colour by " +
                    "its name (and how one looks that no palette has: Spot(\"Dieline\", \"0,100,0,0\")), Barcode(text, x, y, " +
                    "width) for a QR code (create_barcode tells the rest), every type and every " +
                    "constant by its bare name (cdrPDF). Give statements, with 'return' for what you want back (an anonymous " +
                    "object, a list, shapes), or one expression. Collections count from 1 and need a type: " +
                    "foreach (Shape s in layer.Shapes), .Cast<Shape>().",
                    Schema.Required(("code", Schema.Str(
                        "E.g. var r = layer.CreateRectangle2(10, 10, 80, 40); " +
                        "r.Fill.ApplyUniformFill(app.CreateCMYKColor(0, 60, 100, 0)); return r;")))
                        .WithOptional(("seconds", Schema.Integer(
                            "Time limit. Default " + UsualSeconds + ", at most " + MostSeconds + "."))),
                    args =>
                    {
                        var seconds = ToolArgs.Int(args, "seconds", UsualSeconds);
                        if (seconds < 1 || seconds > MostSeconds)
                            throw new ToolArgumentException("'seconds' must be between 1 and " + MostSeconds + ".");
                        return ScriptRunner.Run(ToolArgs.String(args, "code"), TimeSpan.FromSeconds(seconds));
                    });

            registry.Define(
                "search_api",
                "Look something up in the object model of the installed CorelDRAW, offline: a type (Layer: all its " +
                "members), a member (Shape.CreateDropShadow: its signature, Corel's line about it and the constants it " +
                "takes), a constant's type (cdrFilter), or words (fit text path).",
                Schema.Required(("query", Schema.Str("A type, Type.Member, or words."))),
                args => ApiIndex.Installed.Value.Search(ToolArgs.String(args, "query")));

            Fonts.Register(registry);
            Barcode.Register(registry);

            registry.Define(
                "undo",
                "Take back the last step, as Ctrl+Z does. One run_code or one batch is one step; another tool may be " +
                "several, so look with preview.",
                Schema.Object(new JsonObject())
                      .WithOptional(("steps", Schema.Integer("How many. Default 1, at most " + MostUndone + "."))),
                args =>
                {
                    var steps = ToolArgs.Int(args, "steps", 1);
                    if (steps < 1 || steps > MostUndone)
                        throw new ToolArgumentException("'steps' must be between 1 and " + MostUndone + ".");
                    return CorelBridge.Run<JsonValue>(() =>
                    {
                        var doc = DocumentTools.RequireActiveDocument();
                        doc.Undo(steps);
                        return new JsonObject
                        {
                            ["steps"] = steps, ["shapesOnPage"] = doc.ActivePage.Shapes.Count
                        };
                    });
                });
            registry.TryGet("undo", out var undo);
            undo.NotInBatch = "a batch is a step of its own, still open";

            registry.Define(
                "server_status",
                "The server's version and settings, and which CorelDRAW it works in, if any yet.",
                Schema.Object(new JsonObject()),
                args => Status(registry));

            registry.Define(
                "server_log",
                "The server's last log lines: every call with how long it took, and what failed.",
                Schema.Object(new JsonObject())
                      .WithOptional(("lines", Schema.Integer("How many. Default 50."))),
                args =>
                {
                    var all = Log.Snapshot();
                    var count = Math.Max(1, Math.Min(ToolArgs.Int(args, "lines", 50), all.Length));
                    return string.Join("\n", all, all.Length - count, count);
                });

            if (HostContext.Settings.Keeper) RegisterKeeper(registry);
        }

        /// <summary>What the program that keeps a CorelDRAW for its work asks of it; no model sees these.</summary>
        private static void RegisterKeeper(ToolRegistry registry)
        {
            registry.Define(
                "start_coreldraw",
                "Attach to the CorelDRAW on this desktop, or start one.",
                Schema.Object(new JsonObject()),
                args => CorelBridge.Run<JsonValue>(() => Status(registry)));

            registry.Define(
                "save_documents",
                "Save every document that has changed: one of the folder's into its file, any other as a new file there.",
                Schema.Required(("folder", Schema.Str("The folder of the work."))),
                args =>
                {
                    var folder = PathPolicy.EnsureAllowed(ToolArgs.String(args, "folder"), "folder");
                    if (!CorelConnection.AnyHere()) return Unsaved.Nothing();
                    return CorelBridge.Run<JsonValue>(() => Unsaved.Save(CorelBridge.Application, folder));
                });

            registry.Define(
                "export_web_pdf",
                "Write a document as a PDF to be looked at on a screen: every page, in screen colours, text as curves.",
                Schema.Required(("path", Schema.Str("The PDF to write.")))
                      .WithOptional(("document", Schema.Str("The document's file. Default: the active document."))),
                args =>
                {
                    var path = PathPolicy.EnsureAllowed(ToolArgs.String(args, "path"), "path");
                    var document = ToolArgs.String(args, "document", null);
                    if (document != null) document = PathPolicy.EnsureAllowed(document, "document");
                    return CorelBridge.Run<JsonValue>(() => WebPdf.Write(CorelBridge.Application, document, path));
                });

            registry.Define(
                "end_coreldraw",
                "End the CorelDRAW it keeps. What is not saved is lost: save_documents comes first.",
                Schema.Object(new JsonObject()),
                args =>
                {
                    var lost = new List<string>();
                    if (HostContext.Connection.Pid != 0 && CorelConnection.AnyHere())
                        CorelBridge.Run(() => lost.AddRange(HostContext.Connection.End()));
                    return new JsonObject { ["lost"] = Strings(lost) };
                });
        }

        private static JsonArray Strings(IEnumerable<string> values)
        {
            var array = new JsonArray();
            foreach (var value in values) array.Add(value);
            return array;
        }

        internal static JsonObject Status(ToolRegistry registry)
        {
            var settings = HostContext.Settings;
            var pid = HostContext.Connection.Pid;
            var program = CorelInstall.ProgramPath(CorelInstall.ProgId);
            var json = new JsonObject
            {
                ["server"] = HostContext.Version,
                ["builtFor"] = CorelInstall.ProgId,
                ["installed"] = program != null,
                ["version"] = program == null ? null : CorelInstall.VersionOf(program),
                ["attached"] = pid != 0,
                ["background"] = settings.Background,
                ["code"] = settings.Code,
                ["allowedRoots"] = Strings(settings.AllowedRoots),
                ["readOnly"] = Strings(settings.ReadOnly),
                ["folder"] = settings.Folder,
                ["tools"] = registry.List().Count,
                ["log"] = Log.CurrentPath
            };
            if (pid == 0) return json;
            json["pid"] = pid;
            json["startedHere"] = HostContext.Connection.Started;
            if (HostContext.Connection.Told.Length > 0) json["notices"] = Strings(HostContext.Connection.Told);
            var dialog = HostContext.Connection.Question();
            if (dialog != null) json["dialog"] = dialog.Text;
            return json;
        }
    }
}
