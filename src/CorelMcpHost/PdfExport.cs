using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using CorelMcp.Config;
using CorelMcp.Corel;
using CorelMcp.Json;
using CorelMcp.Tools;
using corel = Corel.Interop.VGCore;

namespace CorelMcp.Host
{
    /// <summary>
    /// Every PDF that is exported is read back as a print shop does, and what the shop would call about goes with the
    /// answer; any other PDF is looked at when it is asked for.
    /// </summary>
    internal static class PdfExport
    {
        private static readonly string[] Colors = { "cmyk", "rgb", "gray" };

        /// <summary>Look at what the engine's export_pdf writes, and offer the check of any PDF beside it.</summary>
        public static void Follow(ToolRegistry registry)
        {
            registry.Define(
                "check_pdf",
                "Read a PDF back as a print shop does: pages' size and bleed, whether what reaches the cut line fills the " +
                "bleed, colours by kind and name, fonts not in it, the coarsest picture, thinnest line and most ink, what is " +
                "damaged, and whatever isn't as planned. export_pdf does it to every file it writes. No CorelDRAW is needed.",
                Schema.Required(("path", Schema.Str("The .pdf file."))).WithOptional(
                    ("size", Schema.Str("What a page was planned to measure once it is cut, mm, e.g. \"90x50\", either way round.")),
                    ("bleed", Schema.Number("The bleed that was asked for, mm.")),
                    ("colors", Schema.Str("What all of it should be: cmyk, rgb or gray. Spot colours are told by their names.")),
                    ("dpi", Schema.Number("The fewest dots an inch a picture may have, as large as it is printed.")),
                    ("textAsCurves", Schema.Bool("Whether its text should be curves."))),
                args =>
                {
                    var path = PathPolicy.EnsureAllowed(ToolArgs.String(args, "path"), "path");
                    if (!File.Exists(path)) throw new ToolArgumentException("There is no file at '" + path + "'.");
                    var plan = new PdfPlan
                    {
                        Size = DxfExport.Size(args), Colors = Named(args, "colors", Colors),
                        Curves = ToolArgs.Bool(args, "textAsCurves", false), Dpi = ToolArgs.Number(args, "dpi", 0),
                        Bleed = args.ContainsKey("bleed") ? ToolArgs.Number(args, "bleed") : (double?)null
                    };
                    try { return PdfCheck.Of(path, plan, Looking.ForThisCall()); }
                    catch (InvalidDataException ex)
                    {
                        throw new ToolArgumentException("'" + path + "' can't be read as a PDF: " + ex.Message + ".");
                    }
                });

            foreach (var name in new[] { "export_pdf", "export" })
            {
                ToolDescriptor tool;
                if (!registry.TryGet(name, out tool)) continue;
                var export = tool.Handler;
                tool.Description += name == "export"
                    ? " A pdf is checked as export_pdf does it, which alone takes a bleed, crop marks, a standard and text as curves."
                    : " The file is read back as a print shop does: 'check' in the answer says whether it is clean (size, " +
                      "bleed, colours, fonts), and what to mend in the drawing when it isn't.";
                tool.Handler = args =>
                    name == "export_pdf" || ToolArgs.String(args, "format", "").Trim().TrimStart('.').ToLowerInvariant() == "pdf"
                        ? Export(export, args) : export(args);
            }
        }

        /// <summary>
        /// The export with what the check says of its file. One that can't be read back was still written: that is said,
        /// and no more.
        /// </summary>
        private static JsonValue Export(Func<JsonObject, JsonValue> export, JsonObject args)
        {
            var plan = CorelBridge.Run(() => Plan(args));
            var answer = export(args);
            if (!(answer is JsonObject said) || plan == null) return answer;
            try
            {
                said["check"] = PdfCheck.Of(ToolArgs.String(args, "path"), plan, Looking.ForThisCall());
            }
            catch (Exception ex) when (ex is InvalidDataException || ex is IOException || ex is UnauthorizedAccessException)
            {
                Log.Warn("The PDF was not read back: " + ex.Message);
                said["check"] = new JsonObject
                {
                    ["clean"] = false,
                    ["problems"] = new JsonArray("it could not be read back: " +
                                                 (ex is InvalidDataException ? ex.Message : "another program holds it"))
                };
            }
            return said;
        }

        /// <summary>What the drawing and the call say the file must be; null when nothing is open to be exported.</summary>
        private static PdfPlan Plan(JsonObject args)
        {
            var doc = CorelBridge.Application.ActiveDocument;
            if (doc == null) return null;
            var plan = new PdfPlan
            {
                Curves = ToolArgs.Bool(args, "textAsCurves", false),
                Standard = Named(args, "standard", new[] { "x1a", "x3", "x4" }),
                Colors = Named(args, "colors", Colors.Concat(new[] { "native" }).ToArray())
            };
            if (plan.Colors == "native") plan.Colors = null;
            if (args.ContainsKey("bleed")) plan.Bleed = Units.ToMillimeters(ToolArgs.Number(args, "bleed"), doc);
            plan.Mixed = !ToolArgs.Bool(args, "spotColors", true);
            if (!plan.Mixed) plan.Spots = SpotColors.Of(doc);
            var range = ExportTools.RangeOf(args, "page", "all", "selection");
            plan.Part = range == "selection";
            var pages = plan.Part ? new List<corel.Page>() : ExportTools.Pages(doc, range == "all");
            plan.DrawnWith = spots => CorelBridge.Run(() => DrawnWith(plan.Part ? ShapeTarget.ResolveToShow(args)
                : pages.SelectMany(page => ExportTools.GoingOut(page).SelectMany(layer => ExportTools.On(page, layer))), spots));
            if (plan.Part) return plan;
            plan.Unseen = ExportTools.Unseen(doc, range == "all");
            plan.Drawn = pages.Select(page => (Units.ToMillimeters(page.SizeWidth, doc), Units.ToMillimeters(page.SizeHeight, doc))).ToList();
            plan.Filled = Filled(pages);
            return plan;
        }

        /// <summary>Whether anything goes out of each of these pages; null: nobody knows.</summary>
        private static List<bool> Filled(List<corel.Page> pages)
        {
            try
            {
                return pages.Select(page => ExportTools.GoingOut(page).Any(layer => ExportTools.On(page, layer).Any())).ToList();
            }
            catch (Exception ex)
            {
                Log.Warn("What is on its pages could not be looked through: " + ex.Message);
                return null;
            }
        }

        /// <summary>Which of these spot colours one of the shapes has, in a group or a frame too.</summary>
        private static List<string> DrawnWith(IEnumerable<corel.Shape> shapes, List<string> spots)
        {
            var found = new List<string>();
            try
            {
                foreach (var shape in shapes)
                {
                    if (found.Count == spots.Count) break;
                    foreach (var color in shape.GetColors(0)) // none of its pictures' dots
                        if (color.IsSpot)
                            found.AddRange(spots.Except(found).Where(one => one == color.SpotColorName).ToList());
                }
            }
            catch (Exception ex)
            {
                Log.Warn("What is drawn in spot colours could not be looked through: " + ex.Message);
            }
            return found;
        }

        private static string Named(JsonObject args, string argument, string[] known)
        {
            var said = ToolArgs.String(args, argument, null)?.Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(said)) return null;
            if (known.Contains(said)) return said;
            throw new ToolArgumentException("'" + argument + "' must be one of " + string.Join(", ", known) + ".");
        }
    }
}
