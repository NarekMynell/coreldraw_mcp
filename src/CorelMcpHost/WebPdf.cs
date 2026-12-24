using System;
using System.IO;
using System.Linq;
using CorelMcp.Json;
using CorelMcp.Tools;
using corel = Corel.Interop.VGCore;

namespace CorelMcp.Host
{
    /// <summary>
    /// A document as the web shows it: one PDF of all its pages, in screen colours, its text as curves so that every
    /// letter looks as it was drawn, its pictures at a screen's resolution. The document stays as it was: the settings a
    /// person chose for its own PDF, and whether it needs saving.
    /// </summary>
    internal static class WebPdf
    {
        /// <summary>
        /// The most dots of one picture: a phone's browser holds no larger one, and shows an empty page then.
        /// </summary>
        private const double MostDots = 16e6;

        /// <summary>The coarsest CorelDRAW is known to take; a coarser one is tried over it.</summary>
        private const int Coarse = 18;

        /// <summary>What it is written with, whatever is drawn; a setting this CorelDRAW lacks is left out.</summary>
        private static readonly (string name, object value)[] Settings =
        {
            ("ColorMode", "pdfRGB"),
            ("UseColorProfile", true),
            ("ConvertSpotColors", true),
            ("SpotColors", false),
            ("Overprints", false),
            ("Halftones", false),
            ("TextAsCurves", true),
            ("BitmapCompression", "pdfJPEG"),
            ("DownsampleColor", true),
            ("DownsampleGray", true),
            ("DownsampleMono", true),
            ("pdfVersion", "pdfVersion17"),
            ("Encoding", "pdfBinary"),
            ("CompressText", true),
            ("Linearize", true),
            ("UsePageBoundingBox", true),
            ("IncludeBleed", false),
            ("CropMarks", false),
            ("RegistrationMarks", false),
            ("DensitometerScales", false),
            ("FileInformation", false),
            ("Bookmarks", false),
            ("Thumbnails", false),
            ("EmbedFile", false),
            ("Author", ""),
            ("Subject", ""),
            ("Keywords", ""),
            ("Hyperlinks", false),
            ("EncryptType", "pdfEncryptTypeNone"),
            ("OpenPassword", ""),
            ("PermissionPassword", "")
        };

        public static JsonObject Write(corel.Application app, string document, string path)
        {
            var doc = document == null ? app.ActiveDocument : DocumentTools.Open(app, document);
            if (doc == null) throw new InvalidOperationException("No document is open.");
            WorkingUnit.Apply(doc);
            var folder = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);
            var dots = Dots(doc);
            var settings = Settings.Concat(new[] { Math.Max(Coarse, dots), dots }.SelectMany(fine => new (string, object)[]
            {
                ("ColorResolution", Math.Min(200, fine)), ("GrayResolution", Math.Min(200, fine)),
                ("MonoResolution", Math.Min(600, fine))
            }));
            WholeExport.Make(path, "pdf", () => ExportTools.WithDocumentPreserved(doc,
                () => PdfSettings.With(doc, settings, false, () => ExportTools.PublishAll(doc, path))));
            var pages = new JsonArray();
            for (var i = 1; i <= doc.Pages.Count; i++)
            {
                var page = doc.Pages[i];
                pages.Add(new JsonObject
                {
                    ["name"] = page.Name,
                    ["width"] = Math.Round(page.SizeWidth, 3),
                    ["height"] = Math.Round(page.SizeHeight, 3)
                });
            }
            return new JsonObject { ["document"] = doc.FullFileName, ["pdf"] = path, ["pages"] = pages };
        }

        /// <summary>How many dots an inch the largest may have, a page or a picture that goes on beyond its own.</summary>
        private static int Dots(corel.Document doc)
        {
            double Inches(double width, double height) =>
                Units.ToMillimeters(width, doc) / Units.MmPerInch * Units.ToMillimeters(height, doc) / Units.MmPerInch;
            var largest = 0.0;
            for (var i = 1; i <= doc.Pages.Count; i++)
            {
                var page = doc.Pages[i];
                largest = Math.Max(largest, Inches(page.SizeWidth, page.SizeHeight));
                var pictures = page.FindShapes(null, corel.cdrShapeType.cdrBitmapShape, true);
                for (var at = 1; at <= pictures.Count; at++)
                    largest = Math.Max(largest, Inches(pictures[at].SizeWidth, pictures[at].SizeHeight));
            }
            return largest <= 0 ? 200 : Math.Max(1, (int)Math.Sqrt(MostDots / largest));
        }
    }
}
