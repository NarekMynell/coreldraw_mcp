using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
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

        /// <summary>What a file is held to, in both tools that check one.</summary>
        private static readonly (string name, JsonObject property)[] ForTheCheck =
        {
            ("size", Schema.Str("What all of it was planned to measure, mm, e.g. \"600x200\", either way round.")),
            ("pieces", Schema.Integer("How many pieces the table was planned to cut out.")),
            ("holes", Schema.Integer("How many holes were planned in them.")),
            ("thickness", Schema.Number("The plate, mm: then holes, steel and gaps narrower than it are told too.")),
            ("cutLayers", Schema.Str("The layers that are cut, e.g. \"Cut, Holes\"; what lies on others is only counted. " +
                                     "Default: all of them. One the file hasn't is told."))
        };

        /// <summary>Take the place of the engine's export_dxf, and offer the check of any DXF beside it.</summary>
        public static void Follow(ToolRegistry registry)
        {
            registry.Define(
                "check_dxf",
                "Read a DXF back as a cutting table does: its true size, pieces, holes and metres of cut, and what makes a " +
                "table stop or cut wrong: open contours, lines on lines, crossings, text, a wrong unit, middles that fall " +
                "out, what is hidden in it, and whatever isn't as planned. export_dxf does it to every file it writes. No " +
                "CorelDRAW is needed.",
                Schema.Required(("path", Schema.Str("The .dxf file.")))
                    .WithOptional(new[] { ("unit", Schema.Str("What one unit of it should be: " + Names(Units) +
                                                              ". Default mm.")) }.Concat(ForTheCheck).ToArray()),
                args =>
                {
                    var path = PathPolicy.EnsureAllowed(ToolArgs.String(args, "path"), "path");
                    if (!File.Exists(path)) throw new ToolArgumentException("There is no file at '" + path + "'.");
                    var plan = Plan(args);
                    try { return DxfCheck.Of(path, plan, Looking.ForThisCall()); }
                    catch (InvalidDataException ex)
                    {
                        throw new ToolArgumentException("'" + path + "' can't be read as a DXF: " + ex.Message + ".");
                    }
                });

            ToolDescriptor tool;
            if (!registry.TryGet("export_dxf", out tool)) return;
            tool.Description =
                "Export the active page (or the chosen shapes) to a DXF file for laser, plasma or plotter cutting and " +
                "CAD: in millimetres at true size, text as curves. The file is read back as a cutting table does, and held " +
                "to what was planned ('size', 'pieces', 'holes', 'thickness'): 'check' in the answer says whether it is " +
                "clean, and what to mend in the drawing when it isn't.";
            tool.InputSchema = Schema.Required(("path", Schema.Str("Destination .dxf file path.")))
                .WithTarget(
                    ("range", Schema.Str(ExportTools.RangeHelp)),
                    ("unit", Schema.Str("What one unit of the file is: " + Names(Units) + ". Default mm.")),
                    ("version", Schema.Str("AutoCAD version of the file: " + Names(Versions) + ". Default 2000, which " +
                                           "every cutting program reads.")),
                    ("textAsCurves", Schema.Bool("Write text as its outlines. Default true.")))
                .WithOptional(ForTheCheck);
            tool.Handler = Export;

            // Whoever asks export for one gets it by the same way, checked too.
            ToolDescriptor any;
            if (!registry.TryGet("export", out any)) return;
            var others = any.Handler;
            any.Description += " A dxf is written and checked as export_dxf does it, which also takes its unit and plan.";
            any.Handler = args =>
                ToolArgs.String(args, "format", "").Trim().TrimStart('.').ToLowerInvariant() == "dxf" ? Export(args) : others(args);
        }

        /// <summary>What a call says the file must be.</summary>
        private static DxfPlan Plan(JsonObject args)
        {
            var plan = new DxfPlan
            {
                Unit = Pick(args, "unit", "mm", Units).name, Thickness = ToolArgs.Number(args, "thickness", 0),
                Pieces = Planned(args, "pieces"), Holes = Planned(args, "holes")
            };
            if (plan.Thickness < 0 || plan.Thickness > 1000)
                throw new ToolArgumentException("'thickness' must be a plate's, in mm.");
            var layers = ToolArgs.String(args, "cutLayers", null);
            if (!string.IsNullOrWhiteSpace(layers))
                plan.Cut = layers.Split(',').Select(name => name.Trim()).Where(name => name.Length > 0).ToArray();
            plan.Size = Size(args);
            return plan;
        }

        /// <summary>What a call says the whole measures, mm; null when it says nothing of it.</summary>
        internal static (double width, double height)? Size(JsonObject args)
        {
            var size = ToolArgs.String(args, "size", null);
            if (string.IsNullOrWhiteSpace(size)) return null;
            var said = Regex.Match(size, @"^\s*(\d+(?:\.\d+)?)\s*[xX×*]\s*(\d+(?:\.\d+)?)\s*(?:mm)?\s*$");
            if (!said.Success) throw new ToolArgumentException("'size' must be two lengths in mm, such as 600x200.");
            double Length(int group) => double.Parse(said.Groups[group].Value, CultureInfo.InvariantCulture);
            return (Length(1), Length(2));
        }

        private static int? Planned(JsonObject args, string argument)
        {
            if (!args.ContainsKey(argument)) return null;
            var number = ToolArgs.Int(args, argument, 0);
            if (number < 0) throw new ToolArgumentException("'" + argument + "' must be how many there are.");
            return number;
        }

        /// <summary>
        /// The export with what the check says of its file. One that can't be read back was still written: that is said,
        /// and no more.
        /// </summary>
        private static JsonValue Export(JsonObject args)
        {
            var path = Path.GetFullPath(PathPolicy.EnsureWritable(ToolArgs.String(args, "path"), "path"));
            var plan = Plan(args);
            var said = Write(args, path, size => plan.Drawn = size);
            try
            {
                said["check"] = DxfCheck.Of(path, plan, Looking.ForThisCall());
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
            return CorelBridge.Run(() => ExportTools.Ranged(args, DocumentTools.RequireActiveDocument(), (range, selection) =>
            {
                var doc = DocumentTools.RequireActiveDocument();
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
            }));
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
