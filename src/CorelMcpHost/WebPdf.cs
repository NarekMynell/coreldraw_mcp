using System;
using System.Collections.Generic;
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
            ("OutputSpotColorsAs", "pdfSpotAsRGB"),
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
                () => PdfSettings.With(doc, new (string, object)[0], settings, () => ExportTools.PublishAll(doc, path))));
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

        /// <summary>
        /// How many dots an inch the largest may have, a page or a picture that goes on beyond its page or its frame.
        /// </summary>
        private static int Dots(corel.Document doc)
        {
            var largest = 0.0;
            void Count(double width, double height) => largest = Math.Max(largest,
                Units.ToMillimeters(width, doc) / Units.MmPerInch * Units.ToMillimeters(height, doc) / Units.MmPerInch);
            var pages = Enumerable.Range(1, doc.Pages.Count).Select(at => doc.Pages[at]).ToList();
            foreach (var page in pages) Count(page.SizeWidth, page.SizeHeight);
            // What lies on the master page is on every page.
            foreach (var page in pages.Concat(new[] { doc.MasterPage }))
                foreach (corel.Layer layer in page.Layers)
                    if (layer.Printable)
                        foreach (var picture in Pictures(layer.Shapes)) Count(picture.SizeWidth, picture.SizeHeight);
            return largest <= 0 ? 200 : Math.Max(1, (int)Math.Sqrt(MostDots / largest));
        }

        /// <summary>The pictures among these shapes, in groups too, and whole ones of which a frame (a PowerClip) shows a part.</summary>
        private static IEnumerable<corel.Shape> Pictures(corel.Shapes shapes)
        {
            return List(shapes.FindShapes(null, corel.cdrShapeType.cdrBitmapShape, true, null))
                .Concat(Frames(shapes).SelectMany(frame => Pictures(frame.PowerClip.Shapes)));
        }

        /// <summary>The frames among these shapes. CorelDRAW finds them at once in its query language; else each is asked.</summary>
        private static IEnumerable<corel.Shape> Frames(corel.Shapes shapes)
        {
            try
            {
                return List(shapes.FindShapes(null, corel.cdrShapeType.cdrNoShape, true, "!@com.powerclip.IsNull"));
            }
            catch (Exception ex)
            {
                Log.Warn("CorelDRAW did not find the frames by a query: " + ex.Message);
                return List(shapes.FindShapes(null, corel.cdrShapeType.cdrNoShape, true, null))
                    .Where(shape => CorelJson.Safe(() => shape.PowerClip) != null);
            }
        }

        private static List<corel.Shape> List(corel.ShapeRange range)
        {
            return Enumerable.Range(1, range.Count).Select(at => range[at]).ToList();
        }
    }
}
