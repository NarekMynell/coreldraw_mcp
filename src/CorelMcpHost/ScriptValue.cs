using System;
using System.Collections;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using CorelMcp.Json;
using CorelMcp.Tools;
using corel = Corel.Interop.VGCore;

namespace CorelMcp.Host
{
    /// <summary>
    /// What code returned or printed, as JSON a model reads: plain values as they are, anonymous objects and lists
    /// member by member, CorelDRAW's own objects by what tells them apart. Long lists are cut and say so.
    /// </summary>
    internal static class ScriptValue
    {
        private const int MostItems = 200;
        private const int MostDepth = 6;

        public static JsonValue ToJson(object value)
        {
            return ToJson(value, 0);
        }

        private static JsonValue ToJson(object value, int depth)
        {
            if (value == null || value is DBNull) return JsonValue.Null;
            if (value is JsonValue) return (JsonValue)value;
            if (value is string) return (string)value;
            if (value is char) return value.ToString();
            if (value is bool) return (bool)value;
            if (value is Enum) return value.ToString();
            if (value is DateTime) return ((DateTime)value).ToString("s", CultureInfo.InvariantCulture);
            if (value is double || value is float || value is decimal)
                return Round(Convert.ToDouble(value, CultureInfo.InvariantCulture));
            if (value is ulong) return value.ToString();
            if (value is IConvertible) return Convert.ToInt64(value, CultureInfo.InvariantCulture);
            if (depth >= MostDepth) return Name(value);

            var known = Corel(value, depth);
            if (known != null) return known;
            if (Marshal.IsComObject(value)) return Name(value);
            var pairs = value as IDictionary;
            if (pairs != null)
            {
                var json = new JsonObject();
                foreach (DictionaryEntry pair in pairs)
                    json[Convert.ToString(pair.Key, CultureInfo.InvariantCulture)] = ToJson(pair.Value, depth + 1);
                return json;
            }
            var items = value as IEnumerable;
            if (items != null) return List(items, depth);
            return Members(value, depth);
        }

        /// <summary>Coordinates come with the noise of a conversion from inches: a millionth is precise enough.</summary>
        private static JsonValue Round(double value)
        {
            if (double.IsNaN(value) || double.IsInfinity(value)) return value.ToString(CultureInfo.InvariantCulture);
            return Math.Abs(value) < 1e9 ? Math.Round(value, 6) : value;
        }

        private static JsonValue List(IEnumerable items, int depth)
        {
            var array = new JsonArray();
            var left = 0;
            foreach (var item in items)
            {
                if (array.Count < MostItems) array.Add(ToJson(item, depth + 1));
                else left++;
            }
            if (left > 0) array.Add("(" + left.ToString(CultureInfo.InvariantCulture) + " more)");
            return array;
        }

        private static JsonValue Members(object value, int depth)
        {
            var type = value.GetType();
            var json = new JsonObject();
            foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
                if (property.CanRead && property.GetIndexParameters().Length == 0)
                    json[property.Name] = ToJson(property.GetValue(value, null), depth + 1);
            foreach (var field in type.GetFields(BindingFlags.Public | BindingFlags.Instance))
                json[field.Name] = ToJson(field.GetValue(value), depth + 1);
            return json.Count > 0 ? (JsonValue)json : value.ToString();
        }

        /// <summary>The objects a script mostly returns, by what tells them apart; null for any other.</summary>
        private static JsonValue Corel(object value, int depth)
        {
            var shape = value as corel.Shape;
            if (shape != null) return Shape(shape);
            var page = value as corel.Page;
            if (page != null) return CorelJson.PageToJson(page);
            var doc = value as corel.Document;
            if (doc != null)
                return new JsonObject
                {
                    ["document"] = CorelJson.Safe(() => doc.Name),
                    ["path"] = CorelJson.Safe(() => doc.FullFileName),
                    ["pages"] = CorelJson.SafeInt(() => doc.Pages.Count)
                };
            var layer = value as corel.Layer;
            if (layer != null)
                return new JsonObject
                {
                    ["layer"] = CorelJson.Safe(() => layer.Name),
                    ["shapes"] = CorelJson.SafeInt(() => layer.Shapes.Count)
                };
            var color = value as corel.Color;
            if (color != null)
                return new JsonObject
                {
                    ["color"] = CorelJson.Safe(() => color.Name[true]),
                    ["hex"] = CorelJson.Safe(() => color.HexValue)
                };
            var range = value as corel.ShapeRange;
            if (range != null) return List(range.Cast<object>(), depth);
            var shapes = value as corel.Shapes;
            if (shapes != null) return List(shapes.Cast<object>(), depth);
            return null;
        }

        private static JsonObject Shape(corel.Shape shape)
        {
            var json = new JsonObject
            {
                ["id"] = shape.StaticID,
                ["type"] = CorelJson.ShapeTypeName(shape.Type),
                ["x"] = Number(() => shape.LeftX),
                ["y"] = Number(() => shape.BottomY),
                ["width"] = Number(() => shape.SizeWidth),
                ["height"] = Number(() => shape.SizeHeight)
            };
            var name = CorelJson.Safe(() => shape.Name);
            if (!string.IsNullOrEmpty(name)) json["name"] = name;
            if (shape.Type == corel.cdrShapeType.cdrTextShape)
            {
                var text = CorelJson.Safe(() => shape.Text.Story.Text);
                if (text != null) json["text"] = text.Length > 200 ? text.Substring(0, 200) + "..." : text;
            }
            return json;
        }

        private static JsonValue Number(Func<double> read)
        {
            var value = CorelJson.SafeNumber(read);
            return value == null ? JsonValue.Null : Round(value.Value);
        }

        /// <summary>An object's type as the object model names it.</summary>
        private static string Name(object value)
        {
            if (!Marshal.IsComObject(value)) return value.ToString();
            var described = value as IDispatchInfo;
            if (described == null) return "(a COM object)";
            try
            {
                System.Runtime.InteropServices.ComTypes.ITypeInfo info;
                described.GetTypeInfo(0, 0, out info);
                var name = Marshal.GetTypeInfoName(info);
                return "(" + (name.StartsWith("IVG", StringComparison.Ordinal) ? name.Substring(3) : name) + ")";
            }
            catch (COMException)
            {
                return "(a COM object)";
            }
        }

        [ComImport, Guid("00020400-0000-0000-C000-000000000046"),
         InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IDispatchInfo
        {
            [PreserveSig]
            int GetTypeInfoCount(out int count);

            void GetTypeInfo(int index, int locale,
                out System.Runtime.InteropServices.ComTypes.ITypeInfo info);
        }
    }
}
