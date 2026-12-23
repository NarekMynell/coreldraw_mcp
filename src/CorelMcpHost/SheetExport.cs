using System;
using System.IO;
using CorelMcp.Config;
using CorelMcp.Corel;
using CorelMcp.Json;
using CorelMcp.Tools;
using corel = Corel.Interop.VGCore;

namespace CorelMcp.Host
{
    /// <summary>
    /// A document as the web shows it: a PNG of each page, and one PDF of them all. The document itself stays as it
    /// was: its active page, its unit, whether it needs saving.
    /// </summary>
    internal static class SheetExport
    {
        public static JsonValue Run(string folder, string path, int size, int pages)
        {
            folder = PathPolicy.EnsureAllowed(folder, "folder");
            if (path != null) path = PathPolicy.EnsureAllowed(path, "path");
            if (size < 200 || size > 6000) throw new ToolArgumentException("'size' must be between 200 and 6000.");
            Directory.CreateDirectory(folder);
            return CorelBridge.Run<JsonValue>(() =>
            {
                var app = CorelBridge.Application;
                var doc = path == null ? app.ActiveDocument : Find(app, path) ?? app.OpenDocument(path, 0);
                if (doc == null) throw new InvalidOperationException("No document is open.");
                return Write(WorkingUnit.Apply(doc), folder, size, pages);
            });
        }

        private static corel.Document Find(corel.Application app, string path)
        {
            for (var i = 1; i <= app.Documents.Count; i++)
            {
                var doc = app.Documents[i];
                if (string.Equals(doc.FullFileName, path, StringComparison.OrdinalIgnoreCase)) return doc;
            }
            return null;
        }

        private static JsonObject Write(corel.Document doc, string folder, int size, int most)
        {
            var dirty = doc.Dirty;
            var active = doc.ActivePage;
            var count = doc.Pages.Count;
            var pages = new JsonArray();
            try
            {
                for (var i = 1; i <= count && i <= most; i++)
                {
                    var page = doc.Pages[i];
                    page.Activate();
                    var width = page.SizeWidth;
                    var height = page.SizeHeight;
                    var scale = size / Math.Max(width, height);
                    var file = Path.Combine(folder, "page-" + i + ".png");
                    ExportTools.WriteRaster(doc, file, corel.cdrFilter.cdrPNG, corel.cdrExportRange.cdrCurrentPage,
                        Math.Max(1, (int)Math.Round(width * scale)), Math.Max(1, (int)Math.Round(height * scale)),
                        Math.Max(18, Math.Min(1200, (int)Math.Round(scale * Units.MmPerInch))),
                        corel.cdrAntiAliasingType.cdrNormalAntiAliasing, false, false, true, true,
                        corel.cdrCompressionType.cdrCompressionZIP);
                    pages.Add(new JsonObject
                    {
                        ["file"] = Path.GetFileName(file),
                        ["name"] = page.Name,
                        ["width"] = Math.Round(width, 3),
                        ["height"] = Math.Round(height, 3)
                    });
                }
                var pdf = Path.Combine(folder, "document.pdf");
                ExportTools.PublishAll(doc, pdf);
                return new JsonObject
                {
                    ["document"] = doc.FullFileName,
                    ["count"] = count,
                    ["pages"] = pages,
                    ["pdf"] = Path.GetFileName(pdf)
                };
            }
            finally
            {
                active.Activate();
                if (!dirty) doc.Dirty = false;
            }
        }
    }
}
