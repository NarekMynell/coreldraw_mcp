using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using CorelMcp.Config;
using CorelMcp.Corel;
using CorelMcp.Json;
using CorelMcp.Tools;
using corel = Corel.Interop.VGCore;

namespace CorelMcp.Host
{
    /// <summary>
    /// DXF for a cutting table or a CAD program: true size in millimetres and text as its outlines, unless the call says
    /// otherwise. The engine's own export says none of it, and CorelDRAW then picks its unit, its version and its text.
    /// </summary>
    internal static class DxfExport
    {
        /// <summary>What a call names, and the filter's constant for it, whose number the installed CorelDRAW gives.</summary>
        private static readonly (string name, string constant)[] Units =
        {
            ("mm", "dxfMillimeters"), ("cm", "dxfCentimeters"), ("m", "dxfMeters"), ("in", "dxfInches")
        };

        private static readonly (string name, string constant)[] Versions =
            new[] { "14", "2000", "2004", "2007", "2010", "2013", "2018" }
                .Select(year => (year, "dxfVersion" + year)).ToArray();

        /// <summary>Take the place of the engine's export_dxf.</summary>
        public static void Follow(ToolRegistry registry)
        {
            ToolDescriptor tool;
            if (!registry.TryGet("export_dxf", out tool)) return;
            tool.Description =
                "Export the active page (or the chosen shapes) to a DXF file for laser, plasma or plotter cutting and " +
                "CAD: in millimetres at true size, text as curves.";
            tool.InputSchema = Schema.Required(("path", Schema.Str("Destination .dxf file path.")))
                .WithTarget(
                    ("range", Schema.Str("'page' (default), 'all' or 'selection'.")),
                    ("unit", Schema.Str("What one unit of the file is: " + Names(Units) + ". Default mm.")),
                    ("version", Schema.Str("AutoCAD version of the file: " + Names(Versions) + ". Default 2000, which " +
                                           "every cutting program reads.")),
                    ("textAsCurves", Schema.Bool("Write text as its outlines. Default true.")));
            tool.Handler = Export;
        }

        private static JsonValue Export(JsonObject args)
        {
            var path = Path.GetFullPath(PathPolicy.EnsureWritable(ToolArgs.String(args, "path"), "path"));
            var unit = Pick(args, "unit", "mm", Units);
            var version = Pick(args, "version", "2000", Versions);
            var curves = ToolArgs.Bool(args, "textAsCurves", true);
            return CorelBridge.Run<JsonValue>(() =>
            {
                var doc = DocumentTools.RequireActiveDocument();
                var range = ExportTools.ResolveRange(args, out _);
                var before = ExportTools.Written(path);
                string refused = null;
                ExportTools.WithDocumentPreserved(doc, () =>
                {
                    corel.ExportFilter filter = null;
                    try
                    {
                        filter = doc.ExportEx(path, corel.cdrFilter.cdrDXF, range, null, null);
                        Set(filter, "Units", Number(unit.constant));
                        Set(filter, "Version", Number(version.constant));
                        Set(filter, "TextAsCurves", curves);
                        filter.Finish();
                    }
                    catch (Exception ex)
                    {
                        refused = (ex.InnerException ?? ex).Message;
                        Log.Warn("export_dxf with its options failed: " + refused);
                    }
                    finally
                    {
                        // The filter may hold the file for as long as anyone holds the filter.
                        if (filter != null && Marshal.IsComObject(filter)) Marshal.FinalReleaseComObject(filter);
                    }
                });

                if (refused != null || ExportTools.Written(path) == before)
                {
                    // One that failed on its way may have left half a file (never an older whole one: WholeExport).
                    if (ExportTools.Written(path) != before) File.Delete(path);
                    var plain = (JsonObject)ExportTools.ExportVector(doc, path, "dxf", corel.cdrFilter.cdrDXF, range);
                    plain["note"] = "Written with CorelDRAW's own settings, for it did not take the unit, the version " +
                                    "and the text asked for" + (refused == null ? "" : " (" + refused + ")") +
                                    ": measure the file before it is used.";
                    return plain;
                }
                return new JsonObject
                {
                    ["exported"] = true,
                    ["path"] = path,
                    ["bytes"] = new FileInfo(path).Length,
                    ["unit"] = unit.name,
                    ["version"] = version.name,
                    ["textAsCurves"] = curves
                };
            });
        }

        /// <summary>
        /// Set an option of the filter by its name: each filter has its own, beside what the object model knows of all.
        /// </summary>
        private static void Set(object filter, string name, object value)
        {
            filter.GetType().InvokeMember(name, BindingFlags.SetProperty, null, filter, new[] { value });
        }

        private static int Number(string constant)
        {
            var number = ApiIndex.Installed.Value.NumberOf(constant);
            if (number == null) throw new InvalidOperationException("this CorelDRAW has no " + constant);
            return int.Parse(number);
        }

        private static (string name, string constant) Pick(JsonObject args, string argument, string usual,
            (string name, string constant)[] known)
        {
            var said = ToolArgs.String(args, argument, usual).Trim();
            foreach (var one in known)
                if (string.Equals(one.name, said, StringComparison.OrdinalIgnoreCase)) return one;
            throw new ToolArgumentException("'" + argument + "' must be one of " + Names(known) + ".");
        }

        private static string Names(IEnumerable<(string name, string constant)> known)
        {
            return string.Join(", ", known.Select(one => one.name));
        }
    }
}
