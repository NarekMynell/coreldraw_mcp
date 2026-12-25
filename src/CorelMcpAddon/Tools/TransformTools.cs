using System;
using CorelMcp.Json;
using CorelMcp.Corel;
using corel = Corel.Interop.VGCore;

namespace CorelMcp.Tools
{
    /// <summary>Geometry transforms, stacking order, grouping and alignment.</summary>
    public static class TransformTools
    {
        public static void Register(ToolRegistry registry)
        {
            registry.Define(
                "set_shape_size",
                "Resize shapes to an absolute width and height, in the document unit. The bottom-left corner " +
                "of each stays where it is.",
                Schema.Required(
                    ("width", Schema.Number("New width, in document units.")),
                    ("height", Schema.Number("New height, in document units."))).WithTarget(),
                args =>
                {
                    var w = ToolArgs.Number(args, "width");
                    var h = ToolArgs.Number(args, "height");
                    if (w <= 0 || h <= 0) throw new ToolArgumentException("'width' and 'height' must be positive.");
                    return CorelBridge.Run<JsonValue>(() =>
                        ShapeTarget.Apply(args, shape => shape.SetSizeEx(shape.LeftX, shape.BottomY, w, h)));
                });

            registry.Define(
                "scale_shape",
                "Scale shapes by a factor around their own centre.",
                Schema.Required(("factor", Schema.Number("Uniform scale factor, e.g. 1.5."))).WithTarget(
                    ("factorY", Schema.Number("Optional separate vertical factor."))),
                args =>
                {
                    var fx = ToolArgs.Number(args, "factor");
                    if (fx <= 0) throw new ToolArgumentException("'factor' must be positive.");
                    var fy = ToolArgs.Number(args, "factorY", fx);
                    if (fy <= 0) throw new ToolArgumentException("'factorY' must be positive.");
                    return CorelBridge.Run<JsonValue>(() =>
                        ShapeTarget.Apply(args, shape => shape.SetSizeEx(
                            shape.CenterX, shape.CenterY, shape.SizeWidth * fx, shape.SizeHeight * fy)));
                });

            registry.Define(
                "move_shape",
                "Move shapes by a relative offset, in the document unit.",
                Schema.WithTarget(
                    ("dx", Schema.Number("Offset to the right, in document units. Default 0.")),
                    ("dy", Schema.Number("Offset upwards, in document units. Default 0."))),
                args =>
                {
                    var dx = ToolArgs.Number(args, "dx", 0);
                    var dy = ToolArgs.Number(args, "dy", 0);
                    if (dx == 0 && dy == 0) throw new ToolArgumentException("Give 'dx' and/or 'dy'.");
                    return CorelBridge.Run<JsonValue>(() =>
                        ShapeTarget.Apply(args, shape => shape.Move(dx, dy)));
                });

            registry.Define(
                "rotate_shape",
                "Rotate shapes by an angle in degrees (counter-clockwise). " +
                "Optionally around an explicit point, otherwise around each shape's centre.",
                Schema.Required(("angle", Schema.Number("Rotation angle in degrees."))).WithTarget(
                    ("centerX", Schema.Number("Optional rotation centre X.")),
                    ("centerY", Schema.Number("Optional rotation centre Y."))),
                args =>
                {
                    var angle = ToolArgs.Number(args, "angle");
                    var hasCenter = args.ContainsKey("centerX");
                    if (hasCenter != args.ContainsKey("centerY"))
                        throw new ToolArgumentException("Give both 'centerX' and 'centerY', or neither.");
                    var cx = ToolArgs.Number(args, "centerX", 0);
                    var cy = ToolArgs.Number(args, "centerY", 0);
                    // Rotate turns a shape round a point that anybody may have moved away from its centre.
                    return CorelBridge.Run<JsonValue>(() =>
                        ShapeTarget.Apply(args, shape => shape.RotateEx(
                            angle, hasCenter ? cx : shape.CenterX, hasCenter ? cy : shape.CenterY)));
                });

            registry.Define(
                "duplicate_shape",
                "Duplicate shapes one or more times, each copy offset from the previous one.",
                Schema.WithTarget(
                    ("count", Schema.Integer("Number of copies. Default 1.")),
                    ("offsetX", Schema.Number("Offset per copy along X. Default 0.")),
                    ("offsetY", Schema.Number("Offset per copy along Y. Default 0."))),
                args =>
                {
                    var count = ToolArgs.Int(args, "count", 1);
                    if (count < 1 || count > 500) throw new ToolArgumentException("'count' must be between 1 and 500.");
                    var ox = ToolArgs.Number(args, "offsetX", 0);
                    var oy = ToolArgs.Number(args, "offsetY", 0);

                    return CorelBridge.Run<JsonValue>(() =>
                    {
                        var shapes = ShapeTarget.Resolve(args);
                        // Together: copied one by one, the lowest of them would lie on top.
                        var current = ShapeTarget.ToRange(shapes);
                        for (var i = 0; i < count; i++) current = current.Duplicate(ox, oy);
                        return new JsonObject { ["duplicated"] = shapes.Count * count, ["from"] = shapes.Count };
                    });
                });

            registry.Define(
                "order_shape",
                "Move shapes in the stacking order: front, back, forward or backward. Several move together, and keep " +
                "their order among themselves.",
                Schema.WithTarget(("position", Schema.Str("front, back, forward or backward. Default front."))),
                args =>
                {
                    var position = ToolArgs.String(args, "position", "front").ToLowerInvariant();
                    return CorelBridge.Run<JsonValue>(() =>
                    {
                        var shapes = ShapeTarget.Resolve(args);
                        var range = ShapeTarget.ToRange(shapes);
                        switch (position)
                        {
                            case "front": range.OrderToFront(); break;
                            case "back": range.OrderToBack(); break;
                            case "forward": range.OrderForwardOne(); break;
                            case "backward": range.OrderBackOne(); break;
                            default: throw new ToolArgumentException("Unknown position '" + position + "'.");
                        }
                        return new JsonObject { ["shapesChanged"] = shapes.Count };
                    });
                });

            registry.Define(
                "group_shapes",
                "Group the shapes that match the selector into a single group. The existing shapes are " +
                "moved into the group unchanged: nothing is deleted or recreated, and their geometry, " +
                "fill, outline, effects and stacking order stay as they are. Give 'group' to group " +
                "objects inside an existing group as a nested group, without ungrouping the parent.",
                Schema.WithTarget(),
                args => CorelBridge.Run<JsonValue>(() =>
                {
                    var shapes = ShapeTarget.Resolve(args);
                    if (shapes.Count < 2) throw new ToolArgumentException("Grouping needs at least two shapes.");
                    var group = ShapeTarget.ToRange(shapes).Group();
                    return new JsonObject { ["grouped"] = shapes.Count, ["name"] = CorelJson.Safe(() => group.Name) };
                }));

            registry.Define(
                "ungroup_shapes",
                "Break selected groups apart into their child shapes. By default exactly one level is " +
                "broken, so nested groups — including the groups CorelDRAW builds for text effects — " +
                "stay intact; pass 'deep': true to break every level. Use 'path' to address one group " +
                "by its list_objects path. The children are kept unchanged; nothing is recreated.",
                Schema.WithTarget(
                    ("path", Schema.Str(
                        "Path of one group to break, as reported by list_objects, e.g. \"Logo / Icon\". " +
                        "Given in place of the shape selector; 'layer' beside it is where the path begins.")),
                    ("deep", Schema.Bool(
                        "Break every nesting level, not just one. Default false. This also dissolves " +
                        "text-on-path and effect groups, so use it only when asked to fully flatten."))),
                args =>
                {
                    var path = ToolArgs.String(args, "path", null);
                    var deep = ToolArgs.Bool(args, "deep", false);
                    if (!string.IsNullOrEmpty(path) && (ShapeTarget.IsChosen(args) || args.ContainsKey("group")))
                        throw new ToolArgumentException("Say which group by its 'path' or by the selector, one of them.");
                    return CorelBridge.Run<JsonValue>(() =>
                    {
                        var shapes = string.IsNullOrEmpty(path)
                            ? ShapeTarget.ResolveForSelection(args)
                            : new System.Collections.Generic.List<corel.Shape>
                            {
                                ShapeTarget.FindByListPath(args, path)
                            };

                        var groups = 0;
                        var children = 0;
                        foreach (var shape in shapes)
                        {
                            if (shape.Type != corel.cdrShapeType.cdrGroupShape) continue;
                            var count = 0;
                            try { count = shape.Shapes.Count; } catch { }
                            var range = ShapeTarget.ToRange(
                                new System.Collections.Generic.List<corel.Shape> { shape });
                            if (deep) range.UngroupAll();
                            else range.Ungroup();
                            groups++;
                            children += count;
                        }
                        if (groups == 0)
                            throw new ToolArgumentException(
                                "None of the matched shapes is a group. Give a group path, or select a group.");
                        return new JsonObject
                        {
                            ["ungrouped"] = groups,
                            ["children"] = children,
                            ["deep"] = deep
                        };
                    });
                });

            registry.Define(
                "align_shapes",
                "Align the shapes that match the selector against the page or the page centre.",
                Schema.WithTarget(
                    ("align", Schema.Str("left (default), right, hcenter, top, bottom or vcenter.")),
                    ("to", Schema.Str("'page' (default) or 'pagecenter'."))),
                args =>
                {
                    var align = ToolArgs.String(args, "align", "left").ToLowerInvariant();
                    var to = ToolArgs.String(args, "to", "page").ToLowerInvariant();

                    corel.cdrAlignType type;
                    switch (align)
                    {
                        case "left": type = corel.cdrAlignType.cdrAlignLeft; break;
                        case "right": type = corel.cdrAlignType.cdrAlignRight; break;
                        case "hcenter": type = corel.cdrAlignType.cdrAlignHCenter; break;
                        case "top": type = corel.cdrAlignType.cdrAlignTop; break;
                        case "bottom": type = corel.cdrAlignType.cdrAlignBottom; break;
                        case "vcenter": type = corel.cdrAlignType.cdrAlignVCenter; break;
                        default: throw new ToolArgumentException("Unknown align '" + align + "'.");
                    }
                    if (to != "page" && to != "pagecenter")
                        throw new ToolArgumentException("'to' must be 'page' or 'pagecenter'.");

                    return CorelBridge.Run<JsonValue>(() =>
                    {
                        var shapes = ShapeTarget.ResolveForSelection(args);
                        var range = ShapeTarget.ToRange(shapes);
                        if (to == "pagecenter") range.AlignToPageCenter(type, corel.cdrTextAlignOrigin.cdrTextAlignBoundingBox);
                        else range.AlignToPage(type, corel.cdrTextAlignOrigin.cdrTextAlignBoundingBox);
                        return new JsonObject { ["aligned"] = shapes.Count, ["align"] = align, ["to"] = to };
                    });
                });
        }
    }
}
