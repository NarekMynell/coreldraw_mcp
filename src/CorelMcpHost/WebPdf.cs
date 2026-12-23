using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using CorelMcp.Corel;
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
        /// <summary>By name, for they differ between versions: one that this CorelDRAW lacks is left out.</summary>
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
            ("ColorResolution", 200),
            ("GrayResolution", 200),
            ("MonoResolution", 600),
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
            var doc = document == null ? app.ActiveDocument : Find(app, document) ?? app.OpenDocument(document, 0);
            if (doc == null) throw new InvalidOperationException("No document is open.");
            WorkingUnit.Apply(doc);
            var folder = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);
            var dirty = doc.Dirty;
            var before = Set(doc.PDFSettings, Settings);
            try
            {
                ExportTools.PublishAll(doc, path);
            }
            finally
            {
                before.Reverse();
                Set(doc.PDFSettings, before);
                if (!dirty) doc.Dirty = false;
            }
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

        private static corel.Document Find(corel.Application app, string path)
        {
            for (var i = 1; i <= app.Documents.Count; i++)
            {
                var doc = app.Documents[i];
                if (string.Equals(doc.FullFileName, path, StringComparison.OrdinalIgnoreCase)) return doc;
            }
            return null;
        }

        /// <summary>Set these, a constant by its name; returns what those that changed were.</summary>
        private static List<(string name, object value)> Set(object settings, IEnumerable<(string name, object value)> values)
        {
            var before = new List<(string, object)>();
            foreach (var one in values)
            {
                var property = Property(one.name);
                if (property == null) continue;
                try
                {
                    var type = property.PropertyType;
                    var value = type.IsEnum && one.value is string name ? Enum.Parse(type, name) : one.value;
                    var was = property.GetValue(settings);
                    if (Equals(was, value)) continue;
                    property.SetValue(settings, value);
                    before.Add((one.name, was));
                }
                catch (Exception ex)
                {
                    Log.Warn("PDF setting " + one.name + " was left as it is: " + (ex.InnerException ?? ex).Message);
                }
            }
            return before;
        }

        private static PropertyInfo Property(string name)
        {
            var type = typeof(corel.PDFVBASettings);
            var found = type.GetProperty(name);
            foreach (var parent in type.GetInterfaces()) found = found ?? parent.GetProperty(name);
            return found;
        }
    }
}
