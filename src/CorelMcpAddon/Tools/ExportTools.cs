using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using CorelMcp.Config;
using CorelMcp.Json;
using CorelMcp.Corel;
using corel = Corel.Interop.VGCore;

namespace CorelMcp.Tools
{
    /// <summary>Export tools: one generic exporter plus per-format shortcuts.</summary>
    public static class ExportTools
    {
        private static readonly TimeSpan Tick = TimeSpan.FromMilliseconds(20);

        /// <summary>
        /// Supported "format" values, mapped to a CorelDRAW filter and to raster/vector. A filter goes by its name: an
        /// older CorelDRAW has no WebP, and offers none then.
        /// </summary>
        private static readonly Dictionary<string, (corel.cdrFilter filter, bool raster)> Formats = Known(
            ("eps", "cdrEPS", false), ("ai", "cdrAI", false), ("pdf", "cdrPDF", false), ("svg", "cdrSVG", false),
            ("svgz", "cdrSVGZ", false), ("dxf", "cdrDXF", false), ("plt", "cdrHPGL", false), ("wmf", "cdrWMF", false),
            ("emf", "cdrEMF", false),
            ("png", "cdrPNG", true), ("jpg", "cdrJPEG", true), ("jpeg", "cdrJPEG", true), ("tif", "cdrTIFF", true),
            ("tiff", "cdrTIFF", true), ("gif", "cdrGIF", true), ("bmp", "cdrBMP", true), ("webp", "cdrWEBP", true),
            ("psd", "cdrPSD", true), ("pcx", "cdrPCX", true), ("tga", "cdrTGA", true));

        private static readonly string FormatList =
            string.Join(", ", Formats.Where(one => !one.Value.raster).Select(one => one.Key)) + " (vector); " +
            string.Join(", ", Formats.Where(one => one.Value.raster && one.Key != "jpeg" && one.Key != "tif")
                .Select(one => one.Key)) + " (raster)";

        /// <summary>What a picture's colours may be, and the formats that hold them; null: every one.</summary>
        private static readonly (string name, corel.cdrImageType type, string[] formats)[] PictureColors =
        {
            ("rgb", corel.cdrImageType.cdrRGBColorImage, null),
            ("cmyk", corel.cdrImageType.cdrCMYKColorImage, new[] { "tiff", "tif", "jpg", "jpeg", "psd" }),
            ("gray", corel.cdrImageType.cdrGrayscaleImage, null),
            ("bw", corel.cdrImageType.cdrBlackAndWhiteImage, new[] { "png", "tiff", "tif", "gif", "bmp", "pcx", "psd" })
        };

        /// <summary>What a PDF's colours may be, and its versions for print shops, each by CorelDRAW's constant.</summary>
        private static readonly (string name, string constant)[] PdfColors =
        {
            ("native", "pdfNative"), ("rgb", "pdfRGB"), ("cmyk", "pdfCMYK"), ("gray", "pdfGrayscale")
        };

        private static readonly (string name, string constant)[] PdfStandards =
        {
            ("x1a", "pdfVersionPDFX1a"), ("x3", "pdfVersionPDFX3"), ("x4", "pdfVersionPDFX4")
        };

        private static Dictionary<string, (corel.cdrFilter filter, bool raster)> Known(
            params (string format, string filter, bool raster)[] all)
        {
            var known = new Dictionary<string, (corel.cdrFilter, bool)>(StringComparer.OrdinalIgnoreCase);
            foreach (var one in all)
            {
                corel.cdrFilter filter;
                if (Enum.TryParse(one.filter, out filter)) known[one.format] = (filter, one.raster);
            }
            return known;
        }

        public static void Register(ToolRegistry registry)
        {
            registry.Define(
                "export_pdf",
                "Publish the active page (or every one, or the chosen shapes) to a PDF file. What the call " +
                "doesn't name is as in the document's own PDF settings, which stay as they are.",
                Schema.Required(("path", Schema.Str("Destination .pdf file path.")))
                      .WithTarget(
                          ("range", Schema.Str(RangeHelp)),
                          ("colors", Schema.Str("native (each as it is drawn), rgb, cmyk or gray.")),
                          ("bleed", Schema.Number(
                              "How far round the page the PDF goes on, in document units; what is drawn there fills it. " +
                              "0: none.")),
                          ("cropMarks", Schema.Bool("Marks where the page is cut.")),
                          ("textAsCurves", Schema.Bool(
                              "Text as its outlines in the PDF, for a printer without the fonts; the drawing keeps its " +
                              "text.")),
                          ("dpi", Schema.Integer("The most its pictures keep: finer ones are brought down to this.")),
                          ("spotColors", Schema.Bool("Spot colours stay inks of their own (default); false mixes them of the others.")),
                          ("standard", Schema.Str("PDF/X a print shop asks for: x1a, x3 or x4."))),
                args =>
                {
                    var path = PathPolicy.EnsureWritable(ToolArgs.String(args, "path"), "path");
                    return CorelBridge.Run<JsonValue>(() => PublishPdf(args, path));
                });

            registry.Define(
                "export",
                "Export the active page (or the chosen shapes) to any supported file format. " +
                "Raster formats need an explicit size: pass 'dpi', or 'width'/'height'. " +
                "Supported formats: " + FormatList + ".",
                Schema.Required(
                    ("path", Schema.Str("Full path of the file to write; must stay inside AllowedRoots when that is set.")),
                    ("format", Schema.Str("File format without the leading dot, e.g. eps, pdf, svg, dxf, png, jpg.")))
                      .WithTarget(
                          ("range", Schema.Str(RangeHelp)),
                          ("dpi", Schema.Integer("Raster resolution in dots per inch.")),
                          ("width", Schema.Integer("Output width in pixels; overrides 'dpi'.")),
                          ("height", Schema.Integer("Output height in pixels; overrides 'dpi'.")),
                          ("colors", Schema.Str(
                              "A raster file's colours: rgb (default), cmyk (tiff, jpg, psd), gray or bw (black and " +
                              "white, no grey between).")),
                          ("transparent", Schema.Bool("Transparent background (alpha). Default false.")),
                          ("antiAliasing", Schema.Str("none, normal (default) or supersampling.")),
                          ("dithered", Schema.Bool("Dither the output. Default false.")),
                          ("colorProfile", Schema.Bool("Use the colour profile. Default true.")),
                          ("maintainLayers", Schema.Bool("Keep layers as separate objects. Default true.")),
                          ("compression", Schema.Str("none, zip (default) or lzw."))),
                args =>
                {
                    var path = PathPolicy.EnsureWritable(ToolArgs.String(args, "path"), "path");
                    var format = ToolArgs.String(args, "format").Trim().TrimStart('.').ToLowerInvariant();
                    (corel.cdrFilter filter, bool raster) entry;
                    if (!Formats.TryGetValue(format, out entry))
                        throw new ToolArgumentException(
                            "Unsupported format '" + format + "'. Supported: " + FormatList + ".");

                    return CorelBridge.Run<JsonValue>(() =>
                    {
                        // PDF goes through the publisher, not the generic Export filter: the PDF
                        // filter writes the file but then raises E_FAIL, and selection publishing
                        // is only available through PublishToPDF's settings.
                        if (format == "pdf") return PublishPdf(args, path);

                        var doc = DocumentTools.RequireActiveDocument();
                        return Ranged(args, doc, (range, selection) => entry.raster
                            ? ExportRaster(args, path, format, entry.filter, doc, range, selection)
                            : ExportVector(doc, path, format, entry.filter, range));
                    });
                });

            registry.Define(
                "export_png",
                "Export the active page (or the chosen shapes) to a PNG file. " +
                "Needs an explicit size: pass 'dpi', or 'width'/'height'.",
                Schema.Required(("path", Schema.Str("Destination .png file path.")))
                      .WithTarget(
                          ("range", Schema.Str(RangeHelp)),
                          ("dpi", Schema.Integer("Raster resolution in dots per inch.")),
                          ("width", Schema.Integer("Output width in pixels; overrides 'dpi'.")),
                          ("height", Schema.Integer("Output height in pixels; overrides 'dpi'.")),
                          ("colors", Schema.Str("rgb (default), gray or bw (black and white, no grey between).")),
                          ("transparent", Schema.Bool("Transparent background (alpha). Default false.")),
                          ("antiAliasing", Schema.Str("none, normal (default) or supersampling.")),
                          ("dithered", Schema.Bool("Dither the output. Default false.")),
                          ("colorProfile", Schema.Bool("Use the colour profile. Default true.")),
                          ("maintainLayers", Schema.Bool("Keep layers as separate objects. Default true.")),
                          ("compression", Schema.Str("none, zip (default) or lzw."))),
                args =>
                {
                    var path = PathPolicy.EnsureWritable(ToolArgs.String(args, "path"), "path");
                    return CorelBridge.Run<JsonValue>(() =>
                    {
                        var doc = DocumentTools.RequireActiveDocument();
                        return Ranged(args, doc, (range, selection) =>
                            ExportRaster(args, path, "png", corel.cdrFilter.cdrPNG, doc, range, selection));
                    });
                });

            registry.Define(
                "export_svg",
                "Export the active page (or the chosen shapes) to an SVG file.",
                Schema.Required(("path", Schema.Str("Destination .svg file path.")))
                      .WithTarget(("range", Schema.Str(RangeHelp))),
                args => VectorShortcut(args, "svg", corel.cdrFilter.cdrSVG));

            registry.Define(
                "export_dxf",
                "Export the active page (or the chosen shapes) to a DXF file (for laser cutting / CAD).",
                Schema.Required(("path", Schema.Str("Destination .dxf file path.")))
                      .WithTarget(("range", Schema.Str(RangeHelp))),
                args => VectorShortcut(args, "dxf", corel.cdrFilter.cdrDXF));
        }

        private static JsonValue VectorShortcut(JsonObject args, string format, corel.cdrFilter filter)
        {
            var path = PathPolicy.EnsureWritable(ToolArgs.String(args, "path"), "path");
            return CorelBridge.Run<JsonValue>(() =>
            {
                var doc = DocumentTools.RequireActiveDocument();
                return Ranged(args, doc, (range, _) => ExportVector(doc, path, format, filter, range));
            });
        }

        internal static JsonValue ExportVector(corel.Document doc, string path, string format,
            corel.cdrFilter filter, corel.cdrExportRange range)
        {
            var full = FullPath(path);
            var before = Before(full);
            WithDocumentPreserved(doc, () => doc.Export(full, filter, range, null, null));
            if (Written(full) == before)
                throw new InvalidOperationException("Export produced no file at '" + full + "'.");
            return Done(path, format);
        }

        /// <summary>Publish the active document/selection to PDF (the working PDF path).</summary>
        private static JsonValue PublishPdf(JsonObject args, string path)
        {
            var doc = DocumentTools.RequireActiveDocument();
            // Publishing to PDF ignores the active page unless PublishRange is set explicitly:
            // left alone, CorelDRAW quietly publishes the whole document. cdrExportRange and
            // pdfExportRange share their numeric values (whole 0 / page 1 / selection 2).
            return Ranged(args, doc, (range, _) =>
                Publish(doc, path, (corel.pdfExportRange)(int)range, PdfOptions(args, doc), SpotOptions(args)));
        }

        /// <summary>
        /// Spot colours are inks of their own in the file, for a press or a plotter looks for them by their names, or are
        /// mixed of the others when the call wants it. Not every CorelDRAW has all three settings; what came of them is
        /// seen in the file.
        /// </summary>
        private static List<(string name, object value)> SpotOptions(JsonObject args)
        {
            var stay = ToolArgs.Bool(args, "spotColors", true);
            var colors = ToolArgs.String(args, "colors", "").Trim().ToLowerInvariant();
            var mixed = colors == "rgb" ? "pdfSpotAsRGB" : colors == "gray" ? "pdfSpotAsGray" : "pdfSpotAsCMYK";
            return new List<(string name, object value)>
            {
                ("SpotColors", stay), ("ConvertSpotColors", !stay), ("OutputSpotColorsAs", stay ? "pdfSpotAsSpot" : mixed)
            };
        }

        /// <summary>The PDF settings a call names.</summary>
        private static List<(string name, object value)> PdfOptions(JsonObject args, corel.Document doc)
        {
            var options = new List<(string name, object value)>();
            if (args.ContainsKey("colors")) options.Add(("ColorMode", Constant(args, "colors", PdfColors)));
            if (args.ContainsKey("bleed"))
            {
                var bleed = Units.ToMillimeters(ToolArgs.Number(args, "bleed"), doc);
                if (bleed < 0 || bleed > 1000) throw new ToolArgumentException("'bleed' must be between 0 and 1 m.");
                options.Add(("IncludeBleed", bleed > 0));
                if (bleed > 0) options.Add(("Bleed", (int)Math.Round(bleed * 10000))); // in tenths of a micron
            }
            foreach (var one in new[] { ("cropMarks", "CropMarks"), ("textAsCurves", "TextAsCurves") })
                if (args.ContainsKey(one.Item1)) options.Add((one.Item2, ToolArgs.Bool(args, one.Item1, false)));
            var dpi = ToolArgs.Int(args, "dpi", 0);
            if (dpi != 0)
            {
                if (dpi < 18 || dpi > 2400) throw new ToolArgumentException("'dpi' must be between 18 and 2400.");
                options.AddRange(new (string, object)[]
                {
                    ("DownsampleColor", true), ("DownsampleGray", true), ("ColorResolution", dpi), ("GrayResolution", dpi)
                });
            }
            if (args.ContainsKey("standard")) options.Add(("pdfVersion", Constant(args, "standard", PdfStandards)));
            return options;
        }

        private static string Constant(JsonObject args, string argument, (string name, string constant)[] known)
        {
            var said = ToolArgs.String(args, argument, "").Trim();
            foreach (var one in known)
                if (string.Equals(one.name, said, StringComparison.OrdinalIgnoreCase)) return one.constant;
            throw new ToolArgumentException(
                "'" + argument + "' must be one of " + string.Join(", ", known.Select(one => one.name)) + ".");
        }

        /// <summary>Publish every page of a document to one PDF.</summary>
        internal static JsonValue PublishAll(corel.Document doc, string path)
        {
            var none = new List<(string name, object value)>();
            return Publish(doc, path, corel.pdfExportRange.pdfWholeDocument, none, none);
        }

        private static JsonValue Publish(corel.Document doc, string path, corel.pdfExportRange publish,
            List<(string name, object value)> must, List<(string name, object value)> may)
        {
            var full = FullPath(path);
            var before = Before(full);
            must = must.Concat(new (string, object)[] { ("PublishRange", publish) }).ToList();
            WithDocumentPreserved(doc, () => PdfSettings.With(doc, must, may, () => doc.PublishToPDF(path)));

            if (Written(full) == before)
                throw new InvalidOperationException("PDF export produced no file at '" + full + "'.");
            return Done(path, "pdf");
        }

        /// <summary>
        /// Raster export. A size is mandatory: falling back to CorelDRAW's own raster default is
        /// not an option because that default can be enormous (observed: 72 000 x 42 000 px for an
        /// A4 page), which pegs the CPU and hangs CorelDRAW.
        /// </summary>
        private static JsonValue ExportRaster(JsonObject args, string path, string format,
            corel.cdrFilter filter, corel.Document doc, corel.cdrExportRange range, List<corel.Shape> selection)
        {
            var dpi = ToolArgs.Int(args, "dpi", 0);
            if (dpi != 0 && (dpi < 18 || dpi > 1200))
                throw new ToolArgumentException("'dpi' must be between 18 and 1200.");
            var requestedWidth = ToolArgs.Int(args, "width", 0);
            var requestedHeight = ToolArgs.Int(args, "height", 0);
            if ((requestedWidth > 0) != (requestedHeight > 0))
                throw new ToolArgumentException("Give both 'width' and 'height', or neither.");

            int widthPx, heightPx;
            if (requestedWidth > 0)
            {
                widthPx = requestedWidth;
                heightPx = requestedHeight;
            }
            else if (dpi > 0)
            {
                double widthMm, heightMm;
                if (selection != null)
                {
                    var size = SelectionSizeMm(selection, doc);
                    widthMm = size.widthMm;
                    heightMm = size.heightMm;
                }
                else
                {
                    var page = doc.ActivePage;
                    if (page == null) throw new InvalidOperationException("The active document has no active page.");
                    widthMm = Units.ToMillimeters(page.SizeWidth, doc);
                    heightMm = Units.ToMillimeters(page.SizeHeight, doc);
                }
                widthPx = Math.Max(1, (int)Math.Round(widthMm / Units.MmPerInch * dpi));
                heightPx = Math.Max(1, (int)Math.Round(heightMm / Units.MmPerInch * dpi));
            }
            else
            {
                throw new ToolArgumentException(
                    "Raster export needs a size: pass 'dpi', or 'width'/'height'.");
            }

            var colors = ParseColors(ToolArgs.String(args, "colors", "rgb"), format);
            var antiAliasing = ParseAntiAliasing(ToolArgs.String(args, "antiAliasing", "normal"));
            var compression = ParseCompression(ToolArgs.String(args, "compression", "zip"));
            var dithered = ToolArgs.Bool(args, "dithered", false);
            var transparent = ToolArgs.Bool(args, "transparent", false);
            var colorProfile = ToolArgs.Bool(args, "colorProfile", true);
            var maintainLayers = ToolArgs.Bool(args, "maintainLayers", true);

            Log.Info("export " + format + ": " + widthPx + "x" + heightPx + " px" +
                     (dpi > 0 ? " at " + dpi + " dpi" : "") +
                     (selection != null ? " (selection)" : " (page)") + ".");

            WriteRaster(doc, path, filter, range, widthPx, heightPx, dpi, colors, antiAliasing,
                dithered, transparent, colorProfile, maintainLayers, compression);
            return Done(path, format);
        }

        /// <summary>
        /// The raster render itself, shared with the preview tool: write one image and fail when
        /// CorelDRAW produces no file. Runs on the CorelDRAW thread.
        /// </summary>
        internal static void WriteRaster(corel.Document doc, string path, corel.cdrFilter filter,
            corel.cdrExportRange range, int widthPx, int heightPx, int dpi, corel.cdrImageType colors,
            corel.cdrAntiAliasingType antiAliasing, bool dithered, bool transparent,
            bool colorProfile, bool maintainLayers, corel.cdrCompressionType compression)
        {
            var full = FullPath(path);
            var wrote = false;

            WithDocumentPreserved(doc, () => wrote = TryRasterExport(doc, full, filter, range, widthPx, heightPx, dpi,
                colors, antiAliasing, dithered, transparent, colorProfile, maintainLayers, compression));

            if (!wrote)
                throw new InvalidOperationException(
                    range == corel.cdrExportRange.cdrCurrentPage && doc.ActivePage.Shapes.Count == 0
                        ? "The page is empty: CorelDRAW makes no picture of an empty page."
                        : "Export produced no file at '" + full + "' (tried Export, ExportEx and ExportBitmap).");
        }

        internal const string RangeHelp =
            "'page' (the active one), 'all' (every page) or 'selection' (what is selected). Default: the shapes the call " +
            "names, all of a layer when it names only that, else the page.";

        /// <summary>
        /// What a call wants: what its "range" says; without one the shapes it names, else the page. One that names
        /// shapes and another range too asks for two things, and gets neither.
        /// </summary>
        internal static string RangeOf(JsonObject args, params string[] known)
        {
            var named = ShapeTarget.IsNamed(args);
            var value = ToolArgs.String(args, "range", named ? "selection" : "page").Trim().ToLowerInvariant();
            if (!known.Contains(value))
                throw new ToolArgumentException("'range' must be '" + string.Join("', '", known.Take(known.Length - 1)) +
                                                "' or '" + known.Last() + "'.");
            if (named && value != "selection")
                throw new ToolArgumentException(
                    "'range' is '" + value + "', and the call names shapes or a layer too. Leave 'range' out for these " +
                    "alone, or leave them out for all of it.");
            return value;
        }

        /// <summary>
        /// Run an export of what the call wants: the active page, every page, or the chosen shapes (by the standard
        /// selector, or the current selection), which it is given too. Shapes the call names are the selection while it
        /// runs; what was selected is so again afterwards, for an export only looks at the drawing.
        /// Runs on the CorelDRAW thread.
        /// </summary>
        internal static T Ranged<T>(JsonObject args, corel.Document doc,
            Func<corel.cdrExportRange, List<corel.Shape>, T> export)
        {
            var value = RangeOf(args, "page", "all", "selection");
            if (value == "page") return export(corel.cdrExportRange.cdrCurrentPage, null);
            if (value == "all") return export(corel.cdrExportRange.cdrAllPages, null);

            var shapes = ShapeTarget.ResolveToShow(args);
            var before = ShapeTarget.IsNamed(args) ? ShapeTarget.CaptureSelection(doc) : null;
            try
            {
                var left = ShapeTarget.Select(doc, shapes);
                var said = export(corel.cdrExportRange.cdrSelection, shapes);
                if (left != null && said is JsonObject answer) answer["leftOut"] = left;
                return said;
            }
            finally
            {
                if (before != null) ShapeTarget.RestoreSelection(doc, before);
            }
        }

        /// <summary>The pages an export is of: every one, or the one in hand.</summary>
        internal static List<corel.Page> Pages(corel.Document doc, bool all)
        {
            return all ? Enumerable.Range(1, doc.Pages.Count).Select(at => doc.Pages[at]).ToList() : new List<corel.Page> { doc.ActivePage };
        }

        /// <summary>
        /// The layers that go out with a page, in print and in an export: its own and the master page's. One hidden on the
        /// screen goes out too, for only "printable" keeps a layer in (Corel's help, "Change layer properties").
        /// </summary>
        internal static IEnumerable<corel.Layer> GoingOut(corel.Page page)
        {
            return page.AllLayers.Cast<corel.Layer>().Where(layer => layer.Printable);
        }

        /// <summary>What is on a layer and on the page, were it by a corner.</summary>
        internal static IEnumerable<corel.Shape> On(corel.Page page, corel.Layer layer)
        {
            double left = page.LeftX, right = page.RightX, bottom = page.BottomY, top = page.TopY;
            return layer.Shapes.Cast<corel.Shape>().Where(shape => shape.Type != corel.cdrShapeType.cdrGuidelineShape &&
                shape.RightX > left && shape.LeftX < right && shape.TopY > bottom && shape.BottomY < top);
        }

        /// <summary>What goes out with its pages though nobody sees it on the screen, said; null when there is no such thing.</summary>
        internal static string Unseen(corel.Document doc, bool all)
        {
            try
            {
                var layers = Pages(doc, all).SelectMany(page => GoingOut(page).Where(layer => !layer.Visible && On(page, layer).Any()))
                    .Select(layer => layer.Name).Distinct().ToList();
                return layers.Count == 0 ? null
                    : "hidden on the screen, but it goes out: what is on " + (layers.Count == 1 ? "layer " : "layers ") +
                      string.Join(", ", layers.Take(8)) + " ('printable' false in set_layer keeps it in)";
            }
            catch (Exception ex)
            {
                Log.Warn("What is hidden on the screen could not be looked for: " + ex.Message);
                return null;
            }
        }

        /// <summary>Bounding-box width and height of the shapes, converted to millimetres.</summary>
        internal static (double widthMm, double heightMm) SelectionSizeMm(List<corel.Shape> shapes, corel.Document doc)
        {
            double left = double.MaxValue, right = double.MinValue;
            double bottom = double.MaxValue, top = double.MinValue;
            foreach (var shape in shapes)
            {
                left = Math.Min(left, shape.LeftX);
                right = Math.Max(right, shape.RightX);
                bottom = Math.Min(bottom, shape.BottomY);
                top = Math.Max(top, shape.TopY);
            }
            if (left > right || bottom > top)
                throw new ToolArgumentException("The selection has no measurable bounds.");

            return (Units.ToMillimeters(right - left, doc), Units.ToMillimeters(top - bottom, doc));
        }

        /// <summary>Map the "colors" argument to a cdrImageType that the format can hold.</summary>
        private static corel.cdrImageType ParseColors(string value, string format)
        {
            foreach (var one in PictureColors)
            {
                if (!string.Equals(one.name, value.Trim(), StringComparison.OrdinalIgnoreCase)) continue;
                if (one.formats != null && !one.formats.Contains(format))
                    throw new ToolArgumentException(
                        "A " + format + " file holds no " + one.name + " colours; " + string.Join(", ", one.formats) + " do.");
                return one.type;
            }
            throw new ToolArgumentException(
                "'colors' of a picture must be one of " + string.Join(", ", PictureColors.Select(one => one.name)) + ".");
        }

        /// <summary>Map the "antiAliasing" argument to a cdrAntiAliasingType.</summary>
        private static corel.cdrAntiAliasingType ParseAntiAliasing(string value)
        {
            switch ((value ?? "normal").Trim().ToLowerInvariant())
            {
                case "none": return corel.cdrAntiAliasingType.cdrNoAntiAliasing;
                case "normal": return corel.cdrAntiAliasingType.cdrNormalAntiAliasing;
                case "supersampling": return corel.cdrAntiAliasingType.cdrSupersampling;
                default: throw new ToolArgumentException("'antiAliasing' must be 'none', 'normal' or 'supersampling'.");
            }
        }

        /// <summary>Map the "compression" argument to a cdrCompressionType.</summary>
        private static corel.cdrCompressionType ParseCompression(string value)
        {
            switch ((value ?? "zip").Trim().ToLowerInvariant())
            {
                case "none": return corel.cdrCompressionType.cdrCompressionNone;
                case "zip": return corel.cdrCompressionType.cdrCompressionZIP;
                case "lzw": return corel.cdrCompressionType.cdrCompressionLZW;
                default: throw new ToolArgumentException("'compression' must be 'none', 'zip' or 'lzw'.");
            }
        }

        /// <summary>
        /// Write a raster image. CorelDRAW's raster exporters are temperamental: on some builds
        /// <c>ExportBitmap</c> and <c>ExportEx</c> return without writing anything, while the
        /// plain <c>Export</c> (with a raster options object) works. The paths are tried in
        /// order and the first one that produces a file wins; the log records which one it was.
        /// Returns true when a file exists afterwards.
        /// </summary>
        private static bool TryRasterExport(corel.Document doc, string path, corel.cdrFilter filter,
            corel.cdrExportRange range, int widthPx, int heightPx, int dpi, corel.cdrImageType colors,
            corel.cdrAntiAliasingType antiAliasing, bool dithered, bool transparent,
            bool colorProfile, bool maintainLayers, corel.cdrCompressionType compression)
        {
            Func<corel.Rect, bool> export = area =>
            {
                var options = CorelBridge.Application.CreateStructExportOptions();
                options.ImageType = colors;
                options.SizeX = widthPx;
                options.SizeY = heightPx;
                options.ResolutionX = dpi;
                options.ResolutionY = dpi;
                options.AntiAliasingType = antiAliasing;
                options.Dithered = dithered;
                options.Transparent = transparent;
                options.UseColorProfile = colorProfile;
                options.MaintainLayers = maintainLayers;
                options.Compression = compression;
                options.Overwrite = true;
                if (area != null) options.set_ExportArea(ref area);

                // ExportEx and ExportBitmap only open the filter: Finish writes the file.
                return Attempt("Export", path, () => doc.Export(path, filter, range, options, null))
                    || Attempt("ExportEx", path, () => doc.ExportEx(path, filter, range, options, null).Finish())
                    || Attempt("ExportBitmap", path, () => doc.ExportBitmap(
                           path, filter, range, colors,
                           widthPx, heightPx, dpi, dpi, antiAliasing, dithered, transparent,
                           colorProfile, maintainLayers, compression, null, area).Finish());
            };

            // CorelDRAW exports what lies on a page and not the page: a small drawing would fill the whole picture.
            var page = range == corel.cdrExportRange.cdrCurrentPage
                ? CorelJson.Safe(() => doc.ActivePage.BoundingBox) : null;
            return page != null && export(page) || export(null);
        }

        /// <summary>Run one export attempt and report whether it produced the file.</summary>
        private static bool Attempt(string name, string path, Action export)
        {
            var before = Before(path);
            try
            {
                export();
            }
            catch (Exception ex)
            {
                Log.Warn("export: " + name + " failed: " + ex.Message);
                return false;
            }

            bool wrote = Written(path) != before;
            Log.Info("export: " + name + (wrote ? " wrote the file." : " produced no file."));
            return wrote;
        }

        /// <summary>
        /// When the file was last written, null when there is none: an export that leaves an older file as it was
        /// has produced nothing.
        /// </summary>
        internal static DateTime? Written(string path)
        {
            return File.Exists(path) ? File.GetLastWriteTimeUtc(path) : (DateTime?)null;
        }

        /// <summary>
        /// The same, asked before it is written anew. Files take their time from a clock that ticks 64 times a second: after one
        /// that was written this very moment a tick is let pass, or the next time would be no other.
        /// </summary>
        internal static DateTime? Before(string path)
        {
            var written = Written(path);
            if (DateTime.UtcNow - written < Tick) Thread.Sleep(Tick);
            return written;
        }

        private static string FullPath(string path)
        {
            try
            {
                return Path.GetFullPath(path);
            }
            catch
            {
                return path;
            }
        }

        /// <summary>
        /// CorelDRAW's Export/ExportBitmap can switch the document unit to the export
        /// filter's unit (observed: mm -> inch after a PNG export). That silently changes
        /// how every later coordinate is interpreted, so the unit is restored afterwards.
        /// An export only looks at the drawing: what it sets and sets back (the unit, the PDF
        /// settings) is no change that anybody has to save.
        /// </summary>
        internal static void WithDocumentPreserved(corel.Document doc, Action export)
        {
            var unit = doc.Unit;
            var changed = doc.Dirty;
            try
            {
                export();
            }
            finally
            {
                try
                {
                    if (doc.Unit != unit)
                    {
                        Log.Warn("Export changed the document unit from " + unit + " to " + doc.Unit +
                                 "; restoring " + unit + ".");
                        doc.Unit = unit;
                    }
                    if (!changed && doc.Dirty) doc.Dirty = false;
                }
                catch (Exception ex)
                {
                    Log.Error("Could not leave the document as it was", ex);
                }
            }
        }

        private static JsonValue Done(string path, string format)
        {
            string full = FullPath(path);

            bool exists = File.Exists(full);
            long size = exists ? new FileInfo(full).Length : 0;
            Log.Info("Exported " + format.ToUpperInvariant() + " -> " + full + " (" + size + " bytes).");
            return new JsonObject
            {
                ["exported"] = true,
                ["format"] = format,
                ["path"] = full,
                ["exists"] = exists,
                ["bytes"] = size
            };
        }
    }

    /// <summary>Unit conversions between the document unit and millimetres.</summary>
    public static class Units
    {
        public const double MmPerInch = 25.4;

        /// <summary>A length in a document, in millimetres: what a pixel is there, only the document knows.</summary>
        public static double ToMillimeters(double value, corel.Document doc)
        {
            var unit = doc.Unit;
            return unit == corel.cdrUnit.cdrPixel
                ? doc.FromUnits(value, corel.cdrUnit.cdrMillimeter) : ToMillimeters(value, unit);
        }

        public static double ToMillimeters(double value, corel.cdrUnit unit)
        {
            switch (unit)
            {
                case corel.cdrUnit.cdrMillimeter: return value;
                case corel.cdrUnit.cdrCentimeter: return value * 10.0;
                case corel.cdrUnit.cdrMeter: return value * 1000.0;
                case corel.cdrUnit.cdrKilometer: return value * 1000000.0;
                case corel.cdrUnit.cdrInch: return value * MmPerInch;
                case corel.cdrUnit.cdrFoot: return value * MmPerInch * 12.0;
                case corel.cdrUnit.cdrYard: return value * MmPerInch * 36.0;
                case corel.cdrUnit.cdrMile: return value * MmPerInch * 63360.0;
                case corel.cdrUnit.cdrPoint: return value * MmPerInch / 72.0;
                case corel.cdrUnit.cdrPica: return value * MmPerInch / 6.0;
                case corel.cdrUnit.cdrCicero: return value * MmPerInch / 72.0 * 12.0;
                default: return value;
            }
        }

        /// <summary>
        /// The dimension-label unit that matches the document unit. CorelDRAW keeps a separate
        /// enum for dimension text; without this mapping a drawing in inches gets its
        /// measurements labelled in millimetres. Of the two that each unit has there this is the one
        /// a drawing writes: "mm", not "millimeters".
        /// </summary>
        public static corel.cdrDimensionLinearUnits DimensionUnits(corel.cdrUnit unit)
        {
            switch (unit)
            {
                case corel.cdrUnit.cdrMillimeter: return corel.cdrDimensionLinearUnits.cdrDimensionUnitMM;
                case corel.cdrUnit.cdrCentimeter: return corel.cdrDimensionLinearUnits.cdrDimensionUnitCM;
                case corel.cdrUnit.cdrMeter: return corel.cdrDimensionLinearUnits.cdrDimensionUnitM;
                case corel.cdrUnit.cdrKilometer: return corel.cdrDimensionLinearUnits.cdrDimensionUnitKM;
                case corel.cdrUnit.cdrInch: return corel.cdrDimensionLinearUnits.cdrDimensionUnitIN;
                case corel.cdrUnit.cdrFoot: return corel.cdrDimensionLinearUnits.cdrDimensionUnitFT;
                case corel.cdrUnit.cdrYard: return corel.cdrDimensionLinearUnits.cdrDimensionUnitYDS;
                case corel.cdrUnit.cdrMile: return corel.cdrDimensionLinearUnits.cdrDimensionUnitMI;
                case corel.cdrUnit.cdrPoint: return corel.cdrDimensionLinearUnits.cdrDimensionUnitPoints;
                case corel.cdrUnit.cdrPica: return corel.cdrDimensionLinearUnits.cdrDimensionUnitPicas;
                case corel.cdrUnit.cdrCicero: return corel.cdrDimensionLinearUnits.cdrDimensionUnitCiceros;
                default: return corel.cdrDimensionLinearUnits.cdrDimensionUnitMM;
            }
        }
    }
}
