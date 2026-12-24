using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using corel = Corel.Interop.VGCore;

namespace CorelMcp.Tools
{
    /// <summary>
    /// A document's PDF settings, by their names, for they differ between versions. They belong to the document and to
    /// whoever draws in it: after a tool's PDF they are what they were, the ones CorelDRAW changes along with another
    /// too (a print shop's standard brings its own colours and fonts).
    /// </summary>
    internal static class PdfSettings
    {
        /// <summary>
        /// Publish with these set, a constant by its name. Without one that must be so nothing is published; one that may be
        /// stays as it is when this CorelDRAW lacks or refuses it.
        /// </summary>
        public static void With(corel.Document doc, IEnumerable<(string name, object value)> must,
            IEnumerable<(string name, object value)> may, Action publish)
        {
            var settings = doc.PDFSettings;
            var before = All(settings);
            try
            {
                foreach (var one in must)
                {
                    var refused = Set(settings, one.name, one.value);
                    if (refused != null)
                        throw new InvalidOperationException(
                            "This CorelDRAW does not take the PDF setting " + one.name + " = " + one.value + ": " + refused);
                }
                foreach (var one in may)
                {
                    var refused = Set(settings, one.name, one.value);
                    if (refused != null) Log.Warn("PDF setting " + one.name + " was left as it is: " + refused);
                }
                publish();
            }
            finally
            {
                Restore(settings, before);
            }
        }

        /// <summary>What every setting is that can be read and set.</summary>
        private static List<(string name, object value)> All(object settings)
        {
            var all = new List<(string, object)>();
            foreach (var property in Types.SelectMany(type => type.GetProperties()))
            {
                if (!property.CanRead || !property.CanWrite || property.GetIndexParameters().Length > 0) continue;
                try { all.Add((property.Name, property.GetValue(settings))); }
                catch (Exception ex) { Log.Warn("PDF setting " + property.Name + " can't be read: " + (ex.InnerException ?? ex).Message); }
            }
            return all;
        }

        /// <summary>Set all that differs back; again, while one set back changes another.</summary>
        private static void Restore(object settings, List<(string name, object value)> before)
        {
            for (var round = 0; round < 3; round++)
            {
                var now = All(settings).ToDictionary(one => one.name, one => one.value);
                var changed = before.Where(one => now.TryGetValue(one.name, out var value) && !Equals(value, one.value)).ToList();
                if (changed.Count == 0) return;
                foreach (var one in changed)
                {
                    var refused = Set(settings, one.name, one.value);
                    if (refused != null && round == 2) Log.Warn("PDF setting " + one.name + " is not what it was: " + refused);
                }
            }
        }

        /// <summary>Set one; returns why it could not be.</summary>
        private static string Set(object settings, string name, object value)
        {
            var property = Property(name);
            if (property == null) return "it has none of that name";
            try
            {
                var type = property.PropertyType;
                var wanted = type.IsEnum && value is string constant ? Enum.Parse(type, constant) : value;
                if (Equals(property.GetValue(settings), wanted)) return null;
                property.SetValue(settings, wanted);
                var now = property.GetValue(settings);
                return Equals(now, wanted) ? null : "it stays " + now;
            }
            catch (Exception ex)
            {
                return (ex.InnerException ?? ex).Message;
            }
        }

        /// <summary>The settings' interface, and those it is made of.</summary>
        private static readonly Type[] Types =
            new[] { typeof(corel.PDFVBASettings) }.Concat(typeof(corel.PDFVBASettings).GetInterfaces()).ToArray();

        private static PropertyInfo Property(string name)
        {
            return Types.Select(type => type.GetProperty(name)).FirstOrDefault(found => found != null);
        }
    }
}
