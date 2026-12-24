using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using CorelMcp.Json;
using CorelMcp.Corel;
using corel = Corel.Interop.VGCore;

namespace CorelMcp.Tools
{
    /// <summary>
    /// The <c>preview</c> tool: a small render of the page or of the chosen shapes, returned inline
    /// as an MCP image so an agent can look at the drawing without exporting a full-size file and
    /// reading it back in a second call.
    /// </summary>
    public static class PreviewTools
    {
        private const string Description =
            "Render a small preview of the active page (default) or of the shapes matched by the " +
            "common selector, and return it inline as an MCP image plus a text block with the file " +
            "path. Use this instead of export_png + reading the file to look at the drawing: one " +
            "call, screen-size render, cached until the document changes. Pass refresh:true to " +
            "force a new render. Not usable inside batch.";

        public static void Register(ToolRegistry registry)
        {
            registry.Define(
                "preview",
                Description,
                Schema.WithTarget(
                    ("range", Schema.Str(
                        "'page' (default) renders the active page; 'selection' renders the shapes " +
                        "matched by the selector, or the current selection when no selector is given.")),
                    ("maxSize", new JsonObject
                    {
                        ["type"] = "integer",
                        ["description"] =
                            "Longest edge of the preview in pixels; the other side follows the " +
                            "target's aspect ratio. Default 1200, allowed 200-2400.",
                        ["default"] = 1200,
                        ["minimum"] = 200,
                        ["maximum"] = 2400
                    }),
                    ("format", Schema.Str(
                        "'png' (default) or 'jpeg'. JPEG uses CorelDRAW's default quality.")),
                    ("inline", Schema.Bool(
                        "Return the image in the MCP response. Default true; false returns only the " +
                        "file path and metadata.")),
                    ("refresh", Schema.Bool(
                        "Ignore the cache and render again. Default false."))),
                args => Execute(args));
        }

        /// <summary>
        /// Validate and normalise arguments. Deliberately free of COM so it can be unit-tested
        /// without CorelDRAW, and so an invalid call is rejected before anything is rendered.
        /// </summary>
        public static PreviewOptions ParseOptions(JsonObject args)
        {
            args = ToolArgs.Object(args);

            var range = ToolArgs.String(args, "range", "page").Trim().ToLowerInvariant();
            if (range != "page" && range != "selection")
                throw new ToolArgumentException("'range' must be 'page' or 'selection'.");

            var maxSize = ToolArgs.Int(args, "maxSize", 1200);
            if (maxSize < 200 || maxSize > 2400)
                throw new ToolArgumentException("'maxSize' must be between 200 and 2400 pixels.");

            var format = ToolArgs.String(args, "format", "png").Trim().TrimStart('.').ToLowerInvariant();
            if (format == "jpg") format = "jpeg";
            if (format != "png" && format != "jpeg")
                throw new ToolArgumentException("'format' must be 'png' or 'jpeg'.");

            var hasSelector = HasSelector(args);
            if (range == "page" && hasSelector)
                throw new ToolArgumentException(
                    "A shape selector needs range:'selection'; with range:'page' the active page is rendered.");

            var group = ToolArgs.String(args, "group", null);
            if (range == "selection" && !string.IsNullOrEmpty(group))
                throw new ToolArgumentException(
                    "Objects inside group '" + group + "' cannot be put into a CorelDRAW selection. " +
                    "Ungroup it first, or address the group itself.");

            return new PreviewOptions
            {
                Range = range,
                MaxSize = maxSize,
                Format = format,
                MimeType = format == "png" ? "image/png" : "image/jpeg",
                Inline = ToolArgs.Bool(args, "inline", true),
                Refresh = ToolArgs.Bool(args, "refresh", false),
                HasSelector = hasSelector
            };
        }

        private static bool HasSelector(JsonObject args)
        {
            if (args == null) return false;
            if (ToolArgs.Int(args, "index", 0) > 0) return true;

            var indices = args["indices"] as JsonArray;
            if (indices != null && indices.Count > 0) return true;

            return !string.IsNullOrEmpty(ToolArgs.String(args, "name", null))
                || !string.IsNullOrEmpty(ToolArgs.String(args, "type", null))
                || ToolArgs.Bool(args, "all", false)
                || !string.IsNullOrEmpty(ToolArgs.String(args, "layer", null))
                || !string.IsNullOrEmpty(ToolArgs.String(args, "group", null));
        }

        private static JsonValue Execute(JsonObject args)
        {
            var options = ParseOptions(args);
            var stopwatch = Stopwatch.StartNew();
            var rendered = CorelBridge.Run(() => Render(options, args));
            return AttachImage(rendered, options, stopwatch);
        }

        /// <summary>Resolve the target, size it, consult the cache and (on a miss) render.</summary>
        private static PreviewRender Render(PreviewOptions options, JsonObject args)
        {
            var doc = DocumentTools.RequireActiveDocument();
            var page = doc.ActivePage;
            if (page == null) throw new InvalidOperationException("The active document has no active page.");

            // Subscribe before touching the cache: the events are what make a manual colour or
            // font change invalidate it, not just the geometry signature.
            DocumentWatcher.EnsureAttached(doc);

            List<corel.Shape> shapes = null;
            double widthMm, heightMm;
            string targetKey;

            if (options.Range == "selection")
            {
                shapes = ShapeTarget.ResolveForSelection(args);
                var size = ExportTools.SelectionSizeMm(shapes, doc);
                widthMm = size.widthMm;
                heightMm = size.heightMm;
                targetKey = TargetKey(shapes);
            }
            else
            {
                widthMm = Units.ToMillimeters(page.SizeWidth, doc);
                heightMm = Units.ToMillimeters(page.SizeHeight, doc);
                targetKey = "page";
            }

            if (widthMm <= 0 || heightMm <= 0)
                throw new ToolArgumentException("The page (or the selected shapes) has no measurable size.");

            var scale = options.MaxSize / Math.Max(widthMm, heightMm);
            var widthPx = Math.Max(1, (int)Math.Round(widthMm * scale));
            var heightPx = Math.Max(1, (int)Math.Round(heightMm * scale));

            // Vision cost follows pixel count; a 2400 px square is larger than a preview needs.
            const long maxPixels = 4000000;
            if ((long)widthPx * heightPx > maxPixels)
            {
                var factor = Math.Sqrt((double)maxPixels / ((double)widthPx * heightPx));
                widthPx = Math.Max(1, (int)Math.Floor(widthPx * factor));
                heightPx = Math.Max(1, (int)Math.Floor(heightPx * factor));
            }

            var dpi = (int)Math.Round(widthPx / (widthMm / Units.MmPerInch));
            dpi = Math.Max(18, Math.Min(1200, dpi));

            int shapeCount;
            bool cacheable;
            var signature = ComputeSignature(page, out shapeCount, out cacheable);
            var targetShapes = shapes == null ? shapeCount : shapes.Count;
            var revision = PreviewCache.Revision;
            var key = CacheKey(doc, page, options, targetKey, widthPx, heightPx, revision, signature);
            var path = PreviewPath(key, options);
            var stopwatch = Stopwatch.StartNew();

            PreviewNotice notice;
            PreviewCacheEntry cached;
            if (!options.Refresh && cacheable &&
                PreviewCache.TryGet(key, out cached) && File.Exists(cached.Path))
            {
                stopwatch.Stop();
                notice = PreviewCache.TakePreviewNotice();
                return new PreviewRender
                {
                    Key = key,
                    Path = cached.Path,
                    Mime = cached.Mime,
                    Width = cached.Width,
                    Height = cached.Height,
                    Dpi = dpi,
                    Shapes = targetShapes,
                    Revision = revision,
                    RenderMs = 0,
                    Cached = true,
                    Entry = cached,
                    ChangedSinceLastPreview = notice.ChangedSinceLastPreview,
                    ManualEditSinceLastPreview = notice.ManualEditSinceLastPreview
                };
            }

            // A failed exporter must not leave the previous file to be served as the new preview.
            if (File.Exists(path))
            {
                try { File.Delete(path); } catch { }
            }

            var filter = options.Format == "png" ? corel.cdrFilter.cdrPNG : corel.cdrFilter.cdrJPEG;
            var compression = options.Format == "png"
                ? corel.cdrCompressionType.cdrCompressionZIP
                : corel.cdrCompressionType.cdrCompressionNone;
            var restoreSelection = options.Range == "selection" && options.HasSelector;
            List<corel.Shape> previous = null;

            try
            {
                if (options.Range == "selection")
                {
                    if (restoreSelection) previous = ShapeTarget.CaptureSelection(doc);
                    ShapeTarget.ToRange(shapes).CreateSelection();
                }

                ExportTools.WriteRaster(
                    doc, path, filter,
                    options.Range == "page"
                        ? corel.cdrExportRange.cdrCurrentPage
                        : corel.cdrExportRange.cdrSelection,
                    widthPx, heightPx, dpi, corel.cdrImageType.cdrRGBColorImage,
                    corel.cdrAntiAliasingType.cdrNormalAntiAliasing,
                    false, false, true, true, compression);
            }
            finally
            {
                if (restoreSelection) ShapeTarget.RestoreSelection(doc, previous);
            }

            stopwatch.Stop();
            notice = PreviewCache.TakePreviewNotice();
            return new PreviewRender
            {
                Key = key,
                Path = path,
                Mime = options.MimeType,
                Width = widthPx,
                Height = heightPx,
                Dpi = dpi,
                Shapes = targetShapes,
                Revision = revision,
                RenderMs = stopwatch.ElapsedMilliseconds,
                Cached = false,
                ChangedSinceLastPreview = notice.ChangedSinceLastPreview,
                ManualEditSinceLastPreview = notice.ManualEditSinceLastPreview
            };
        }

        /// <summary>Read the image once, attach it inline when it fits, and keep it for the next look.</summary>
        private static JsonValue AttachImage(PreviewRender rendered, PreviewOptions options, Stopwatch stopwatch)
        {
            var bytes = rendered.Entry != null
                ? rendered.Entry.Bytes
                : File.ReadAllBytes(rendered.Path);
            if (bytes == null || bytes.Length == 0)
                throw new InvalidOperationException(
                    "Preview produced an empty file at '" + rendered.Path + "'.");

            var payload = new JsonObject
            {
                ["preview"] = true,
                ["range"] = options.Range,
                ["path"] = rendered.Path,
                ["format"] = options.Format,
                ["mimeType"] = rendered.Mime,
                ["width"] = rendered.Width,
                ["height"] = rendered.Height,
                ["dpi"] = rendered.Dpi,
                ["bytes"] = bytes.Length,
                ["cached"] = rendered.Cached,
                ["inlined"] = false,
                ["shapes"] = rendered.Shapes,
                ["revision"] = rendered.Revision,
                ["changedSinceLastPreview"] = rendered.ChangedSinceLastPreview,
                ["manualEditSinceLastPreview"] = rendered.ManualEditSinceLastPreview,
                ["renderMs"] = rendered.RenderMs
            };

            if (options.Inline && bytes.Length <= PreviewCache.MaxInlineBytes)
            {
                payload["inlined"] = true;
                payload["__mcpImage"] = new JsonObject
                {
                    ["data"] = Convert.ToBase64String(bytes),
                    ["mimeType"] = rendered.Mime
                };
            }
            else if (options.Inline)
            {
                payload["reason"] =
                    "image is " + bytes.Length + " bytes, over the " + PreviewCache.MaxInlineBytes +
                    "-byte inline limit; read 'path' instead";
            }

            payload["elapsedMs"] = stopwatch.ElapsedMilliseconds;

            if (!rendered.Cached)
            {
                PreviewCache.Put(new PreviewCacheEntry
                {
                    Key = rendered.Key,
                    Path = rendered.Path,
                    Mime = rendered.Mime,
                    Bytes = bytes,
                    Width = rendered.Width,
                    Height = rendered.Height
                });
            }

            Log.Info("preview: " + options.Range + ", " + rendered.Width + "x" + rendered.Height +
                     ", " + (rendered.Cached ? "cached" : "rendered") + ", " + bytes.Length +
                     " bytes, " + stopwatch.ElapsedMilliseconds + " ms");
            return payload;
        }

        private static string CacheKey(corel.Document doc, corel.Page page, PreviewOptions options,
            string targetKey, int widthPx, int heightPx, long revision, string signature)
        {
            return string.Join("|", new[]
            {
                "v1",
                CorelJson.Safe(() => doc.FileName) ?? string.Empty,
                CorelJson.Safe(() => doc.Name) ?? string.Empty,
                Text(CorelJson.SafeInt(() => doc.Pages.Count)),
                Text(CorelJson.SafeInt(() => (int)doc.Unit)),
                Text(CorelJson.SafeInt(() => page.Index)),
                Number(CorelJson.SafeNumber(() => page.SizeWidth)),
                Number(CorelJson.SafeNumber(() => page.SizeHeight)),
                Text(CorelJson.SafeInt(() => (int)page.Background)),
                Text(CorelJson.SafeInt(() => page.PrintExportBackground ? 1 : 0)),
                options.Range,
                targetKey,
                options.Format,
                widthPx + "x" + heightPx,
                revision.ToString(CultureInfo.InvariantCulture),
                signature
            });
        }

        /// <summary>Sorted StaticIDs of the preview target, so the same block shares a key.</summary>
        private static string TargetKey(List<corel.Shape> shapes)
        {
            var ids = new List<int>();
            foreach (var shape in shapes)
            {
                var id = CorelJson.SafeInt(() => shape.StaticID);
                if (id != null) ids.Add(id.Value);
            }
            ids.Sort();

            var builder = new StringBuilder("sel:");
            for (var i = 0; i < ids.Count; i++) builder.Append(ids[i]).Append(',');
            return builder.ToString();
        }

        /// <summary>
        /// A cheap fingerprint of everything that changes the picture except colour and font.
        /// MCP edits are covered by the revision; this catches edits made in CorelDRAW itself.
        /// </summary>
        private static string ComputeSignature(corel.Page page, out int shapeCount, out bool cacheable)
        {
            cacheable = true;
            var builder = new StringBuilder();
            builder.Append(Number(CorelJson.SafeNumber(() => page.SizeWidth))).Append('x')
                   .Append(Number(CorelJson.SafeNumber(() => page.SizeHeight))).Append('|')
                   .Append(Text(CorelJson.SafeInt(() => (int)page.Background))).Append('|')
                   .Append(Text(CorelJson.SafeInt(() => page.PrintExportBackground ? 1 : 0))).Append('|');

            corel.Layers layers = null;
            try { layers = page.Layers; } catch { }
            var layerCount = CorelJson.SafeInt(() => layers.Count) ?? 0;
            for (var i = 1; i <= layerCount; i++)
            {
                corel.Layer layer = null;
                try { layer = layers[i]; } catch { }
                if (layer == null) continue;

                builder.Append(CorelJson.Safe(() => layer.Name) ?? "null").Append(':')
                       .Append(Text(CorelJson.SafeInt(() => layer.Visible ? 1 : 0))).Append(':')
                       .Append(Text(CorelJson.SafeInt(() => layer.Printable ? 1 : 0))).Append(';');
            }

            corel.Shapes shapes = null;
            try { shapes = page.Shapes; } catch { }
            shapeCount = CorelJson.SafeInt(() => shapes.Count) ?? 0;
            builder.Append("n=").Append(shapeCount).Append(';');

            // Above 1000 shapes the signature itself would cost more than it saves.
            if (shapeCount > 1000)
            {
                cacheable = false;
                return PreviewCache.Hash(builder.ToString());
            }
            // Up to 200 shapes every object is fingerprinted; beyond that only the count and the
            // layer state are, and refresh:true is the exact answer.
            if (shapeCount > 200) return PreviewCache.Hash(builder.ToString());

            for (var i = 1; i <= shapeCount; i++)
            {
                corel.Shape shape = null;
                try { shape = shapes[i]; } catch { }
                if (shape == null) continue;

                builder.Append(Text(CorelJson.SafeInt(() => shape.StaticID))).Append(',')
                       .Append(Text(CorelJson.SafeInt(() => (int)shape.Type))).Append(',')
                       .Append(Text(CorelJson.SafeInt(() => shape.Visible ? 1 : 0))).Append(',')
                       .Append(Text(CorelJson.SafeInt(() => shape.ZOrder))).Append(',');

                var box = CorelJson.Safe(() => shape.BoundingBox);
                if (box != null)
                {
                    builder.Append(box.Left.ToString("R", CultureInfo.InvariantCulture)).Append(',')
                           .Append(box.Bottom.ToString("R", CultureInfo.InvariantCulture)).Append(',')
                           .Append(box.Right.ToString("R", CultureInfo.InvariantCulture)).Append(',')
                           .Append(box.Top.ToString("R", CultureInfo.InvariantCulture));
                }
                builder.Append(';');

                if (shape.Type == corel.cdrShapeType.cdrTextShape)
                {
                    var text = CorelJson.Safe(() => shape.Text?.Story?.Text);
                    if (text != null)
                    {
                        builder.Append("t=")
                               .Append(text.Length > 512 ? text.Substring(0, 512) : text)
                               .Append(';');
                    }
                }
            }

            return PreviewCache.Hash(builder.ToString());
        }

        private static string PreviewPath(string key, PreviewOptions options)
        {
            var extension = options.Format == "png" ? "png" : "jpg";
            return Path.Combine(PreviewDirectory(), "preview-" + PreviewCache.Hash(key) + "." + extension);
        }

        private static string PreviewDirectory()
        {
            var directory = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "CorelMcp", "preview");
            try
            {
                Directory.CreateDirectory(directory);
                CleanupOldPreviews(directory);
                return directory;
            }
            catch
            {
                directory = Path.Combine(Path.GetTempPath(), "CorelMcp", "preview");
                Directory.CreateDirectory(directory);
                CleanupOldPreviews(directory);
                return directory;
            }
        }

        private static int _cleaned;

        private static void CleanupOldPreviews(string directory)
        {
            if (Interlocked.Exchange(ref _cleaned, 1) == 1) return;
            try
            {
                var cutoff = DateTime.UtcNow.AddDays(-7);
                foreach (var file in Directory.GetFiles(directory, "preview-*"))
                {
                    try
                    {
                        if (File.GetLastWriteTimeUtc(file) < cutoff) File.Delete(file);
                    }
                    catch { }
                }
            }
            catch { }
        }

        private static string Text(int? value)
        {
            return value == null ? "null" : value.Value.ToString(CultureInfo.InvariantCulture);
        }

        private static string Number(double? value)
        {
            return value == null ? "null" : value.Value.ToString("R", CultureInfo.InvariantCulture);
        }

        private sealed class PreviewRender
        {
            public string Key;
            public string Path;
            public string Mime;
            public int Width;
            public int Height;
            public int Dpi;
            public int Shapes;
            public long Revision;
            public long RenderMs;
            public bool Cached;
            public bool ChangedSinceLastPreview;
            public bool ManualEditSinceLastPreview;
            public PreviewCacheEntry Entry;
        }
    }

    /// <summary>Validated <c>preview</c> arguments; no COM.</summary>
    public sealed class PreviewOptions
    {
        public string Range;
        public int MaxSize;
        public string Format;
        public string MimeType;
        public bool Inline;
        public bool Refresh;
        public bool HasSelector;
    }
}
