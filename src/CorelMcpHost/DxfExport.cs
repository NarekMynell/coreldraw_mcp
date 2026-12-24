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
    /// Every file is read back as a table does, and what it would stumble over goes with the answer.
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

        /// <summary>What the check of a file may be told, in both tools that make it.</summary>
        private static readonly (string name, JsonObject property)[] ForTheCheck =
        {
            ("thickness", Schema.Number("The plate, mm: then holes and webs narrower than it are told too.")),
            ("cutLayers", Schema.Str("The layers that are cut, e.g. \"Cut, Holes\"; what lies on others is only counted. " +
                                     "Default: all of them."))
        };

        /// <summary>Take the place of the engine's export_dxf, and offer the check of any DXF beside it.</summary>
        public static void Follow(ToolRegistry registry)
        {
            registry.Define(
                "check_dxf",
                "Read a DXF back as a cutting table does: its true size, pieces, holes and metres of cut, and what makes a " +
                "table stop or cut wrong: open contours, lines on lines, crossings, text, a wrong unit, middles that fall " +
                "out. export_dxf does it to every file it writes. No CorelDRAW is needed.",
                Schema.Required(("path", Schema.Str("The .dxf file.")))
                    .WithOptional(new[] { ("unit", Schema.Str("What one unit of it should be: " + Names(Units) +
                                                              ". Default mm.")) }.Concat(ForTheCheck).ToArray()),
                args =>
                {
                    var path = PathPolicy.EnsureAllowed(ToolArgs.String(args, "path"), "path");
                    if (!File.Exists(path)) throw new ToolArgumentException("There is no file at '" + path + "'.");
                    try { return Check(args, path, Pick(args, "unit", "mm", Units).name, null); }
                    catch (InvalidDataException ex)
                    {
                        throw new ToolArgumentException("'" + path + "' can't be read as a DXF: " + ex.Message + ".");
                    }
                });

            ToolDescriptor tool;
            if (!registry.TryGet("export_dxf", out tool)) return;
            tool.Description =
                "Export the active page (or the chosen shapes) to a DXF file for laser, plasma or plotter cutting and " +
                "CAD: in millimetres at true size, text as curves. The file is read back as a cutting table does: " +
                "'check' in the answer says whether it is clean, and what to mend in the drawing when it isn't.";
            tool.InputSchema = Schema.Required(("path", Schema.Str("Destination .dxf file path.")))
                .WithTarget(
                    ("range", Schema.Str("'page' (default), 'all' or 'selection'.")),
                    ("unit", Schema.Str("What one unit of the file is: " + Names(Units) + ". Default mm.")),
                    ("version", Schema.Str("AutoCAD version of the file: " + Names(Versions) + ". Default 2000, which " +
                                           "every cutting program reads.")),
                    ("textAsCurves", Schema.Bool("Write text as its outlines. Default true.")))
                .WithOptional(ForTheCheck);
            tool.Handler = Export;
        }

        /// <summary>The check with what a call says of the file.</summary>
        private static JsonObject Check(JsonObject args, string path, string unit, (double width, double height)? drawn)
        {
            var thickness = ToolArgs.Number(args, "thickness", 0);
            if (thickness < 0 || thickness > 1000) throw new ToolArgumentException("'thickness' must be a plate's, in mm.");
            var layers = ToolArgs.String(args, "cutLayers", null);
            return DxfCheck.Of(path, unit, thickness, string.IsNullOrWhiteSpace(layers) ? null
                : layers.Split(',').Select(name => name.Trim()).Where(name => name.Length > 0).ToArray(), drawn);
        }

        /// <summary>
        /// The export with what the check says of its file. One that can't be read back was still written: that is said,
        /// and no more.
        /// </summary>
        private static JsonValue Export(JsonObject args)
        {
            var path = Path.GetFullPath(PathPolicy.EnsureWritable(ToolArgs.String(args, "path"), "path"));
            (double width, double height)? drawn = null;
            var said = Write(args, path, size => drawn = size);
            try
            {
                said["check"] = Check(args, path, Pick(args, "unit", "mm", Units).name, drawn);
            }
            catch (Exception ex) when (ex is InvalidDataException || ex is IOException || ex is UnauthorizedAccessException)
            {
                Log.Warn("The DXF was not read back: " + ex.Message);
                said["check"] = new JsonObject
                {
                    ["clean"] = false,
                    ["problems"] = new JsonArray("it could not be read back: " +
                                                 (ex is InvalidDataException ? ex.Message : "another program holds it"))
                };
            }
            return said;
        }

        private static JsonObject Write(JsonObject args, string path, Action<(double width, double height)?> measured)
        {
            var unit = Pick(args, "unit", "mm", Units);
            var version = Pick(args, "version", "2000", Versions);
            var curves = ToolArgs.Bool(args, "textAsCurves", true);
            return CorelBridge.Run(() =>
            {
                var doc = DocumentTools.RequireActiveDocument();
                var range = ExportTools.ResolveRange(args, out var selection);
                measured(Drawn(doc, range, selection));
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
                        // A fill is no line to cut along: without this it goes out as a hatch.
                        try { Set(filter, "FillUnmapped", false); }
                        catch (Exception ex) { Log.Info("DXF fills are as CorelDRAW has them: " + ex.Message); }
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

        /// <summary>What goes out measures so, in mm; null when that can't be told.</summary>
        private static (double width, double height)? Drawn(corel.Document doc, corel.cdrExportRange range,
            List<corel.Shape> selection)
        {
            if (range == corel.cdrExportRange.cdrAllPages) return null;
            try
            {
                var shapes = selection;
                if (shapes == null)
                {
                    shapes = new List<corel.Shape>();
                    foreach (corel.Layer layer in doc.ActivePage.Layers)
                        if (layer.Visible && layer.Printable)
                            foreach (corel.Shape shape in layer.Shapes)
                                if (shape.Type != corel.cdrShapeType.cdrGuidelineShape) shapes.Add(shape);
                }
                return shapes.Count == 0 ? ((double, double)?)null : ExportTools.SelectionSizeMm(shapes, doc);
            }
            catch (Exception ex)
            {
                Log.Warn("What is drawn could not be measured: " + ex.Message);
                return null;
            }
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
