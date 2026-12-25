using System;
using CorelMcp.Json;
using CorelMcp.Corel;
using corel = Corel.Interop.VGCore;

namespace CorelMcp.Tools
{
    /// <summary>Selection tools.</summary>
    public static class SelectTools
    {
        public static void Register(ToolRegistry registry)
        {
            registry.Define(
                "select_shapes",
                "Select shapes in CorelDRAW so that the user sees them highlighted. Most tools no " +
                "longer need a prior selection: they take the same selector, including 'indices'. " +
                "Give 'indices' to select several specific shapes at once, or index / name / type, " +
                "or all=true for the whole active layer.",
                Schema.Target(),
                args => CorelBridge.Run<JsonValue>(() =>
                {
                    var shapes = ShapeTarget.ResolveForSelection(args);
                    var range = CorelBridge.Application.CreateShapeRange();
                    foreach (var shape in shapes) range.Add(shape);
                    range.CreateSelection();
                    return new JsonObject { ["selected"] = shapes.Count };
                }));

            registry.Define(
                "clear_selection",
                "Deselect everything in the document. Tools that take no shape selector then have nothing to act on until something is selected again.",
                Schema.Object(new JsonObject()),
                args => CorelBridge.Run<JsonValue>(() =>
                {
                    DocumentTools.RequireActiveDocument().ClearSelection();
                    return new JsonObject { ["selected"] = 0 };
                }));

            registry.Define(
                "get_selection",
                "List the shapes currently selected in CorelDRAW.",
                Schema.Object(new JsonObject()),
                args => CorelBridge.Run<JsonValue>(() =>
                {
                    var range = DocumentTools.RequireActiveDocument().SelectionRange;
                    var array = new JsonArray();
                    if (range != null && range.Count > 0)
                    {
                        for (var i = 1; i <= range.Count; i++)
                        {
                            corel.Shape shape = null;
                            try { shape = range[i]; } catch { }
                            if (shape != null) array.Add(CorelJson.ShapeToJson(shape, i));
                        }
                    }
                    return new JsonObject { ["count"] = array.Count, ["shapes"] = array };
                }));
        }

    }

    /// <summary>Boolean / shaping operations on the current selection.</summary>
    public static class BooleanTools
    {
        public static void Register(ToolRegistry registry)
        {
            registry.Define(
                "combine_shapes",
                "Combine two or more shapes into a single curve.",
                Schema.Target(),
                args => CorelBridge.Run<JsonValue>(() =>
                {
                    var shapes = SelectionOrIndices(args);
                    var made = ShapeTarget.ToRange(shapes).Combine();
                    return new JsonObject { ["combined"] = shapes.Count, ["result"] = CorelJson.ShapeWhereItIs(made) };
                }));

            registry.Define(
                "break_apart_shapes",
                "Break shapes apart: a curve into a shape for each sub-path, a text into its lines, words " +
                "or letters.",
                Schema.Target(),
                args => CorelBridge.Run<JsonValue>(() =>
                {
                    var shapes = ShapeTarget.ResolveForSelection(args);
                    var parts = ShapeTarget.ToRange(shapes).BreakApartEx();
                    return new JsonObject { ["brokenApart"] = shapes.Count, ["into"] = parts.Count };
                }));

            registry.Define(
                "weld_shapes",
                "Weld two or more shapes into one.",
                Schema.Target(),
                args => CorelBridge.Run<JsonValue>(() =>
                    Merge(args, "weld", (source, target) => source.Weld(target, false, false))));

            registry.Define(
                "trim_shapes",
                "Cut the first shape out of each of the others; the first one is gone afterwards. " +
                "'indices' say which comes first.",
                Schema.Target(),
                args => CorelBridge.Run<JsonValue>(() => Trim(SelectionOrIndices(args))));

            registry.Define(
                "intersect_shapes",
                "Keep only the intersection of two or more shapes.",
                Schema.Target(),
                args => CorelBridge.Run<JsonValue>(() =>
                    Merge(args, "intersect", (source, target) => source.Intersect(target, false, false))));

            registry.Define(
                "fillet_shape",
                "Round the corners (nodes) of the selected curves.",
                Schema.Required(("radius", Schema.Number("Corner radius in document units."))).WithTarget(),
                args =>
                {
                    var radius = ToolArgs.Number(args, "radius");
                    if (radius <= 0) throw new ToolArgumentException("'radius' must be positive.");
                    return CorelBridge.Run<JsonValue>(() =>
                        ShapeTarget.Apply(args, shape => shape.Fillet(radius, true)));
                });

            registry.Define(
                "chamfer_shape",
                "Chamfer (cut) the corners of the selected curves.",
                Schema.Required(("distanceA", Schema.Number("Chamfer distance along the first edge, in document units."))).WithTarget(
                    ("distanceB", Schema.Number("Chamfer distance B. Defaults to A."))),
                args =>
                {
                    var a = ToolArgs.Number(args, "distanceA");
                    var b = ToolArgs.Number(args, "distanceB", a);
                    if (a <= 0 || b <= 0) throw new ToolArgumentException("Chamfer distances must be positive.");
                    return CorelBridge.Run<JsonValue>(() =>
                        ShapeTarget.Apply(args, shape => shape.Chamfer(a, b, true)));
                });

            registry.Define(
                "scallop_shape",
                "Scallop the corners of the selected curves.",
                Schema.Required(("radius", Schema.Number("Scallop radius in document units."))).WithTarget(),
                args =>
                {
                    var radius = ToolArgs.Number(args, "radius");
                    if (radius <= 0) throw new ToolArgumentException("'radius' must be positive.");
                    return CorelBridge.Run<JsonValue>(() =>
                    {
                        var shapes = ShapeTarget.ResolveForSelection(args);
                        ShapeTarget.ToRange(shapes).Scallop(radius, true);
                        return new JsonObject { ["scalloped"] = shapes.Count };
                    });
                });
        }

        private static System.Collections.Generic.List<corel.Shape> SelectionOrIndices(JsonObject args)
        {
            var shapes = ShapeTarget.ResolveForSelection(args);
            if (shapes.Count < 2)
                throw new ToolArgumentException(
                    "Select at least two shapes first, or pass 'indices' with at least two entries.");
            return shapes;
        }

        /// <summary>One shape out of all of them: what each step makes goes into the next.</summary>
        private static JsonValue Merge(JsonObject args, string name, System.Func<corel.Shape, corel.Shape, corel.Shape> operation)
        {
            var shapes = SelectionOrIndices(args);
            var made = shapes[0];
            for (var i = 1; i < shapes.Count; i++)
            {
                made = operation(made, shapes[i]);
                if (made == null)
                    throw new InvalidOperationException(
                        "CorelDRAW made nothing of it (" + name + ", at shape " + (i + 1) + " of " + shapes.Count +
                        "): the shapes may have no common area. Look at what is left before you go on.");
            }
            return new JsonObject
            {
                ["operation"] = name, ["shapes"] = shapes.Count, ["result"] = CorelJson.ShapeWhereItIs(made)
            };
        }

        /// <summary>
        /// The first shape cut out of each of the others. It stays until the last one is cut: what a cut gives back is the
        /// shape that was cut, and never what cuts the next.
        /// </summary>
        private static JsonValue Trim(System.Collections.Generic.List<corel.Shape> shapes)
        {
            var cutter = shapes[0];
            var left = new System.Collections.Generic.List<corel.Shape>();
            for (var i = 1; i < shapes.Count; i++)
            {
                var rest = cutter.Trim(shapes[i], true, false);
                if (rest != null) left.Add(rest);
            }
            cutter.Delete();
            var results = new JsonArray();
            foreach (var shape in left) results.Add(CorelJson.ShapeWhereItIs(shape));
            var said = new JsonObject
            {
                ["operation"] = "trim", ["cut"] = shapes.Count - 1, ["results"] = results
            };
            if (left.Count < shapes.Count - 1)
                said["note"] = "CorelDRAW gave nothing back for " + (shapes.Count - 1 - left.Count) + " of them: such a " +
                               "shape lies whole under the first one, or clear of it. Look at what is left.";
            return said;
        }
    }
}
