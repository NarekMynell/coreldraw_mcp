using System;
using System.Collections.Generic;
using CorelMcp.Json;
using corel = Corel.Interop.VGCore;

namespace CorelMcp.Tools
{
    /// <summary>Conversion helpers between VGCore objects and JSON.</summary>
    public static class CorelJson
    {
        public static string ShapeTypeName(corel.cdrShapeType type)
        {
            switch (type)
            {
                case corel.cdrShapeType.cdrRectangleShape: return "rectangle";
                case corel.cdrShapeType.cdrEllipseShape: return "ellipse";
                case corel.cdrShapeType.cdrCurveShape: return "curve";
                case corel.cdrShapeType.cdrPolygonShape: return "polygon";
                case corel.cdrShapeType.cdrBitmapShape: return "bitmap";
                case corel.cdrShapeType.cdrTextShape: return "text";
                case corel.cdrShapeType.cdrGroupShape: return "group";
                case corel.cdrShapeType.cdrSelectionShape: return "selection";
                case corel.cdrShapeType.cdrGuidelineShape: return "guideline";
                case corel.cdrShapeType.cdrBlendGroupShape: return "blend";
                case corel.cdrShapeType.cdrExtrudeGroupShape: return "extrude";
                default: return type.ToString();
            }
        }

        public static JsonObject ShapeToJson(corel.Shape shape, int index)
        {
            var json = new JsonObject
            {
                ["index"] = index,
                ["type"] = ShapeTypeName(shape.Type),
                ["name"] = Safe(() => shape.Name),
                // Its bottom left corner. PositionX and PositionY follow the document's reference point.
                ["positionX"] = SafeNumber(() => shape.LeftX),
                ["positionY"] = SafeNumber(() => shape.BottomY),
                ["width"] = SafeNumber(() => shape.SizeWidth),
                ["height"] = SafeNumber(() => shape.SizeHeight)
            };

            if (shape.Type == corel.cdrShapeType.cdrTextShape)
            {
                var text = Safe(() => shape.Text?.Story?.Text);
                if (text != null) json["text"] = text;
            }
            return json;
        }

        /// <summary>A shape with its index on the layer it is on.</summary>
        public static JsonObject ShapeWhereItIs(corel.Shape shape)
        {
            return ShapeToJson(shape, IndexOn(Safe(() => shape.Layer), shape));
        }

        public static JsonObject DocumentToJson(corel.Document document, bool makeActive)
        {
            if (document == null) return null;
            var path = Safe(() => document.FullFileName);
            var json = new JsonObject
            {
                ["name"] = Safe(() => document.Name),
                ["fileName"] = Safe(() => document.FileName),
                ["path"] = string.IsNullOrEmpty(path) ? null : path,
                ["active"] = makeActive,
                ["unit"] = Safe(() => document.Unit.ToString()),
                ["pages"] = SafeNumber(() => document.Pages.Count),
                ["origin"] = "page bottom-left corner, Y up; a shape's position is its own bottom-left corner"
            };
            var older = CdrVersion.Older(document);
            if (older != null)
            {
                json["fileVersion"] = CdrVersion.Name(older.Value);
                json["note"] = "Saving writes the file anew for this CorelDRAW, and version " +
                               CdrVersion.Name(older.Value) + " can't open it then: save_document_as with 'version' " +
                               "writes a copy that it can.";
            }
            return json;
        }

        public static JsonObject PageToJson(corel.Page page)
        {
            var json = new JsonObject
            {
                ["index"] = SafeNumber(() => page.Index),
                ["name"] = Safe(() => page.Name),
                ["width"] = SafeNumber(() => page.SizeWidth),
                ["height"] = SafeNumber(() => page.SizeHeight)
            };
            // Where its bottom left corner is, when that is not at 0, 0: somebody moved the rulers' zero, or another
            // page is the active one.
            var left = SafeNumber(() => page.LeftX) ?? 0;
            var bottom = SafeNumber(() => page.BottomY) ?? 0;
            if (Math.Abs(left) > 0.0001 || Math.Abs(bottom) > 0.0001)
            {
                json["left"] = left;
                json["bottom"] = bottom;
            }
            return json;
        }

        /// <summary>Enumerate the shapes of a collection into a JSON array.</summary>
        public static JsonArray ShapesToJson(corel.Shapes shapes)
        {
            int total;
            return ShapesToJson(shapes, int.MaxValue, out total);
        }

        /// <summary>
        /// Enumerate at most <paramref name="limit"/> shapes. <paramref name="total"/> is the real
        /// collection size, so a caller can report truncation without walking every shape.
        /// </summary>
        public static JsonArray ShapesToJson(corel.Shapes shapes, int limit, out int total)
        {
            var array = new JsonArray();
            total = 0;
            if (shapes == null) return array;

            int count = shapes.Count;
            total = count;
            int last = limit < 0 ? 0 : Math.Min(count, limit);
            for (int i = 1; i <= last; i++)
            {
                corel.Shape shape = null;
                try { shape = shapes[i]; } catch { }
                if (shape != null) array.Add(ShapeToJson(shape, i));
            }
            return array;
        }

        /// <summary>
        /// One layer as list_layers and get_document_state report it. <paramref name="shapeCount"/>
        /// is the layer's shape total, or 0 when CorelDRAW cannot read it.
        /// </summary>
        public static JsonObject LayerToJson(corel.Layer layer, int index, string activeName, out int shapeCount)
        {
            var name = Safe(() => layer.Name);
            shapeCount = SafeInt(() => layer.Shapes.Count) ?? 0;
            return new JsonObject
            {
                ["index"] = index,
                ["name"] = name,
                ["visible"] = SafeInt(() => layer.Visible ? 1 : 0) == 1,
                ["editable"] = SafeInt(() => layer.Editable ? 1 : 0) == 1,
                ["printable"] = SafeInt(() => layer.Printable ? 1 : 0) == 1,
                ["active"] = activeName != null && string.Equals(name, activeName, StringComparison.Ordinal),
                ["shapeCount"] = shapeCount
            };
        }

        public static T Safe<T>(Func<T> getter) where T : class
        {
            try { return getter(); } catch { return null; }
        }

        public static double? SafeNumber(Func<double> getter)
        {
            try { return getter(); } catch { return null; }
        }

        public static int? SafeInt(Func<int> getter)
        {
            try { return getter(); } catch { return null; }
        }

        /// <summary>
        /// 1-based index of a shape on a layer, or -1 when it cannot be found.
        ///
        /// A freshly created shape does not necessarily land at the end of the layer's
        /// Shapes collection, so the index is looked up through the stable StaticID
        /// instead of assuming a position.
        /// </summary>
        public static int IndexOn(corel.Layer layer, corel.Shape shape)
        {
            return IndexIn(layer?.Shapes, shape);
        }

        /// <summary>The same among the shapes of a layer or of a group.</summary>
        internal static int IndexIn(corel.Shapes shapes, corel.Shape shape)
        {
            if (shapes == null || shape == null) return -1;

            var id = SafeInt(() => shape.StaticID);
            if (id == null) return -1;

            int count = shapes.Count;
            for (int i = 1; i <= count; i++)
            {
                corel.Shape candidate = null;
                try { candidate = shapes[i]; } catch { }
                if (candidate == null) continue;
                if (SafeInt(() => candidate.StaticID) == id) return i;
            }
            return -1;
        }

        /// <summary>Find a shape on a layer by 1-based index or by name.</summary>
        public static corel.Shape FindShape(corel.Layer layer, int index, string name)
        {
            if (layer == null) return null;
            if (index > 0) return layer.Shapes[index];
            if (string.IsNullOrEmpty(name)) return null;
            int count = layer.Shapes.Count;
            for (int i = 1; i <= count; i++)
            {
                var candidate = layer.Shapes[i];
                if (candidate != null && string.Equals(candidate.Name, name, StringComparison.Ordinal))
                    return candidate;
            }
            return null;
        }
    }
}
