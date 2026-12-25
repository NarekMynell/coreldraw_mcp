using System;
using CorelMcp.Config;
using CorelMcp.Json;
using CorelMcp.Corel;
using corel = Corel.Interop.VGCore;

namespace CorelMcp.Tools
{
    /// <summary>Fill, outline and transparency tools.</summary>
    public static class ColorTools
    {
        /// <summary>The ways a call says one colour.</summary>
        private static (string name, JsonObject schema)[] Colour => new[]
        {
            ("color", Schema.Str("Hex colour, e.g. \"#C9A227\".")),
            ("cmyk", Schema.Str("CMYK values, e.g. \"0,25,90,20\".")),
            ("gray", Schema.Number("Grey level 0-100 (0 is black, 100 is white).")),
            ("spot", Schema.Name("A spot colour's name, as the shop or its machine knows it: PANTONE 286 C, CutContour. For one that " +
                                 "no palette has, 'cmyk' or 'color' beside it is how it looks."))
        };

        public static void Register(ToolRegistry registry)
        {
            registry.Define(
                "set_fill_color",
                "Apply a uniform fill: 'color', 'cmyk' or 'gray', or 'spot' for an ink or a cut line with a name of its own.",
                Schema.WithTarget(Colour),
                args => CorelBridge.Run<JsonValue>(() =>
                    Paint(args, (shape, color) => shape.Fill.ApplyUniformFill(color))));

            registry.Define(
                "set_fill_gradient",
                "Apply a two-colour fountain (gradient) fill.",
                Schema.Required(
                    ("from", Schema.Str("Start colour: hex (\"#241238\") or C,M,Y,K (\"0,25,90,20\").")),
                    ("to", Schema.Str("End colour, written the same two ways."))).WithTarget(
                    ("gradientType", Schema.Str("linear (default), radial, conical or square.")),
                    ("angle", Schema.Number("Angle in degrees for linear fills. Default 90.")),
                    ("steps", Schema.Integer("Gradient steps. Default 256.")),
                    ("midpoint", Schema.Integer("Blend midpoint 0-100. Default 50."))),
                args => CorelBridge.Run<JsonValue>(() =>
                {
                    var start = ShapeTarget.ResolveColor(ShapeTarget.WithColor(args, "from"));
                    var end = ShapeTarget.ResolveColor(ShapeTarget.WithColor(args, "to"));

                    var gradientType = ToolArgs.String(args, "gradientType", "linear").ToLowerInvariant();
                    corel.cdrFountainFillType fillType;
                    switch (gradientType)
                    {
                        case "linear": fillType = corel.cdrFountainFillType.cdrLinearFountainFill; break;
                        case "radial": fillType = corel.cdrFountainFillType.cdrRadialFountainFill; break;
                        case "conical": fillType = corel.cdrFountainFillType.cdrConicalFountainFill; break;
                        case "square": fillType = corel.cdrFountainFillType.cdrSquareFountainFill; break;
                        default: throw new ToolArgumentException("Unknown gradient type '" + gradientType + "'.");
                    }

                    var angle = ToolArgs.Number(args, "angle", 90.0);
                    var steps = ToolArgs.Int(args, "steps", 256);
                    if (steps < 2) throw new ToolArgumentException("'steps' must be at least 2.");
                    var midpoint = ToolArgs.Int(args, "midpoint", 50);
                    if (midpoint < 0 || midpoint > 100) throw new ToolArgumentException("'midpoint' must be between 0 and 100.");

                    return ShapeTarget.Apply(args, shape => shape.Fill.ApplyFountainFill(
                        start, end, fillType, angle, steps, 0, midpoint,
                        corel.cdrFountainFillBlendType.cdrDirectFountainFillBlend, 0, 0));
                }));

            registry.Define(
                "set_fill_none",
                "Remove the fill so the shape becomes transparent inside.",
                Schema.WithTarget(),
                args => CorelBridge.Run<JsonValue>(() =>
                    ShapeTarget.Apply(args, shape => shape.Fill.ApplyNoFill())));

            registry.Define(
                "set_fill_pattern",
                "Apply a pattern fill (two-colour, full-colour or bitmap pattern).",
                Schema.WithTarget(
                    ("patternType", Schema.Str("twoColor (default), fullColor or bitmap.")),
                    ("pattern", Schema.Str("Pattern name, or the path of a bitmap pattern.")),
                    ("patternIndex", Schema.Index("Index of the pattern in the pattern list. Default 1.")),
                    ("foreground", Schema.Str("Foreground of a two-colour pattern: hex (\"#FFCC00\") or C,M,Y,K (\"0,25,90,20\").")),
                    ("background", Schema.Str("Background colour, written the same two ways.")),
                    ("transformWithShape", Schema.Bool("The pattern is stretched and turned with the shape from now on. Default false."))),
                args =>
                {
                    var name = ToolArgs.String(args, "patternType", "twoColor").Trim().ToLowerInvariant();
                    corel.cdrPatternFillType type;
                    if (name == "twocolor") type = corel.cdrPatternFillType.cdrTwoColorPattern;
                    else if (name == "fullcolor") type = corel.cdrPatternFillType.cdrFullColorPattern;
                    else if (name == "bitmap") type = corel.cdrPatternFillType.cdrBitmapPattern;
                    else throw new ToolArgumentException("'patternType' must be twoColor, fullColor or bitmap.");
                    if (name != "twocolor") ToolArgs.Idle(args, "a pattern with colours of its own", "foreground", "background");

                    var pattern = AllowedPattern(ToolArgs.String(args, "pattern", ""));
                    var index = ToolArgs.Int(args, "patternIndex", 1);
                    var together = ToolArgs.Bool(args, "transformWithShape", false);

                    return CorelBridge.Run<JsonValue>(() =>
                    {
                        var foreground = OptionalColor(args, "foreground", 0, 0, 0);
                        var background = OptionalColor(args, "background", 255, 255, 255);
                        return ShapeTarget.Apply(args, shape => shape.Fill.ApplyPatternFill(
                            type, pattern, index, foreground, background, together));
                    });
                });

            registry.Define(
                "set_fill_texture",
                "Apply a texture fill from one of CorelDRAW's texture libraries.",
                Schema.Required(("texture", Schema.Name("Texture name, e.g. \"Water 2C\"."))).WithTarget(
                    ("library", Schema.Str("Texture library name, e.g. \"Samples 5\". Default: CorelDRAW's own styles."))),
                args =>
                {
                    var library = ToolArgs.String(args, "library", "");
                    var texture = ToolArgs.String(args, "texture");
                    return CorelBridge.Run<JsonValue>(() =>
                        ShapeTarget.Apply(args, shape => shape.Fill.ApplyTextureFill(texture, library)));
                });

            registry.Define(
                "set_fill_postscript",
                "Apply a PostScript fill by name or by index.",
                Schema.WithTarget(
                    ("fill", Schema.Str("Name of a PostScript fill, as listed by CorelDRAW.")),
                    ("fillIndex", Schema.Index("Index of the fill in the PostScript fill list."))),
                args =>
                {
                    var name = ToolArgs.String(args, "fill", null);
                    var index = ToolArgs.Int(args, "fillIndex", 0);
                    if (string.IsNullOrEmpty(name) == index <= 0)
                        throw new ToolArgumentException("Give 'fill' or a positive 'fillIndex', one of them.");
                    if (index <= 0)
                        return CorelBridge.Run<JsonValue>(() =>
                            ShapeTarget.Apply(args, shape => shape.Fill.ApplyPostscriptFill(name)));
                    return CorelBridge.Run<JsonValue>(() =>
                        ShapeTarget.Apply(args, shape => shape.Fill.ApplyPostscriptFill(index)));
                });

            registry.Define(
                "set_outline_color",
                "Set the outline colour. Same colour arguments as set_fill_color.",
                Schema.WithTarget(Colour),
                args => CorelBridge.Run<JsonValue>(() =>
                    Paint(args, (shape, color) =>
                    {
                        shape.Outline.Type = corel.cdrOutlineType.cdrOutline;
                        shape.Outline.Color = color;
                    })));

            registry.Define(
                "set_outline_width",
                "Set the outline width, in the document unit.",
                Schema.Required(("width", Schema.Number("Outline width in document units."))).WithTarget(),
                args =>
                {
                    var width = ToolArgs.Number(args, "width");
                    if (width <= 0) throw new ToolArgumentException("'width' must be greater than zero.");
                    return CorelBridge.Run<JsonValue>(() =>
                        ShapeTarget.Apply(args, shape =>
                        {
                            shape.Outline.Type = corel.cdrOutlineType.cdrOutline;
                            shape.Outline.Width = width;
                        }));
                });

            registry.Define(
                "set_outline_none",
                "Remove the outline from shapes, leaving a pure fill.",
                Schema.WithTarget(),
                args => CorelBridge.Run<JsonValue>(() =>
                    ShapeTarget.Apply(args, shape =>
                        shape.Outline.Type = corel.cdrOutlineType.cdrNoOutline)));

            registry.Define(
                "list_arrowheads",
                "List the arrowhead presets CorelDRAW offers for outlines: index, name and display " +
                "name. Use one of these with set_outline_arrow instead of drawing an arrowhead with " +
                "extra line segments.",
                Schema.Object(new JsonObject()),
                args => CorelBridge.Run<JsonValue>(() =>
                {
                    var collection = CorelBridge.Application.ArrowHeads;
                    var array = new JsonArray();
                    var count = collection == null ? 0 : collection.Count;
                    for (var i = 1; i <= count; i++)
                    {
                        corel.ArrowHead arrow = null;
                        try { arrow = collection[i]; } catch { }
                        if (arrow == null) continue;
                        array.Add(new JsonObject
                        {
                            ["index"] = i,
                            ["name"] = CorelJson.Safe(() => arrow.Name),
                            ["displayName"] = CorelJson.Safe(() => arrow.DisplayName)
                        });
                    }
                    return new JsonObject { ["count"] = array.Count, ["arrowheads"] = array };
                }));

            registry.Define(
                "set_outline_arrow",
                "Put a real CorelDRAW arrowhead on the start and/or end of the outline. This is the " +
                "correct way to draw an arrow: do not add separate lines for the head. Use " +
                "list_arrowheads for the available names; 'start' and 'end' accept a name, a display " +
                "name or an index, and 'none' removes the arrowhead. Arrowheads scale with the outline " +
                "width, so set_outline_width controls their size.",
                Schema.WithTarget(
                    ("start", Schema.Str(
                        "Arrowhead at the start of the path: name, display name, index, or 'none'. " +
                        "Omit to leave the start unchanged.")),
                    ("end", Schema.Str(
                        "Arrowhead at the end of the path: name, display name, index, or 'none'. " +
                        "Omit to leave the end unchanged."))),
                args =>
                {
                    var startSpec = ToolArgs.String(args, "start", null);
                    var endSpec = ToolArgs.String(args, "end", null);
                    if (string.IsNullOrEmpty(startSpec) && string.IsNullOrEmpty(endSpec))
                        throw new ToolArgumentException("Give 'start' and/or 'end' (a name, index or 'none').");

                    return CorelBridge.Run<JsonValue>(() =>
                    {
                        var start = ResolveArrowHead(startSpec);
                        var end = ResolveArrowHead(endSpec);
                        var shapes = ShapeTarget.Resolve(args);
                        var results = new JsonArray();
                        foreach (var shape in shapes)
                        {
                            if (!string.IsNullOrEmpty(startSpec)) SetArrow(shape, true, start);
                            if (!string.IsNullOrEmpty(endSpec)) SetArrow(shape, false, end);
                            results.Add(new JsonObject
                            {
                                ["name"] = CorelJson.Safe(() => shape.Name),
                                ["startArrow"] = ArrowName(() => shape.Outline.StartArrow),
                                ["endArrow"] = ArrowName(() => shape.Outline.EndArrow)
                            });
                        }
                        return new JsonObject { ["shapesChanged"] = shapes.Count, ["shapes"] = results };
                    });
                });

            registry.Define(
                "set_transparency",
                "Apply a uniform transparency to the fill.",
                Schema.Required(("percent", Schema.Integer("Transparency 0 (opaque) to 100 (invisible)."))).WithTarget(),
                args =>
                {
                    var asked = ToolArgs.Number(args, "percent");
                    var percent = (int)asked;
                    if (percent != asked || percent < 0 || percent > 100)
                        throw new ToolArgumentException("'percent' must be a whole number between 0 and 100.");
                    return CorelBridge.Run<JsonValue>(() =>
                        ShapeTarget.Apply(args, shape =>
                            shape.Transparency.ApplyUniformTransparency(percent)));
                });

            registry.Define(
                "clear_transparency",
                "Remove any transparency from the shapes.",
                Schema.WithTarget(),
                args => CorelBridge.Run<JsonValue>(() =>
                    ShapeTarget.Apply(args, shape => shape.Transparency.ApplyNoTransparency())));

            registry.Define(
                "get_shape_color",
                "Report the fill and outline of the shapes that match the selector, including the " +
                "colour values (hex, RGB and CMYK) of uniform and fountain fills.",
                Schema.WithTarget(),
                args => CorelBridge.Run<JsonValue>(() =>
                {
                    var shapes = ShapeTarget.Resolve(args);
                    var array = new JsonArray();
                    foreach (var shape in shapes)
                    {
                        array.Add(new JsonObject
                        {
                            ["name"] = CorelJson.Safe(() => shape.Name),
                            ["type"] = CorelJson.ShapeTypeName(shape.Type),
                            ["fillType"] = CorelJson.Safe(() => shape.Fill.Type.ToString()),
                            ["fill"] = DescribeFill(shape),
                            ["filled"] = Boolean(() => shape.Fill.Type != corel.cdrFillType.cdrNoFill),
                            ["outlineType"] = CorelJson.Safe(() => shape.Outline.Type.ToString()),
                            ["outlineWidth"] = CorelJson.SafeNumber(() => shape.Outline.Width),
                            ["outline"] = DescribeOutline(shape),
                            ["outlined"] = Boolean(() => shape.Outline.Type != corel.cdrOutlineType.cdrNoOutline),
                            ["transparency"] = CorelJson.Safe(() => shape.Transparency.Type.ToString()),
                            ["transparencyUniform"] = CorelJson.SafeInt(() => shape.Transparency.Uniform),
                            ["transparencyFrozen"] = Boolean(() => shape.Transparency.Frozen),
                            ["transparencyAppliedTo"] =
                                CorelJson.Safe(() => shape.Transparency.AppliedTo.ToString()),
                            ["transparencyMergeMode"] =
                                CorelJson.Safe(() => shape.Transparency.MergeMode.ToString())
                        });
                    }
                    return new JsonObject { ["count"] = array.Count, ["shapes"] = array };
                }));
        }

        /// <summary>
        /// Fill details, with the colours for the fill types that carry them. The flat "fillType"
        /// field above is kept for compatibility; this object is where the values live.
        /// </summary>
        private static JsonObject DescribeFill(corel.Shape shape)
        {
            var json = new JsonObject();
            var type = CorelJson.SafeInt(() => (int)shape.Fill.Type);
            if (type == null) return json;

            if (type == (int)corel.cdrFillType.cdrUniformFill)
            {
                json["color"] = ColorJson(CorelJson.Safe(() => shape.Fill.UniformColor));
            }
            else if (type == (int)corel.cdrFillType.cdrFountainFill)
            {
                json["from"] = ColorJson(CorelJson.Safe(() => shape.Fill.Fountain.StartColor));
                json["to"] = ColorJson(CorelJson.Safe(() => shape.Fill.Fountain.EndColor));
                json["angle"] = CorelJson.SafeNumber(() => shape.Fill.Fountain.Angle);
                json["midpoint"] = CorelJson.SafeInt(() => shape.Fill.Fountain.MidPoint);
            }
            else if (type == (int)corel.cdrFillType.cdrPatternFill)
            {
                json["front"] = ColorJson(CorelJson.Safe(() => shape.Fill.Pattern.FrontColor));
                json["back"] = ColorJson(CorelJson.Safe(() => shape.Fill.Pattern.BackColor));
            }
            else if (type == (int)corel.cdrFillType.cdrTextureFill)
            {
                json["library"] = CorelJson.Safe(() => shape.Fill.Texture.LibraryName);
                json["texture"] = CorelJson.Safe(() => shape.Fill.Texture.TextureName);
            }
            else if (type == (int)corel.cdrFillType.cdrPostscriptFill)
            {
                json["name"] = CorelJson.Safe(() => shape.Fill.PostScript.Name);
            }
            return json;
        }

        /// <summary>Outline details: the stroke colour plus its style.</summary>
        private static JsonObject DescribeOutline(corel.Shape shape)
        {
            var json = new JsonObject();
            if (CorelJson.SafeInt(() => (int)shape.Outline.Type) == null) return json;
            json["color"] = ColorJson(CorelJson.Safe(() => shape.Outline.Color));
            json["style"] = CorelJson.Safe(() => shape.Outline.Style.ToString());
            json["startArrow"] = ArrowName(() => shape.Outline.StartArrow);
            json["endArrow"] = ArrowName(() => shape.Outline.EndArrow);
            return json;
        }

        /// <summary>
        /// Resolve an arrowhead argument: null leaves the end unchanged, "none" removes it, a
        /// positive integer is an index in Application.ArrowHeads, anything else matches the
        /// internal or display name. Runs on the CorelDRAW thread.
        /// </summary>
        private static corel.ArrowHead ResolveArrowHead(string spec)
        {
            if (string.IsNullOrEmpty(spec)) return null;
            var text = spec.Trim();
            if (text.Equals("none", StringComparison.OrdinalIgnoreCase) ||
                text.Equals("off", StringComparison.OrdinalIgnoreCase) ||
                text.Equals("false", StringComparison.OrdinalIgnoreCase))
                return null;

            var collection = CorelBridge.Application.ArrowHeads;
            int index;
            if (int.TryParse(text, out index))
            {
                if (index >= 1 && index <= collection.Count) return collection[index];
                throw new ToolArgumentException(
                    "No arrowhead at index " + index + " (CorelDRAW has " + collection.Count + ").");
            }

            for (var i = 1; i <= collection.Count; i++)
            {
                corel.ArrowHead arrow = null;
                try { arrow = collection[i]; } catch { }
                if (arrow == null) continue;
                string name = null, display = null;
                try { name = arrow.Name; } catch { }
                try { display = arrow.DisplayName; } catch { }
                if (string.Equals(name, text, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(display, text, StringComparison.OrdinalIgnoreCase))
                    return arrow;
            }

            throw new ToolArgumentException(
                "Unknown arrowhead '" + text + "'. Call list_arrowheads for the available names.");
        }

        /// <summary>The arrowhead's internal name, or null when the end has none.</summary>
        private static string ArrowName(Func<corel.ArrowHead> getter)
        {
            try
            {
                var arrow = getter();
                if (arrow == null) return null;
                var name = arrow.Name;
                return string.IsNullOrEmpty(name) ? null : name;
            }
            catch { return null; }
        }

        /// <summary>
        /// Set or remove one arrowhead. The Outline.StartArrow/EndArrow setters reject null with
        /// "invalid parameter", and SetProperties treats a null ArrowHead as "leave unchanged".
        /// Removing therefore switches the outline off and on again — which resets both heads —
        /// and puts the other attributes, and the head on the other end, back afterwards.
        /// </summary>
        private static void SetArrow(corel.Shape shape, bool start, corel.ArrowHead arrow)
        {
            var outline = shape.Outline;
            if (arrow != null)
            {
                if (outline.Type == corel.cdrOutlineType.cdrNoOutline)
                    outline.Type = corel.cdrOutlineType.cdrOutline;
                if (start) outline.StartArrow = arrow;
                else outline.EndArrow = arrow;
                return;
            }

            // A shape with no outline cannot carry a visible arrowhead; leave it as it is.
            if (outline.Type == corel.cdrOutlineType.cdrNoOutline) return;

            var width = outline.Width;
            var color = outline.Color;
            var style = outline.Style;
            var behindFill = outline.BehindFill;
            var scaleWithShape = outline.ScaleWithShape;
            var lineCaps = outline.LineCaps;
            var lineJoin = outline.LineJoin;
            var nibAngle = outline.NibAngle;
            var nibStretch = outline.NibStretch;
            var dashDotLength = outline.DashDotLength;
            var penWidth = outline.PenWidth;
            var miterLimit = outline.MiterLimit;

            corel.ArrowHead other = null;
            var otherIndex = 0;
            string otherName = null;
            try
            {
                other = start ? outline.EndArrow : outline.StartArrow;
                if (other != null)
                {
                    otherIndex = other.Index;
                    otherName = other.Name;
                }
            }
            catch { }

            outline.Type = corel.cdrOutlineType.cdrNoOutline;
            outline.Type = corel.cdrOutlineType.cdrOutline;

            outline.Width = width;
            if (color != null) outline.Color = color;
            if (style != null) outline.Style = style;
            outline.BehindFill = behindFill;
            outline.ScaleWithShape = scaleWithShape;
            outline.LineCaps = lineCaps;
            outline.LineJoin = lineJoin;
            outline.NibAngle = nibAngle;
            outline.NibStretch = nibStretch;
            outline.DashDotLength = dashDotLength;
            outline.PenWidth = penWidth;
            outline.MiterLimit = miterLimit;
            if (otherIndex > 0 || !string.IsNullOrEmpty(otherName))
            {
                // The saved ArrowHead belongs to the outline that was just reset; resolve a fresh
                // one from the application collection instead of assigning a stale object.
                corel.ArrowHead fresh = null;
                try
                {
                    var collection = CorelBridge.Application.ArrowHeads;
                    if (otherIndex >= 1 && otherIndex <= collection.Count)
                        fresh = collection[otherIndex];
                }
                catch { }
                if (fresh == null && !string.IsNullOrEmpty(otherName))
                    fresh = ResolveArrowHead(otherName);
                if (fresh != null)
                {
                    if (start) outline.EndArrow = fresh;
                    else outline.StartArrow = fresh;
                }
            }
        }

        /// <summary>
        /// Give the shapes the colour a call says. A spot colour is told by the name it goes out under and the palette it is
        /// from: the look a call says is taken only for one that no palette has.
        /// </summary>
        private static JsonObject Paint(JsonObject args, Action<corel.Shape, corel.Color> paint)
        {
            var color = ShapeTarget.ResolveColor(args);
            var said = ShapeTarget.Apply(args, shape => paint(shape, color));
            if (ToolArgs.String(args, "spot", null) == null) return said;
            said["spot"] = CorelJson.Safe(() => color.SpotColorName);
            said["palette"] = CorelJson.Safe(() => color.Palette.Name);
            return said;
        }

        /// <summary>
        /// A colour: the model it is in, a spot colour's name, its hex, and its RGB and CMYK components; null when there is
        /// none. A colour has the components of its own model alone, so the others are read off a converted copy.
        /// </summary>
        private static JsonObject ColorJson(corel.Color color)
        {
            if (color == null) return null;
            var model = CorelJson.Safe(() => color.Type.ToString());
            var json = new JsonObject { ["model"] = model == null ? null : model.Replace("cdrColor", "") };
            if (CorelJson.SafeInt(() => color.IsSpot ? 1 : 0) == 1) json["name"] = CorelJson.Safe(() => color.get_Name(false));
            json["hex"] = CorelJson.Safe(() => color.HexValue);
            json["rgb"] = Components(color, corel.cdrColorType.cdrColorRGB, one => one.ConvertToRGB(),
                one => new JsonArray(one.RGBRed, one.RGBGreen, one.RGBBlue));
            json["cmyk"] = Components(color, corel.cdrColorType.cdrColorCMYK, one => one.ConvertToCMYK(),
                one => new JsonArray(one.CMYKCyan, one.CMYKMagenta, one.CMYKYellow, one.CMYKBlack));
            return json;
        }

        private static JsonArray Components(corel.Color color, corel.cdrColorType model, Action<corel.Color> convert,
            Func<corel.Color, JsonArray> read)
        {
            return CorelJson.Safe(() =>
            {
                if (color.Type == model) return read(color);
                var copy = color.GetCopy();
                convert(copy);
                return read(copy);
            });
        }

        /// <summary>
        /// A pattern is either a library name or the path of a bitmap pattern. AllowedRoots
        /// applies to the second form; library names pass through untouched.
        /// </summary>
        private static string AllowedPattern(string pattern)
        {
            if (string.IsNullOrEmpty(pattern)) return pattern;
            if (pattern.IndexOf('\\') < 0 && pattern.IndexOf('/') < 0 && pattern.IndexOf(':') < 0)
                return pattern;
            return PathPolicy.EnsureAllowed(pattern, "pattern");
        }

        /// <summary>A VGCore Boolean as a JSON boolean, or null when it cannot be read.</summary>
        private static JsonValue Boolean(Func<bool> getter)
        {
            try { return getter(); } catch { return JsonValue.Null; }
        }

        /// <summary>Read a colour argument by name, falling back to an explicit RGB default.</summary>
        private static corel.Color OptionalColor(JsonObject args, string key, int r, int g, int b)
        {
            var value = args[key];
            if (value == null || value.Type == JsonType.Null)
                return CorelBridge.Application.CreateRGBColor(r, g, b);
            return ShapeTarget.ResolveColor(ShapeTarget.WithColor(args, key));
        }
    }
}
