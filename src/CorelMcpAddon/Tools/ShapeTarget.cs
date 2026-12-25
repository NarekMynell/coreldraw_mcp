using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using CorelMcp.Json;
using CorelMcp.Corel;
using corel = Corel.Interop.VGCore;

namespace CorelMcp.Tools
{
    /// <summary>
    /// Shared helpers for tools that act on existing shapes: resolving which shapes a call
    /// targets, and turning tool arguments into CorelDRAW colours.
    /// </summary>
    public static class ShapeTarget
    {
        /// <summary>
        /// Resolve the shapes a tool call applies to. Runs on the CorelDRAW thread.
        ///
        /// Precedence: an explicit "indices" list, then "index", then name/type/all filters
        /// inside the target container (the layer named by "layer", or the group named by
        /// "group", otherwise the active layer), otherwise the current selection.
        /// </summary>
        public static List<corel.Shape> Resolve(JsonObject args)
        {
            var indices = ParseIndices(args);
            if (indices != null)
            {
                var groupPath = ToolArgs.String(args, "group", null);
                var targetLayer = ResolveLayer(args);
                if (!string.IsNullOrEmpty(groupPath))
                {
                    var container = FindByPath(targetLayer, groupPath);
                    return ResolveIndices(container.Shapes, "group '" + groupPath + "'", indices);
                }
                return ResolveIndices(targetLayer.Shapes, "layer '" + targetLayer.Name + "'", indices);
            }

            var index = ToolArgs.Int(args, "index", 0);
            var name = ToolArgs.String(args, "name", null);
            var type = ToolArgs.String(args, "type", null);
            var all = ToolArgs.Bool(args, "all", false);

            var group = ToolArgs.String(args, "group", null);
            var hasSelector = index > 0 || all || !string.IsNullOrEmpty(name) || !string.IsNullOrEmpty(type);
            if (!hasSelector)
            {
                if (!string.IsNullOrEmpty(group) || !string.IsNullOrEmpty(ToolArgs.String(args, "layer", null)))
                    throw new ToolArgumentException(
                        "'layer' and 'group' only say where to look. Say which shapes: 'all': true for every one there, " +
                        "or 'indices', 'index', 'name' or 'type'.");
                return Selection();
            }

            var layer = ResolveLayer(args);

            if (!string.IsNullOrEmpty(group))
            {
                var container = FindByPath(layer, group);
                return ResolveIn(container.Shapes, "group '" + group + "'", index, name, type);
            }

            return ResolveIn(layer.Shapes, "layer '" + layer.Name + "'", index, name, type);
        }

        /// <summary>The one shape a call names, by its index or its name; of several with that name, the top one.</summary>
        /// <param name="index">Which one it is, where the call looks.</param>
        internal static corel.Shape ResolveOne(JsonObject args, out int index)
        {
            index = ToolArgs.Int(args, "index", 0);
            if (index <= 0 && string.IsNullOrEmpty(ToolArgs.String(args, "name", null)))
                throw new ToolArgumentException("Say which shape: 'index' or 'name'.");
            var shape = Resolve(args)[0];
            if (index > 0) return shape;
            var group = ToolArgs.String(args, "group", null);
            var layer = ResolveLayer(args);
            index = CorelJson.IndexIn(string.IsNullOrEmpty(group) ? layer.Shapes : FindByPath(layer, group).Shapes, shape);
            return shape;
        }

        /// <summary>
        /// The "indices" argument as a list of 1-based indices, or null when it is absent.
        /// Duplicates are dropped, first occurrence wins. Runs on any thread; no COM access.
        /// </summary>
        public static List<int> ParseIndices(JsonObject args)
        {
            var token = args?["indices"];
            if (token == null || token.Type == JsonType.Null) return null;

            var array = token as JsonArray;
            if (array == null)
                throw new ToolArgumentException("'indices' must be an array of 1-based shape indices.");

            return ParseIndexArray(array);
        }

        /// <summary>Parse a JSON array of 1-based shape indices; duplicates are dropped.</summary>
        public static List<int> ParseIndexArray(JsonArray array)
        {
            if (array == null)
                throw new ToolArgumentException("'indices' must be an array of 1-based shape indices.");

            var result = new List<int>();
            var seen = new HashSet<int>();
            foreach (var item in array)
            {
                double value;
                if (item == null)
                    throw new ToolArgumentException("'indices' must contain numbers.");
                if (item.Type == JsonType.Integer || item.Type == JsonType.Float)
                    value = item.Value<double>();
                else if (!double.TryParse(item.AsString(), NumberStyles.Any, CultureInfo.InvariantCulture, out value))
                    throw new ToolArgumentException("'indices' must contain numbers.");

                var index = (int)Math.Round(value);
                if (index < 1)
                    throw new ToolArgumentException(
                        "'indices' contains " + value + "; shape indices are 1-based.");

                if (seen.Add(index)) result.Add(index);
            }

            if (result.Count == 0)
                throw new ToolArgumentException("'indices' must contain at least one index.");

            return result;
        }

        /// <summary>Materialise a list of 1-based indices from one container.</summary>
        private static List<corel.Shape> ResolveIndices(corel.Shapes shapes, string where, List<int> indices)
        {
            var result = new List<corel.Shape>();
            int count = shapes.Count;

            foreach (var index in indices)
            {
                if (index > count)
                    throw new ToolArgumentException(
                        "No shape at index " + index + " in " + where + " (" + count + " objects).");

                corel.Shape shape = null;
                try { shape = shapes[index]; } catch { }
                if (shape == null)
                    throw new ToolArgumentException("No shape at index " + index + " in " + where + ".");
                result.Add(shape);
            }

            return result;
        }

        /// <summary>
        /// Like <see cref="Resolve"/>, but for tools that need a CorelDRAW selection or a
        /// ShapeRange: CorelDRAW can only put top-level objects into a selection, so objects
        /// inside a group are refused with a clear message instead of a COM failure.
        /// </summary>
        public static List<corel.Shape> ResolveForSelection(JsonObject args)
        {
            var group = ToolArgs.String(args, "group", null);
            if (!string.IsNullOrEmpty(group))
                throw new ToolArgumentException(
                    "Objects inside group '" + group + "' cannot be put into a CorelDRAW selection. " +
                    "Ungroup it first, or address the group itself.");
            return Resolve(args);
        }

        /// <summary>Whether a call names shapes, or a place where they are, by any argument of the selector.</summary>
        internal static bool IsNamed(JsonObject args)
        {
            return IsChosen(args)
                || !string.IsNullOrEmpty(ToolArgs.String(args, "layer", null))
                || !string.IsNullOrEmpty(ToolArgs.String(args, "group", null));
        }

        /// <summary>Whether it says which shapes there.</summary>
        internal static bool IsChosen(JsonObject args)
        {
            var indices = args?["indices"];
            return indices != null && indices.Type != JsonType.Null
                || ToolArgs.Int(args, "index", 0) > 0
                || !string.IsNullOrEmpty(ToolArgs.String(args, "name", null))
                || !string.IsNullOrEmpty(ToolArgs.String(args, "type", null))
                || ToolArgs.Bool(args, "all", false);
        }

        /// <summary>
        /// The shapes a picture or an export is of. A layer alone means all that is on it: nothing there is changed, so
        /// the call needn't say "all" too.
        /// </summary>
        internal static List<corel.Shape> ResolveToShow(JsonObject args)
        {
            if (IsNamed(args) && !IsChosen(args))
            {
                var whole = new JsonObject { ["all"] = true };
                foreach (var one in args.Keys)
                    if (one != "all") whole[one] = args[one];
                args = whole;
            }
            return ResolveForSelection(args);
        }

        /// <summary>
        /// Make these the selection. CorelDRAW leaves out what is locked or hidden and says nothing of it: "the
        /// selection" would then be written without them.
        /// </summary>
        /// <returns>What it left out though nothing of these is locked or hidden, in words; null when it took them all.</returns>
        internal static string Select(corel.Document doc, List<corel.Shape> shapes)
        {
            ToRange(shapes).CreateSelection();
            var held = CorelJson.SafeInt(() => doc.SelectionRange.Count);
            if (held == null || held >= shapes.Count) return null;
            var closed = shapes.Count(IsClosed);
            if (held == 0 || closed > 0)
                throw new InvalidOperationException(
                    "CorelDRAW selects " + held + " of the " + shapes.Count + " shapes, and nothing else would go out" +
                    (closed == 0 ? "." : ": " + closed + " of them " + (closed == 1 ? "is" : "are") + " locked or hidden, or " +
                     "on a layer that is (list_layers). Unlock them first: set_locked, set_layer."));
            var taken = new HashSet<int?>(CaptureSelection(doc).Select(one => CorelJson.SafeInt(() => one.StaticID)));
            var left = shapes.Where(one => !taken.Contains(CorelJson.SafeInt(() => one.StaticID))).Select(Called).ToList();
            return "CorelDRAW takes " + held + " of the " + shapes.Count + " shapes" +
                   (left.Count == 0 ? "" : " and leaves out " + string.Join(", ", left.Take(10)) + (left.Count > 10 ? ", ..." : "")) +
                   ". An effect goes out with the shape it is on; anything else of them is missing.";
        }

        private static string Called(corel.Shape shape)
        {
            var name = CorelJson.Safe(() => shape.Name);
            return string.IsNullOrEmpty(name) ? "a " + CorelJson.Safe(() => CorelJson.ShapeTypeName(shape.Type)) + " without a name"
                : "'" + name + "'";
        }

        private static bool IsClosed(corel.Shape shape)
        {
            return CorelJson.Safe(() => shape.Locked || !shape.Visible || !shape.Layer.Editable || !shape.Layer.Visible
                ? "closed" : null) != null;
        }

        /// <summary>The layer a tool call targets: "layer" when given, otherwise the active one.</summary>
        public static corel.Layer ResolveLayer(JsonObject args)
        {
            var name = ToolArgs.String(args, "layer", null);
            if (!string.IsNullOrEmpty(name)) return LayerTools.FindLayer(name);

            var layer = DocumentTools.RequireActiveDocument().ActiveLayer;
            if (layer == null) throw new InvalidOperationException("The active document has no active layer.");
            return layer;
        }

        /// <summary>
        /// Walk a "A / B" group path down from the layer's own objects. Every element is either
        /// an object name or "[n]" for the n-th object of the container, which is how
        /// list_objects reports objects that carry no name.
        /// </summary>
        public static corel.Shape FindByPath(corel.Layer layer, string path)
        {
            if (layer == null) throw new InvalidOperationException("The active document has no active layer.");

            corel.Shape current = null;
            var shapes = layer.Shapes;
            foreach (var element in SplitPath(path))
            {
                current = FindIn(shapes, element);
                if (current == null)
                    throw new ToolArgumentException("No object '" + element + "' in path '" + path + "'.");
                shapes = current.Shapes;
            }

            if (current == null) throw new ToolArgumentException("'group' path is empty.");
            return current;
        }

        /// <summary>
        /// Resolve a path as reported by list_objects, which starts with the layer name
        /// ("Layer / Group / Object"). A leading layer name selects that layer and is dropped;
        /// otherwise the path is relative to the active layer (or the "layer" argument).
        /// </summary>
        public static corel.Shape FindByListPath(JsonObject args, string path)
        {
            var parts = SplitPath(path);
            if (parts.Count == 0) throw new ToolArgumentException("'path' is empty.");

            var layer = ResolveLayer(args);
            var rest = parts;
            try
            {
                layer = LayerTools.FindLayer(parts[0]);
                rest = parts.GetRange(1, parts.Count - 1);
            }
            catch (ToolArgumentException)
            {
                // The first element is an object, not a layer: keep it in the relative path.
            }

            if (rest.Count == 0)
                throw new ToolArgumentException(
                    "'path' must name an object or a group, not just a layer.");
            return FindByPath(layer, string.Join(" / ", rest.ToArray()));
        }

        /// <summary>Split "A / B" into its elements, dropping empty segments.</summary>
        public static List<string> SplitPath(string path)
        {
            var parts = new List<string>();
            foreach (var raw in (path ?? string.Empty).Split('/'))
            {
                var piece = raw.Trim();
                if (piece.Length > 0) parts.Add(piece);
            }
            return parts;
        }

        private static corel.Shape FindIn(corel.Shapes shapes, string element)
        {
            int count = shapes.Count;

            // "[3]" addresses the third object of the container, for objects with no name.
            if (element.Length > 2 && element[0] == '[' && element[element.Length - 1] == ']')
            {
                int index;
                if (int.TryParse(element.Substring(1, element.Length - 2), out index) &&
                    index >= 1 && index <= count)
                    return shapes[index];
                return null;
            }

            for (var i = 1; i <= count; i++)
            {
                corel.Shape shape = null;
                try { shape = shapes[i]; } catch { }
                if (shape != null && string.Equals(shape.Name, element, StringComparison.Ordinal)) return shape;
            }
            return null;
        }

        private static List<corel.Shape> ResolveIn(corel.Shapes shapes, string where, int index, string name, string type)
        {
            var result = new List<corel.Shape>();
            int count = shapes.Count;

            if (index > 0)
            {
                if (index > count)
                    throw new ToolArgumentException(
                        "No shape at index " + index + " in " + where + " (" + count + " objects).");
                result.Add(shapes[index]);
                return result;
            }

            for (var i = 1; i <= count; i++)
            {
                corel.Shape shape = null;
                try { shape = shapes[i]; } catch { }
                if (shape == null) continue;

                if (!string.IsNullOrEmpty(name) &&
                    !string.Equals(shape.Name, name, StringComparison.Ordinal)) continue;

                if (!string.IsNullOrEmpty(type) &&
                    !string.Equals(CorelJson.ShapeTypeName(shape.Type), type, StringComparison.OrdinalIgnoreCase)) continue;

                result.Add(shape);
            }

            if (result.Count == 0) throw new ToolArgumentException("No shapes matched in " + where + ".");
            return result;
        }

        /// <summary>The current selection, as a list.</summary>
        private static List<corel.Shape> Selection()
        {
            var result = new List<corel.Shape>();
            var doc = DocumentTools.RequireActiveDocument();
            var range = doc.SelectionRange;
            if (range != null && range.Count > 0)
            {
                for (var i = 1; i <= range.Count; i++)
                {
                    corel.Shape shape = null;
                    try { shape = range[i]; } catch { }
                    if (shape != null) result.Add(shape);
                }
            }

            if (result.Count == 0)
                throw new ToolArgumentException(
                    "Nothing selected and no 'index', 'name', 'type' or 'all' given. " +
                    "Select shapes in CorelDRAW, or pass a selector.");

            return result;
        }

        /// <summary>Build a ShapeRange from shapes so boolean/group operations can be used.</summary>
        public static corel.ShapeRange ToRange(List<corel.Shape> shapes)
        {
            var range = CorelBridge.Application.CreateShapeRange();
            foreach (var shape in shapes) range.Add(shape);
            return range;
        }

        /// <summary>
        /// Snapshot the current selection. Used by tools that must select something else for a
        /// moment (a block preview) and then put the user's highlight back.
        /// </summary>
        public static List<corel.Shape> CaptureSelection(corel.Document doc)
        {
            var result = new List<corel.Shape>();
            var range = doc == null ? null : doc.SelectionRange;
            if (range == null) return result;

            for (var i = 1; i <= range.Count; i++)
            {
                corel.Shape shape = null;
                try { shape = range[i]; } catch { }
                if (shape != null) result.Add(shape);
            }
            return result;
        }

        /// <summary>
        /// Put a captured selection back. Best effort: a locked layer or shape can refuse the
        /// selection, and that must not fail the tool that borrowed the selection.
        /// </summary>
        public static void RestoreSelection(corel.Document doc, List<corel.Shape> shapes)
        {
            if (doc == null) return;
            try
            {
                if (shapes == null || shapes.Count == 0) doc.ClearSelection();
                else ToRange(shapes).CreateSelection();
            }
            catch (Exception ex)
            {
                Log.Warn("Could not restore the previous CorelDRAW selection: " + ex.Message);
            }
        }

        /// <summary>
        /// Parse a colour from tool arguments. Accepted forms:
        ///   "color": "#RRGGBB" (or "RRGGBB"), "cmyk": "C,M,Y,K", "gray": 0-100, and "spot": a spot colour's name, beside
        ///   which "cmyk" or "color" is how one looks that no palette has.
        /// </summary>
        public static corel.Color ResolveColor(JsonObject args)
        {
            var app = CorelBridge.Application;
            var cmyk = ToolArgs.String(args, "cmyk", null);
            var hex = ToolArgs.String(args, "color", null);

            var said = new[] { "color", "cmyk", "gray" }.Where(args.ContainsKey).ToArray();
            if (said.Length > 1)
                throw new ToolArgumentException("One colour is asked for: give '" + string.Join("' or '", said) + "', one of them.");

            var spot = ToolArgs.String(args, "spot", null);
            if (spot != null) return Spot(spot, args);

            if (cmyk != null)
            {
                var inks = Inks(cmyk);
                return app.CreateCMYKColor(inks[0], inks[1], inks[2], inks[3]);
            }

            if (args.ContainsKey("gray"))
            {
                // CorelDRAW counts its greys from 0 (black) to 255 (white).
                var white = Percent(ToolArgs.Number(args, "gray").ToString(CultureInfo.InvariantCulture), "gray");
                return app.CreateGrayColor((int)Math.Round(white * 255 / 100, MidpointRounding.AwayFromZero));
            }

            if (hex != null)
            {
                var lights = Lights(hex);
                return app.CreateRGBColor(lights[0], lights[1], lights[2]);
            }

            throw new ToolArgumentException("No colour given. Use 'color' (hex), 'cmyk' (\"C,M,Y,K\") or 'gray' (0-100).");
        }

        /// <summary>
        /// The spot colour of this name. What <paramref name="look"/> has as "cmyk" or "color" is how one looks that no palette has.
        /// </summary>
        internal static corel.Color Spot(string name, JsonObject look)
        {
            if (look.ContainsKey("gray")) throw new ToolArgumentException("How a spot colour looks is said by 'cmyk' or 'color', not 'gray'.");
            var cmyk = ToolArgs.String(look, "cmyk", null);
            var hex = ToolArgs.String(look, "color", null);
            return SpotColors.Find(name, cmyk != null ? SpotColors.Look("CMYK", Inks(cmyk).Select(one => one / 100.0).ToArray())
                : hex != null ? SpotColors.Look("RGB", Lights(hex).Select(one => one / 255.0).ToArray()) : null);
        }

        /// <summary>The four inks of "C,M,Y,K", in whole percents.</summary>
        private static int[] Inks(string cmyk)
        {
            var parts = cmyk.Split(',');
            if (parts.Length != 4)
                throw new ToolArgumentException("'cmyk' must be four values, e.g. \"0,80,60,10\".");
            return parts.Select(one => ParsePercent(one, "cmyk")).ToArray();
        }

        /// <summary>Red, green and blue of "#RRGGBB", "RRGGBB" or "#RGB", from 0 to 255.</summary>
        private static int[] Lights(string hex)
        {
            var text = hex.Trim().TrimStart('#');
            if (text.Length == 3)
                text = new string(new[] { text[0], text[0], text[1], text[1], text[2], text[2] });
            if (text.Length != 6)
                throw new ToolArgumentException("'color' must be hex like \"#FFCC00\" or \"FFCC00\".");
            try
            {
                return new[] { 0, 2, 4 }
                    .Select(at => int.Parse(text.Substring(at, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture)).ToArray();
            }
            catch (FormatException)
            {
                throw new ToolArgumentException("'color' must be hex like \"#FFCC00\".");
            }
        }

        /// <summary>A whole percent, as CorelDRAW counts its inks.</summary>
        private static int ParsePercent(string text, string source)
        {
            return (int)Math.Round(Percent(text, source), MidpointRounding.AwayFromZero);
        }

        private static double Percent(string text, string source)
        {
            double value;
            if (!double.TryParse(text.Trim().TrimEnd('%'), NumberStyles.Float, CultureInfo.InvariantCulture, out value) ||
                double.IsNaN(value))
                throw new ToolArgumentException("'" + source + "' contains a non-numeric value: \"" + text + "\".");
            return Math.Max(0, Math.Min(100, value));
        }

        /// <summary>
        /// The colour a tool calls by its own name <paramref name="key"/>, for <see cref="ResolveColor"/>: hex, or
        /// "C,M,Y,K" as a print shop mixes it.
        /// </summary>
        public static JsonObject WithColor(JsonObject args, string key)
        {
            var said = ToolArgs.String(args, key, null);
            if (string.IsNullOrWhiteSpace(said))
                throw new ToolArgumentException("Missing colour argument '" + key + "'.");
            return new JsonObject { [said.Contains(",") ? "cmyk" : "color"] = said };
        }

        /// <summary>Apply an action to every resolved shape and report how many were changed.</summary>
        public static JsonObject Apply(JsonObject args, Action<corel.Shape> action)
        {
            var shapes = Resolve(args);
            foreach (var shape in shapes) action(shape);
            return new JsonObject { ["shapesChanged"] = shapes.Count };
        }
    }
}
