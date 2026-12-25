using System;
using CorelMcp.Json;
using CorelMcp.Config;
using CorelMcp.Corel;
using corel = Corel.Interop.VGCore;

namespace CorelMcp.Tools
{
    /// <summary>Shape creation / inspection tools.</summary>
    public static class ShapeTools
    {
        public static void Register(ToolRegistry registry)
        {
            registry.Define(
                "create_rectangle",
                "Create a rectangle on the active layer. Coordinates are in the document unit and " +
                "measured from the page's bottom-left corner, with Y growing upwards. " +
                "The new shape carries CorelDRAW's default outline — call set_outline_none for a " +
                "stroke-free fill.",
                Schema.Required(
                    ("left", Schema.Number("Left edge X coordinate, in document units.")),
                    ("top", Schema.Number("Top edge Y coordinate, in document units.")),
                    ("right", Schema.Number("Right edge X coordinate, in document units.")),
                    ("bottom", Schema.Number("Bottom edge Y coordinate, in document units.")))
                    .WithOptional(("cornerRadius", Schema.Number(
                        "Radius of its corners, in document units; at most half the shorter side. Default 0."))),
                args =>
                {
                    double left = ToolArgs.Number(args, "left");
                    double top = ToolArgs.Number(args, "top");
                    double right = ToolArgs.Number(args, "right");
                    double bottom = ToolArgs.Number(args, "bottom");
                    double radius = ToolArgs.Number(args, "cornerRadius", 0);
                    if (radius < 0 || radius > Math.Min(Math.Abs(right - left), Math.Abs(top - bottom)) / 2)
                        throw new ToolArgumentException("'cornerRadius' goes from 0 to half the shorter side.");
                    return CorelBridge.Run<JsonValue>(() =>
                    {
                        var layer = RequireActiveLayer();
                        var shape = layer.CreateRectangle(left, top, right, bottom, 0, 0, 0, 0);
                        if (radius > 0) shape.Rectangle.SetRadius(radius);
                        return CorelJson.ShapeToJson(shape, CorelJson.IndexOn(layer, shape));
                    });
                });

            registry.Define(
                "create_ellipse",
                "Create an ellipse on the active layer. Coordinates are in the document unit, with " +
                "Y growing upwards from the page's bottom-left corner. The new shape carries " +
                "CorelDRAW's default outline — call set_outline_none for a stroke-free fill.",
                Schema.Required(
                    ("left", Schema.Number("Left edge X coordinate, in document units.")),
                    ("top", Schema.Number("Top edge Y coordinate, in document units.")),
                    ("right", Schema.Number("Right edge X coordinate, in document units.")),
                    ("bottom", Schema.Number("Bottom edge Y coordinate, in document units."))),
                args =>
                {
                    double left = ToolArgs.Number(args, "left");
                    double top = ToolArgs.Number(args, "top");
                    double right = ToolArgs.Number(args, "right");
                    double bottom = ToolArgs.Number(args, "bottom");
                    return CorelBridge.Run<JsonValue>(() =>
                    {
                        var layer = RequireActiveLayer();
                        var shape = layer.CreateEllipse(left, top, right, bottom, 0, 0, false);
                        return CorelJson.ShapeToJson(shape, CorelJson.IndexOn(layer, shape));
                    });
                });

            registry.Define(
                "create_line",
                "Create a straight line segment on the active layer. Coordinates are in the document unit.",
                Schema.Required(
                    ("startX", Schema.Number("Start X coordinate, in document units.")),
                    ("startY", Schema.Number("Start Y coordinate, in document units.")),
                    ("endX", Schema.Number("End X coordinate, in document units.")),
                    ("endY", Schema.Number("End Y coordinate, in document units."))),
                args =>
                {
                    double x1 = ToolArgs.Number(args, "startX");
                    double y1 = ToolArgs.Number(args, "startY");
                    double x2 = ToolArgs.Number(args, "endX");
                    double y2 = ToolArgs.Number(args, "endY");
                    return CorelBridge.Run<JsonValue>(() =>
                    {
                        var layer = RequireActiveLayer();
                        var shape = layer.CreateLineSegment(x1, y1, x2, y2);
                        return CorelJson.ShapeToJson(shape, CorelJson.IndexOn(layer, shape));
                    });
                });

            registry.Define(
                "import_image",
                "Import a bitmap or vector file into the active layer (auto-detects the format). What came " +
                "in is selected afterwards.",
                Schema.Required(("path", Schema.Str("Absolute path to the file to import."))),
                args => Import(args, corel.cdrFilter.cdrAutoSense));

            registry.Define(
                "import_svg",
                "Import an SVG file into the active layer. What came in is selected afterwards.",
                Schema.Required(("path", Schema.Str("Absolute path to the .svg file."))),
                args => Import(args, corel.cdrFilter.cdrSVG));

            registry.Define(
                "list_shapes",
                "List the shapes on a layer in stacking order, 1-based from the top, with name, type, " +
                "size and bottom-left corner.",
                Schema.Object(new JsonObject { ["layer"] = Schema.Name("Which layer. Default: the active one.") }),
                args => CorelBridge.Run<JsonValue>(() =>
                {
                    var layer = ShapeTarget.ResolveLayer(args);
                    return new JsonObject
                    {
                        ["layer"] = layer.Name,
                        ["count"] = layer.Shapes.Count,
                        ["shapes"] = CorelJson.ShapesToJson(layer.Shapes)
                    };
                }));

            registry.Define(
                "get_shape_info",
                "Get one shape's properties, selected by 1-based index or by name.",
                Schema.WithOne(),
                args => CorelBridge.Run<JsonValue>(() =>
                {
                    var shape = ShapeTarget.ResolveOne(args, out var index);
                    return CorelJson.ShapeToJson(shape, index);
                }));

            registry.Define(
                "set_shape_position",
                "Move a shape so that its bottom-left corner lies at x, y.",
                Schema.Required(
                    ("x", Schema.Number("X of its left edge, in document units.")),
                    ("y", Schema.Number("Y of its bottom edge, in document units."))).WithOne(),
                args =>
                {
                    double x = ToolArgs.Number(args, "x");
                    double y = ToolArgs.Number(args, "y");
                    return CorelBridge.Run<JsonValue>(() =>
                    {
                        var shape = ShapeTarget.ResolveOne(args, out var index);
                        shape.SetPositionEx(corel.cdrReferencePoint.cdrBottomLeft, x, y);
                        return CorelJson.ShapeToJson(shape, index);
                    });
                });

            registry.Define(
                "delete_shape",
                "Delete the shapes the call names, never the mere selection. To " +
                "regroup, reorder or move an existing object, use group_shapes, order_shape or " +
                "move_shapes_to_layer instead: deleting and recreating it changes the artwork and " +
                "loses anything the new shape does not reproduce.",
                Schema.WithTarget(),
                args =>
                {
                    if (!ShapeTarget.IsNamed(args))
                        throw new ToolArgumentException("Say which shapes: 'index', 'indices', 'name', 'type' or 'all'.");
                    return CorelBridge.Run<JsonValue>(() =>
                    {
                        var layer = ShapeTarget.ResolveLayer(args);
                        var shapes = ShapeTarget.Resolve(args);
                        foreach (var shape in shapes) shape.Delete();
                        return new JsonObject { ["deleted"] = shapes.Count, ["remaining"] = layer.Shapes.Count };
                    });
                });

            registry.Define(
                "create_polygon",
                "Create a regular polygon on the active layer. The first vertex lies on the " +
                "positive X axis, so 'sides': 4 already yields a diamond (its vertices sit on the " +
                "axes) — rotate by 45 for a square.",
                Schema.Required(
                    ("cx", Schema.Number("Centre X coordinate, in document units.")),
                    ("cy", Schema.Number("Centre Y coordinate, in document units.")),
                    ("radius", Schema.Number("Circumscribed radius (centre to vertex), in document units.")))
                    .WithOptional(("sides", Schema.Integer("Number of sides, 3 to 500. Default 6."))),
                args =>
                {
                    var cx = ToolArgs.Number(args, "cx");
                    var cy = ToolArgs.Number(args, "cy");
                    var radius = ToolArgs.Number(args, "radius");
                    var sides = ToolArgs.Int(args, "sides", 6);
                    if (sides < 3 || sides > 500) throw new ToolArgumentException("'sides' must be between 3 and 500.");
                    if (radius <= 0) throw new ToolArgumentException("'radius' must be positive.");

                    return CorelBridge.Run<JsonValue>(() =>
                    {
                        var layer = RequireActiveLayer();
                        // CreatePolygon2(CentreX, CentreY, Radius, Sides, Angle, InnerRadius,
                        //                Star, Sharpness) — unambiguous, unlike CreatePolygon,
                        //                whose Complexity/MaxComplexity arguments CorelDRAW
                        //                rejects for most combinations.
                        var shape = layer.CreatePolygon2(cx, cy, radius, sides, 0, 0, false, 2);
                        return CorelJson.ShapeToJson(shape, CorelJson.IndexOn(layer, shape));
                    });
                });

            registry.Define(
                "create_star",
                "Create a star on the active layer. The outline is built from 2 x 'points' " +
                "vertices alternating between 'radius' and 'radius' x 'innerRatio', with the " +
                "first ray pointing straight up — the shape CorelDRAW's Star tool produces.",
                Schema.Required(
                    ("cx", Schema.Number("Centre X coordinate, in document units.")),
                    ("cy", Schema.Number("Centre Y coordinate, in document units.")),
                    ("radius", Schema.Number("Outer radius, in document units.")))
                    .WithOptional(
                        ("points", Schema.Integer("Number of points (rays), 3 or more. Default 5.")),
                        ("innerRatio", Schema.Number(
                            "Inner radius as a fraction of 'radius'. Default 0.4."))),
                args =>
                {
                    var cx = ToolArgs.Number(args, "cx");
                    var cy = ToolArgs.Number(args, "cy");
                    var radius = ToolArgs.Number(args, "radius");
                    var points = ToolArgs.Int(args, "points", 5);
                    var innerRatio = ToolArgs.Number(args, "innerRatio", 0.4);
                    if (points < 3) throw new ToolArgumentException("'points' must be at least 3.");
                    if (radius <= 0) throw new ToolArgumentException("'radius' must be positive.");
                    if (innerRatio <= 0 || innerRatio >= 1)
                        throw new ToolArgumentException("'innerRatio' must be between 0 and 1 (exclusive).");

                    return CorelBridge.Run<JsonValue>(() =>
                    {
                        var app = CorelBridge.Application;
                        var doc = DocumentTools.RequireActiveDocument();
                        var layer = RequireActiveLayer();

                        // The outline is emitted vertex by vertex rather than through
                        // CreatePolygon2 with Star=true: CorelDRAW rejects small point counts
                        // there outright (4 fails with a nonsensical sharpness range) and its
                        // sharpness cannot be set, so the inner radius would not be controllable.
                        var vertices = CurveGeometry.Star(cx, cy, radius, points, innerRatio);
                        var curve = app.CreateCurve(doc);
                        var subPath = curve.CreateSubPath(vertices[0].X, vertices[0].Y);
                        for (var i = 1; i < vertices.Count; i++)
                            subPath.AppendLineSegment(vertices[i].X, vertices[i].Y, false);
                        subPath.Closed = true;

                        var shape = layer.CreateCurve(curve);
                        return CorelJson.ShapeToJson(shape, CorelJson.IndexOn(layer, shape));
                    });
                });
        }

        /// <summary>Import a file into the active layer; a failure when nothing came of it.</summary>
        private static JsonValue Import(JsonObject args, corel.cdrFilter filter)
        {
            var path = PathPolicy.EnsureAllowed(ToolArgs.String(args, "path"), "path");
            if (!System.IO.File.Exists(path)) throw new ToolArgumentException("There is no file at '" + path + "'.");
            return CorelBridge.Run<JsonValue>(() =>
            {
                var doc = DocumentTools.RequireActiveDocument();
                var layer = RequireActiveLayer();
                doc.ClearSelection();
                layer.Import(path, filter, null);
                var came = doc.SelectionRange; // CorelDRAW selects what it has imported
                if (came == null || came.Count == 0)
                    throw new InvalidOperationException(
                        "Nothing came in from '" + path + "': CorelDRAW can't read it, or there is nothing in it.");
                Log.Info("Imported '" + path + "': " + came.Count + " shape(s).");
                return new JsonObject
                {
                    ["imported"] = came.Count,
                    ["path"] = path,
                    ["positionX"] = CorelJson.SafeNumber(() => came.LeftX),
                    ["positionY"] = CorelJson.SafeNumber(() => came.BottomY),
                    ["width"] = CorelJson.SafeNumber(() => came.SizeWidth),
                    ["height"] = CorelJson.SafeNumber(() => came.SizeHeight),
                    ["selected"] = true
                };
            });
        }

        internal static corel.Layer RequireActiveLayer()
        {
            var doc = DocumentTools.RequireActiveDocument();
            var layer = doc.ActiveLayer;
            if (layer == null) throw new InvalidOperationException("The active document has no active layer.");
            return layer;
        }
    }
}
