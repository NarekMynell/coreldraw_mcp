using System;
using System.Collections.Generic;
using System.Reflection;
using corel = Corel.Interop.VGCore;

namespace CorelMcp.Tools
{
    /// <summary>
    /// A document's PDF settings, by their names, for they differ between versions. They belong to the document and to
    /// whoever draws in it: what a tool sets for one PDF it sets back.
    /// </summary>
    internal static class PdfSettings
    {
        /// <summary>
        /// Publish with these set, a constant by its name. One that this CorelDRAW lacks or refuses stays as it is, or
        /// nothing is published when it must be so.
        /// </summary>
        public static void With(corel.Document doc, IEnumerable<(string name, object value)> values, bool must,
            Action publish)
        {
            var settings = doc.PDFSettings;
            var before = new List<(string name, object value)>();
            try
            {
                foreach (var one in values)
                {
                    var refused = Set(settings, one.name, one.value, before);
                    if (refused == null) continue;
                    if (must)
                        throw new InvalidOperationException(
                            "This CorelDRAW does not take the PDF setting " + one.name + " = " + one.value + ": " + refused);
                    Log.Warn("PDF setting " + one.name + " was left as it is: " + refused);
                }
                publish();
            }
            finally
            {
                before.Reverse();
                foreach (var one in before) Set(settings, one.name, one.value, null);
            }
        }

        /// <summary>Set one, and note what it was when that changes it; returns why it could not be.</summary>
        private static string Set(object settings, string name, object value, List<(string, object)> before)
        {
            var property = Property(name);
            if (property == null) return "it has none of that name";
            try
            {
                var type = property.PropertyType;
                var wanted = type.IsEnum && value is string constant ? Enum.Parse(type, constant) : value;
                var was = property.GetValue(settings);
                if (Equals(was, wanted)) return null;
                property.SetValue(settings, wanted);
                before?.Add((name, was));
                var now = property.GetValue(settings);
                return Equals(now, wanted) ? null : "it stays " + now;
            }
            catch (Exception ex)
            {
                return (ex.InnerException ?? ex).Message;
            }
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
