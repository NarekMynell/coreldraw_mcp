using System;
using System.Collections.Generic;
using CorelMcp.Corel;
using CorelMcp.Json;
using CorelMcp.Tools;
using corel = Corel.Interop.VGCore;

namespace CorelMcp.Host
{
    /// <summary>
    /// A page that isn't the active one, looked at or exported in the same call: 'page' names it. It is the active one
    /// while the tool works; the one that was is again afterwards, with what was selected on it.
    /// </summary>
    internal static class OnPage
    {
        /// <summary>The tools that show or write a page and change nothing on it.</summary>
        private static readonly string[] Tools =
        {
            "preview", "export", "export_pdf", "export_png", "export_svg", "export_dxf",
            "list_layers", "list_objects", "list_shapes"
        };

        public static void Follow(ToolRegistry registry)
        {
            foreach (var name in Tools)
            {
                ToolDescriptor tool;
                if (!registry.TryGet(name, out tool)) continue;
                tool.InputSchema.WithOptional(
                    ("page", Schema.Name("Which page, by number or name. Default: the active one, which stays it.")));
                var inner = tool.Handler;
                tool.Handler = args => Run(inner, args);
            }
        }

        private static JsonValue Run(Func<JsonObject, JsonValue> inner, JsonObject args)
        {
            var asked = ToolArgs.String(args, "page", "").Trim();
            if (asked.Length == 0) return inner(args);
            if (ToolArgs.String(args, "range", "").Trim().ToLowerInvariant() == "all")
                throw new ToolArgumentException("'page' names one page and 'range' says all of them: leave one out.");
            var back = CorelBridge.Run(() => Turn(asked));
            try
            {
                return inner(args);
            }
            finally
            {
                if (back != null) CorelBridge.Run(back);
            }
        }

        /// <summary>Make that page the active one. What brings back the one that was, or null when it is the same.</summary>
        private static Action Turn(string asked)
        {
            var doc = DocumentTools.RequireActiveDocument();
            var page = Find(doc, asked);
            var before = doc.ActivePage;
            if (before.Index == page.Index) return null;
            var selected = ShapeTarget.CaptureSelection(doc);
            page.Activate();
            return () =>
            {
                try
                {
                    before.Activate();
                    if (selected.Count > 0) ShapeTarget.RestoreSelection(doc, selected);
                }
                catch (Exception ex)
                {
                    Notes.Add("The page that was active could not be made it again: set_active_page.");
                    Log.Warn("The page before could not be activated: " + ex.Message);
                }
            };
        }

        private static corel.Page Find(corel.Document doc, string asked)
        {
            var names = new List<string>();
            corel.Page named = null;
            for (var i = 1; i <= doc.Pages.Count; i++)
            {
                var page = doc.Pages[i];
                if (asked == i.ToString()) return page;
                names.Add(i + " '" + page.Name + "'");
                if (named == null && string.Equals(page.Name, asked, StringComparison.OrdinalIgnoreCase)) named = page;
            }
            if (named != null) return named;
            throw new ToolArgumentException("There is no page '" + asked + "': the document has " + string.Join(", ", names) + ".");
        }
    }
}
