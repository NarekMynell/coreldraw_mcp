using System;
using System.Collections.Generic;
using System.Linq;
using CorelMcp.Json;
using CorelMcp.Corel;
using corel = Corel.Interop.VGCore;

namespace CorelMcp.Tools
{
    /// <summary>Interactive effects: blend, contour, shadow, envelope, extrude, lens, distort and Adjust.</summary>
    public static class EffectTools
    {
        public static void Register(ToolRegistry registry)
        {
            registry.Define(
                "blend_shapes",
                "Blend two shapes together, from the first to the second, straight or along a path (lamps along a letter's line). " +
                "Use the selector, including 'indices', or select exactly two shapes.",
                Schema.WithTarget(
                    ("steps", Schema.Integer("Number of intermediate shapes. Default 20.")),
                    ("angle", Schema.Number("Blend rotation angle in degrees. Default 0.")),
                    ("loop", Schema.Bool("With 'angle': the intermediate shapes go round in an arc as they turn. Default false.")),
                    ("pathIndex", Schema.Index("1-based index on the active layer of the curve the blend goes along.")),
                    ("pathName", Schema.Name("Name of the curve the blend goes along.")),
                    ("spacing", Schema.Number("Along a path, in place of 'steps': how far apart the shapes stand, in document units.")),
                    ("fullPath", Schema.Bool("Along a path: spread over the whole of it. Default false.")),
                    ("rotateShapes", Schema.Bool("Along a path: the intermediate shapes turn with it. Default false."))),
                args =>
                {
                    var steps = ToolArgs.Int(args, "steps", 20);
                    if (steps < 1) throw new ToolArgumentException("'steps' must be at least 1.");
                    var angle = ToolArgs.Number(args, "angle", 0);
                    var loop = ToolArgs.Bool(args, "loop", false);
                    if (angle == 0) ToolArgs.Idle(args, "a blend without an 'angle'", "loop");

                    var pathIndex = ToolArgs.Int(args, "pathIndex", 0);
                    var pathName = ToolArgs.String(args, "pathName", null);
                    var isAlong = pathIndex != 0 || pathName != null;
                    if (!isAlong) ToolArgs.Idle(args, "a blend without 'pathIndex' or 'pathName'", "spacing", "fullPath", "rotateShapes");
                    var isSpaced = args.ContainsKey("spacing");
                    var spacing = ToolArgs.Number(args, "spacing", 0);
                    if (isSpaced && spacing <= 0) throw new ToolArgumentException("'spacing' must be positive.");
                    if (isSpaced) ToolArgs.Idle(args, "a blend by 'spacing'", "steps");
                    var rotate = ToolArgs.Bool(args, "rotateShapes", false);
                    var fullPath = ToolArgs.Bool(args, "fullPath", false);

                    return CorelBridge.Run<JsonValue>(() =>
                    {
                        var shapes = ShapeTarget.ResolveForSelection(args);
                        if (shapes.Count != 2)
                            throw new ToolArgumentException(
                                "Blend needs exactly two shapes; pass 'indices' with two entries or select exactly two.");
                        var path = isAlong ? CorelJson.FindShape(ShapeTools.RequireActiveLayer(), pathIndex, pathName) : null;
                        if (isAlong && path == null) throw new ToolArgumentException("The path shape was not found.");
                        var made = shapes[1].CreateBlend( // what it is given is where the blend begins
                            shapes[0], steps, corel.cdrFountainFillBlendType.cdrDirectFountainFillBlend,
                            isSpaced ? corel.cdrBlendMode.cdrBlendSpacing : corel.cdrBlendMode.cdrBlendSteps, spacing,
                            angle, loop, path, rotate, 0, 0, false);
                        if (fullPath) made.Blend.FullPath = true;
                        Log.Info("Blended " + shapes.Count + " shapes.");
                        var answer = new JsonObject { ["blended"] = shapes.Count };
                        if (isSpaced) answer["spacing"] = spacing;
                        else answer["steps"] = steps;
                        return answer;
                    });
                });

            registry.Define(
                "contour_shape",
                "Add a contour (offset outline) effect to the selected shapes.",
                Schema.WithTarget(
                    ("direction", Schema.Str("inside (default), outside or toCenter.")),
                    ("offset", Schema.Number("Contour offset in document units. Default 1.")),
                    ("steps", Schema.Integer("Number of contour steps. Default 3.")),
                    ("corners", Schema.Str("mitered (default: as sharp as the shape's own), round or bevel."))),
                args =>
                {
                    var offset = ToolArgs.Number(args, "offset", 1);
                    if (offset <= 0) throw new ToolArgumentException("'offset' must be positive.");
                    var steps = ToolArgs.Int(args, "steps", 3);
                    if (steps < 1) throw new ToolArgumentException("'steps' must be at least 1.");

                    var direction = ToolArgs.String(args, "direction", "inside").Trim().ToLowerInvariant();
                    corel.cdrContourDirection directionValue;
                    if (direction == "inside") directionValue = corel.cdrContourDirection.cdrContourInside;
                    else if (direction == "outside") directionValue = corel.cdrContourDirection.cdrContourOutside;
                    else if (direction == "tocenter") directionValue = corel.cdrContourDirection.cdrContourToCenter;
                    else throw new ToolArgumentException("'direction' must be inside, outside or toCenter.");

                    // The ends of an open line go with the corners.
                    var corners = ToolArgs.String(args, "corners", "mitered").Trim().ToLowerInvariant();
                    corel.cdrContourCornerType cornerType;
                    corel.cdrContourEndCapType endType;
                    if (corners == "mitered")
                    {
                        cornerType = corel.cdrContourCornerType.cdrContourCornerMiteredOffsetBevel;
                        endType = corel.cdrContourEndCapType.cdrContourSquareCap;
                    }
                    else if (corners == "round")
                    {
                        cornerType = corel.cdrContourCornerType.cdrContourCornerRound;
                        endType = corel.cdrContourEndCapType.cdrContourRoundCap;
                    }
                    else if (corners == "bevel")
                    {
                        cornerType = corel.cdrContourCornerType.cdrContourCornerBevel;
                        endType = corel.cdrContourEndCapType.cdrContourButtCap;
                    }
                    else throw new ToolArgumentException("'corners' must be mitered, round or bevel.");

                    return CorelBridge.Run<JsonValue>(() =>
                        ShapeTarget.Apply(args, shape => shape.CreateContour(
                            directionValue, offset, steps,
                            corel.cdrFountainFillBlendType.cdrDirectFountainFillBlend,
                            null, null, null, 0, 0, endType, cornerType, 0)));
                });

            registry.Define(
                "drop_shadow",
                "Add a drop shadow to the selected shapes. 'shadowType' is 'flat' (default), " +
                "'bottom', 'top', 'left' or 'right'.",
                Schema.WithTarget(
                    ("shadowType", Schema.Str("flat (default), bottom, top, left or right.")),
                    ("opacity", Schema.Integer("Shadow opacity 0-100. Default 50.")),
                    ("feather", Schema.Integer("Feather width 0-100. Default 15.")),
                    ("offsetX", Schema.Number("Horizontal offset. Default 2.")),
                    ("offsetY", Schema.Number("Vertical offset. Default -2.")),
                    ("color", Schema.Str("Shadow colour as hex, e.g. \"#000000\".")),
                    ("cmyk", Schema.Str("Shadow colour as \"C,M,Y,K\".")),
                    ("gray", Schema.Number("Shadow grey level 0-100 (0 is black, 100 is white)."))),
                args =>
                {
                    var shadowType = ToolArgs.String(args, "shadowType", "flat").Trim().ToLowerInvariant();
                    corel.cdrDropShadowType type;
                    switch (shadowType)
                    {
                        case "flat": type = corel.cdrDropShadowType.cdrDropShadowFlat; break;
                        case "bottom": type = corel.cdrDropShadowType.cdrDropShadowBottom; break;
                        case "top": type = corel.cdrDropShadowType.cdrDropShadowTop; break;
                        case "left": type = corel.cdrDropShadowType.cdrDropShadowLeft; break;
                        case "right": type = corel.cdrDropShadowType.cdrDropShadowRight; break;
                        default: throw new ToolArgumentException(
                            "'shadowType' must be flat, bottom, top, left or right.");
                    }

                    var opacity = ToolArgs.Int(args, "opacity", 50);
                    if (opacity < 0 || opacity > 100)
                        throw new ToolArgumentException("'opacity' must be between 0 and 100.");
                    var feather = ToolArgs.Int(args, "feather", 15);
                    if (feather < 0 || feather > 100)
                        throw new ToolArgumentException("'feather' must be between 0 and 100.");
                    var offsetX = ToolArgs.Number(args, "offsetX", 2);
                    var offsetY = ToolArgs.Number(args, "offsetY", -2);

                    return CorelBridge.Run<JsonValue>(() =>
                    {
                        var color = OptionalColor(args);
                        return ShapeTarget.Apply(args, shape => shape.CreateDropShadow(
                            type, opacity, feather, offsetX, offsetY, color,
                            corel.cdrFeatherType.cdrFeatherGaussianBlur,
                            corel.cdrEdgeType.cdrEdgeLinear, -45, 1, 0, // one that lies aslant: how CorelDRAW lays it
                            corel.cdrMergeMode.cdrMergeNormal));
                    });
                });

            registry.Define(
                "envelope_shape",
                "Apply an envelope effect to the selected shapes. 'mode' is 'horizontal' (default), " +
                "'original', 'putty' or 'vertical'.",
                Schema.WithTarget(
                    ("mode", Schema.Str("horizontal (default), original, putty or vertical.")),
                    ("preset", Schema.Integer("Envelope preset index. Default 1.")),
                    ("keepLines", Schema.Bool("Straight lines stay straight. Default false: they bend with the envelope."))),
                args =>
                {
                    var mode = ToolArgs.String(args, "mode", "horizontal").Trim().ToLowerInvariant();
                    corel.cdrEnvelopeMode modeValue;
                    switch (mode)
                    {
                        case "horizontal": modeValue = corel.cdrEnvelopeMode.cdrEnvelopeHorizontal; break;
                        case "original": modeValue = corel.cdrEnvelopeMode.cdrEnvelopeOriginal; break;
                        case "putty": modeValue = corel.cdrEnvelopeMode.cdrEnvelopePutty; break;
                        case "vertical": modeValue = corel.cdrEnvelopeMode.cdrEnvelopeVertical; break;
                        default: throw new ToolArgumentException(
                            "'mode' must be horizontal, original, putty or vertical.");
                    }

                    var preset = ToolArgs.Int(args, "preset", 1);
                    var keepLines = ToolArgs.Bool(args, "keepLines", false);
                    return CorelBridge.Run<JsonValue>(() =>
                        ShapeTarget.Apply(args, shape => shape.CreateEnvelope(preset, modeValue, keepLines)));
                });

            registry.Define(
                "extrude_shape",
                "Extrude the selected shapes. 'extrudeType' is 'smallBack' (default), 'smallFront', " +
                "'bigBack', 'bigFront', 'backParallel' or 'frontParallel'.",
                Schema.WithTarget(
                    ("extrudeType", Schema.Str("smallBack (default), smallFront, bigBack, bigFront, backParallel or frontParallel.")),
                    ("depth", Schema.Number("How far it goes towards the vanishing point, as the Depth box has it. Default 5. " +
                                            "backParallel and frontParallel go by the point alone.")),
                    ("vpX", Schema.Number("Vanishing point X coordinate, in document units. Default 0.")),
                    ("vpY", Schema.Number("Vanishing point Y coordinate, in document units. Default 0.")),
                    ("shading", Schema.Str("objectFill (default), solidFill or colorShading.")),
                    ("bevelDepth", Schema.Number("Bevel depth, in document units. Default 0."))),
                args =>
                {
                    var type = ToolArgs.String(args, "extrudeType", "smallBack").Trim().ToLowerInvariant();
                    corel.cdrExtrudeType extrudeType;
                    switch (type)
                    {
                        case "smallback": extrudeType = corel.cdrExtrudeType.cdrExtrudeSmallBack; break;
                        case "smallfront": extrudeType = corel.cdrExtrudeType.cdrExtrudeSmallFront; break;
                        case "bigback": extrudeType = corel.cdrExtrudeType.cdrExtrudeBigBack; break;
                        case "bigfront": extrudeType = corel.cdrExtrudeType.cdrExtrudeBigFront; break;
                        case "backparallel": extrudeType = corel.cdrExtrudeType.cdrExtrudeBackParallel; break;
                        case "frontparallel": extrudeType = corel.cdrExtrudeType.cdrExtrudeFrontParallel; break;
                        default: throw new ToolArgumentException(
                            "'extrudeType' must be smallBack, smallFront, bigBack, bigFront, backParallel or frontParallel.");
                    }

                    var shading = ToolArgs.String(args, "shading", "objectFill").Trim().ToLowerInvariant();
                    corel.cdrExtrudeShading shadingValue;
                    if (shading == "objectfill") shadingValue = corel.cdrExtrudeShading.cdrExtrudeObjectFill;
                    else if (shading == "solidfill") shadingValue = corel.cdrExtrudeShading.cdrExtrudeSolidFill;
                    else if (shading == "colorshading") shadingValue = corel.cdrExtrudeShading.cdrExtrudeColorShading;
                    else throw new ToolArgumentException(
                        "'shading' must be objectFill, solidFill or colorShading.");

                    var depth = ToolArgs.Number(args, "depth", 5);
                    if (depth <= 0) throw new ToolArgumentException("'depth' must be positive.");
                    if (type.EndsWith("parallel")) ToolArgs.Idle(args, "a parallel extrusion, which goes by 'vpX' and 'vpY'", "depth");
                    var vpX = ToolArgs.Number(args, "vpX", 0);
                    var vpY = ToolArgs.Number(args, "vpY", 0);
                    var bevelDepth = ToolArgs.Number(args, "bevelDepth", 0);

                    return CorelBridge.Run<JsonValue>(() =>
                        ShapeTarget.Apply(args, shape => shape.CreateExtrude(
                            extrudeType, corel.cdrExtrudeVPType.cdrVPLockedToShape, vpX, vpY, depth,
                            shadingValue, null, null, bevelDepth, 45, null, false)));
                });

            registry.Define(
                "lens_shape",
                "Apply a lens effect to the selected shapes. 'lensType' is 'magnify' (default), " +
                "'fishEye', 'wireframe', 'colorLimit', 'colorAdd', 'invert', 'brighten', " +
                "'tintedGrayscale', 'heatMap', 'transparency' or 'customColorMap'.",
                Schema.WithTarget(
                    ("lensType", Schema.Str("magnify (default), fishEye, wireframe, colorLimit, colorAdd, invert, brighten, tintedGrayscale, heatMap, transparency or customColorMap.")),
                    ("rate", Schema.Number("How many times larger for magnify (1-100, default 2); else how strong, in percent (default 50).")),
                    ("color", Schema.Str("The colour of colorLimit, colorAdd, tintedGrayscale and transparency, the first one of " +
                                         "customColorMap: hex (\"#FFCC00\") or C,M,Y,K (\"0,25,90,20\").")),
                    ("toColor", Schema.Str("The last colour of customColorMap."))),
                args =>
                {
                    var name = ToolArgs.String(args, "lensType", "magnify").Trim().ToLowerInvariant();
                    corel.cdrLensType lensType;
                    switch (name)
                    {
                        case "magnify": lensType = corel.cdrLensType.cdrLensMagnify; break;
                        case "fisheye": lensType = corel.cdrLensType.cdrLensFishEye; break;
                        case "wireframe": lensType = corel.cdrLensType.cdrLensWireframe; break;
                        case "colorlimit": lensType = corel.cdrLensType.cdrLensColorLimit; break;
                        case "coloradd": lensType = corel.cdrLensType.cdrLensColorAdd; break;
                        case "invert": lensType = corel.cdrLensType.cdrLensInvert; break;
                        case "brighten": lensType = corel.cdrLensType.cdrLensBrighten; break;
                        case "tintedgrayscale": lensType = corel.cdrLensType.cdrLensTintedGrayscale; break;
                        case "heatmap": lensType = corel.cdrLensType.cdrLensHeatMap; break;
                        case "transparency": lensType = corel.cdrLensType.cdrLensTransparency; break;
                        case "customcolormap": lensType = corel.cdrLensType.cdrLensCustomColorMap; break;
                        default: throw new ToolArgumentException("Unknown lens type '" + name + "'.");
                    }

                    var rate = ToolArgs.Number(args, "rate", name == "magnify" ? 2 : 50);
                    if (!new[] { "colorlimit", "coloradd", "tintedgrayscale", "transparency", "customcolormap" }.Contains(name))
                        ToolArgs.Idle(args, "this lens", "color");
                    if (name != "customcolormap") ToolArgs.Idle(args, "this lens", "toColor");
                    if (new[] { "wireframe", "invert", "tintedgrayscale", "heatmap", "customcolormap" }.Contains(name))
                        ToolArgs.Idle(args, "this lens", "rate");
                    return CorelBridge.Run<JsonValue>(() =>
                    {
                        var from = args.ContainsKey("color") ? ShapeTarget.ResolveColor(ShapeTarget.WithColor(args, "color")) : null;
                        var to = args.ContainsKey("toColor") ? ShapeTarget.ResolveColor(ShapeTarget.WithColor(args, "toColor")) : null;
                        return ShapeTarget.Apply(args, shape =>
                        {
                            // As it is made it takes the two colours of a map alone.
                            var made = shape.CreateLens(lensType, rate, name == "customcolormap" ? from : null, to,
                                corel.cdrFountainFillBlendType.cdrDirectFountainFillBlend);
                            if (from != null && name != "customcolormap") made.Lens.Color = from;
                        });
                    });
                });

            registry.Define(
                "distort_shape",
                "Apply a distortion to the selected shapes. 'distortType' is 'pushPull' (default), " +
                "'twister' or 'zipper'.",
                Schema.WithTarget(
                    ("distortType", Schema.Str("pushPull (default), twister or zipper.")),
                    ("originX", Schema.Number("Its centre, counted to the right from the shape's own. Default 0.")),
                    ("originY", Schema.Number("Its centre, counted upwards from the shape's own. Default 0.")),
                    ("amplitude", Schema.Integer("Push/pull or zipper: how strong, 0-100. Default 20.")),
                    ("angle", Schema.Number("Twister rotation angle in degrees. Default 30.")),
                    ("frequency", Schema.Integer("Zipper: how many points, 0-100. Default 10.")),
                    ("random", Schema.Bool("Zipper: random offsets. Default false.")),
                    ("smooth", Schema.Bool("Zipper: smooth distortion. Default true.")),
                    ("local", Schema.Bool("Zipper: local distortion. Default false."))),
                args =>
                {
                    var name = ToolArgs.String(args, "distortType", "pushPull").Trim().ToLowerInvariant();
                    if (name != "pushpull" && name != "twister" && name != "zipper")
                        throw new ToolArgumentException("'distortType' must be pushPull, twister or zipper.");
                    if (name == "twister") ToolArgs.Idle(args, "a twister", "amplitude");
                    else ToolArgs.Idle(args, "a distortion that isn't 'twister'", "angle");
                    if (name != "zipper") ToolArgs.Idle(args, "a distortion that isn't 'zipper'", "frequency", "random", "smooth", "local");

                    var originX = ToolArgs.Number(args, "originX", 0);
                    var originY = ToolArgs.Number(args, "originY", 0);
                    var amplitude = ToolArgs.Int(args, "amplitude", 20);
                    var angle = ToolArgs.Number(args, "angle", 30);
                    var frequency = ToolArgs.Int(args, "frequency", 10);
                    var random = ToolArgs.Bool(args, "random", false);
                    var smooth = ToolArgs.Bool(args, "smooth", true);
                    var local = ToolArgs.Bool(args, "local", false);

                    return CorelBridge.Run<JsonValue>(() =>
                        ShapeTarget.Apply(args, shape =>
                        {
                            switch (name)
                            {
                                case "pushpull":
                                    shape.CreatePushPullDistortion(originX, originY, amplitude);
                                    break;
                                case "twister":
                                    shape.CreateTwisterDistortion(originX, originY, angle);
                                    break;
                                default:
                                    shape.CreateZipperDistortion(
                                        originX, originY, amplitude, frequency, random, smooth, local);
                                    break;
                            }
                        }));
                });

            registry.Define(
                "adjust_color",
                "Apply a colour adjustment (menu Effects > Adjust) to the selected shapes.",
                Schema.Required(
                    ("adjustment", Schema.Str("invert, gamma, posterize, colorBalance, bci (brightness, contrast, intensity) or hsl."))).WithTarget(
                    ("gamma", Schema.Number("Gamma value for 'gamma'. Default 1.5.")),
                    ("levels", Schema.Integer("Posterize levels 2-32. Default 6.")),
                    ("cyan", Schema.Integer("Color balance cyan/red -100..100.")),
                    ("magenta", Schema.Integer("Color balance magenta/green -100..100.")),
                    ("yellow", Schema.Integer("Color balance yellow/blue -100..100.")),
                    ("shadows", Schema.Bool("Color balance: apply to shadows. Default true.")),
                    ("midtones", Schema.Bool("Color balance: apply to midtones. Default true.")),
                    ("highlights", Schema.Bool("Color balance: apply to highlights. Default true.")),
                    ("preserveLuminosity", Schema.Bool("Color balance: preserve luminosity. Default true.")),
                    ("brightness", Schema.Integer("Brightness/contrast/intensity -100..100.")),
                    ("contrast", Schema.Integer("Contrast adjustment, -100 to 100.")),
                    ("intensity", Schema.Integer("Intensity adjustment, -100 to 100.")),
                    ("hue", Schema.Number("Hue shift in degrees, -180 to 180.")),
                    ("saturation", Schema.Number("Saturation shift -100..100.")),
                    ("lightness", Schema.Number("Lightness shift -100..100."))),
                args =>
                {
                    var adjustment = ToolArgs.String(args, "adjustment").Trim().ToLowerInvariant();
                    if (Adjusted.TryGetValue(adjustment, out var own))
                    {
                        ToolArgs.Idle(args, "'" + adjustment + "'", Adjusted.Values.SelectMany(one => one).Except(own).ToArray());
                        if (own.Length > 1 && own.All(one => ToolArgs.String(args, one, "0") == "0" || args[one].Type == JsonType.Boolean))
                            throw new ToolArgumentException(
                                "Give how much: " + string.Join(", ", own.Take(3).Select(one => "'" + one + "'")) + ".");
                    }
                    switch (adjustment)
                    {
                        case "invert":
                            return CorelBridge.Run<JsonValue>(() =>
                                ShapeTarget.Apply(args, shape => shape.ApplyEffectInvert()));

                        case "gamma":
                        {
                            var gamma = ToolArgs.Number(args, "gamma", 1.5);
                            if (gamma <= 0) throw new ToolArgumentException("'gamma' must be positive.");
                            return CorelBridge.Run<JsonValue>(() =>
                                ShapeTarget.Apply(args, shape => shape.ApplyEffectGamma(gamma)));
                        }

                        case "posterize":
                        {
                            var levels = ToolArgs.Int(args, "levels", 6);
                            if (levels < 2 || levels > 32)
                                throw new ToolArgumentException("'levels' must be between 2 and 32.");
                            return CorelBridge.Run<JsonValue>(() =>
                                ShapeTarget.Apply(args, shape => shape.ApplyEffectPosterize(levels)));
                        }

                        case "colorbalance":
                        {
                            var cyan = Clamp(ToolArgs.Int(args, "cyan", 0), "cyan");
                            var magenta = Clamp(ToolArgs.Int(args, "magenta", 0), "magenta");
                            var yellow = Clamp(ToolArgs.Int(args, "yellow", 0), "yellow");
                            var shadows = ToolArgs.Bool(args, "shadows", true);
                            var midtones = ToolArgs.Bool(args, "midtones", true);
                            var highlights = ToolArgs.Bool(args, "highlights", true);
                            var preserve = ToolArgs.Bool(args, "preserveLuminosity", true);
                            if (!shadows && !midtones && !highlights)
                                throw new ToolArgumentException("Without 'shadows', 'midtones' and 'highlights' nothing is left to balance.");
                            return CorelBridge.Run<JsonValue>(() =>
                                ShapeTarget.Apply(args, shape => shape.ApplyEffectColorBalance(
                                    cyan, magenta, yellow, shadows, midtones, highlights, preserve)));
                        }

                        case "bci":
                        {
                            var brightness = Clamp(ToolArgs.Int(args, "brightness", 0), "brightness");
                            var contrast = Clamp(ToolArgs.Int(args, "contrast", 0), "contrast");
                            var intensity = Clamp(ToolArgs.Int(args, "intensity", 0), "intensity");
                            return CorelBridge.Run<JsonValue>(() =>
                                ShapeTarget.Apply(args, shape =>
                                    shape.ApplyEffectBCI(brightness, contrast, intensity)));
                        }

                        case "hsl":
                        {
                            var hue = Clamp(ToolArgs.Number(args, "hue", 0), "hue", 180);
                            var saturation = Clamp(ToolArgs.Number(args, "saturation", 0), "saturation");
                            var lightness = Clamp(ToolArgs.Number(args, "lightness", 0), "lightness");
                            return CorelBridge.Run<JsonValue>(() =>
                                ShapeTarget.Apply(args, shape =>
                                    shape.ApplyEffectHSL(hue, saturation, lightness)));
                        }

                        default:
                            throw new ToolArgumentException(
                                "'adjustment' must be invert, gamma, posterize, colorBalance, bci or hsl.");
                    }
                });

            registry.Define(
                "clear_effect",
                "Remove an interactive effect from the selected shapes. 'effect' is 'blend', " +
                "'contour', 'distortion', 'dropShadow', 'envelope', 'extrude', 'lens', " +
                "'perspective', 'textOnPath', 'innerShadow', 'custom' or 'all'.",
                Schema.WithTarget(("effect", Schema.Str("Effect to remove: blend, contour, distortion, dropShadow, envelope, extrude, lens, perspective, textOnPath, innerShadow, custom or all."))),
                args =>
                {
                    var name = ToolArgs.String(args, "effect", "all").Trim().ToLowerInvariant();
                    var types = new List<corel.cdrEffectType>();
                    switch (name)
                    {
                        case "blend": types.Add(corel.cdrEffectType.cdrBlend); break;
                        case "contour": types.Add(corel.cdrEffectType.cdrContour); break;
                        case "distortion": types.Add(corel.cdrEffectType.cdrDistortion); break;
                        case "dropshadow": types.Add(corel.cdrEffectType.cdrDropShadow); break;
                        case "envelope": types.Add(corel.cdrEffectType.cdrEnvelope); break;
                        case "extrude": types.Add(corel.cdrEffectType.cdrExtrude); break;
                        case "lens": types.Add(corel.cdrEffectType.cdrLens); break;
                        case "perspective": types.Add(corel.cdrEffectType.cdrPerspective); break;
                        case "textonpath":
                            types.Add(corel.cdrEffectType.cdrTextOnPath);
                            types.Add(corel.cdrEffectType.cdrControlPath);
                            break;
                        case "innershadow": types.Add(corel.cdrEffectType.cdrInnerShadow); break;
                        case "custom": types.Add(corel.cdrEffectType.cdrCustomEffect); break;
                        case "all":
                            types.Add(corel.cdrEffectType.cdrBlend);
                            types.Add(corel.cdrEffectType.cdrContour);
                            types.Add(corel.cdrEffectType.cdrDistortion);
                            types.Add(corel.cdrEffectType.cdrDropShadow);
                            types.Add(corel.cdrEffectType.cdrEnvelope);
                            types.Add(corel.cdrEffectType.cdrExtrude);
                            types.Add(corel.cdrEffectType.cdrLens);
                            types.Add(corel.cdrEffectType.cdrPerspective);
                            types.Add(corel.cdrEffectType.cdrTextOnPath);
                            types.Add(corel.cdrEffectType.cdrControlPath);
                            types.Add(corel.cdrEffectType.cdrInnerShadow);
                            types.Add(corel.cdrEffectType.cdrCustomEffect);
                            break;
                        default: throw new ToolArgumentException("Unknown effect '" + name + "'.");
                    }

                    return CorelBridge.Run<JsonValue>(() =>
                    {
                        var shapes = ShapeTarget.Resolve(args);
                        var before = shapes.Sum(Effects);
                        Exception refused = null;
                        var taken = 0;
                        foreach (var shape in shapes)
                            foreach (var type in types)
                            {
                                try
                                {
                                    shape.ClearEffect(type);
                                    taken++;
                                }
                                catch (Exception ex) { refused = ex; } // a shape without that effect may refuse
                            }
                        if (taken == 0) throw new InvalidOperationException("Nothing was removed: " + refused.Message, refused);
                        return new JsonObject
                        {
                            ["shapes"] = shapes.Count, ["effectsBefore"] = before, ["effectsLeft"] = shapes.Sum(Effects)
                        };
                    });
                });

            registry.Define(
                "flatten_effects",
                "Flatten every interactive effect on the selected shapes into plain curves.",
                Schema.WithTarget(),
                args => CorelBridge.Run<JsonValue>(() =>
                    ShapeTarget.Apply(args, shape => shape.FlattenEffects())));

            registry.Define(
                "separate_shape",
                "Separate the selected shapes from their effects (the inverse of Apply).",
                Schema.WithTarget(),
                args => CorelBridge.Run<JsonValue>(() =>
                    ShapeTarget.Apply(args, shape => shape.Separate())));
        }

        /// <summary>What each adjustment of adjust_color goes by.</summary>
        private static readonly Dictionary<string, string[]> Adjusted = new Dictionary<string, string[]>
        {
            ["invert"] = new string[0],
            ["gamma"] = new[] { "gamma" },
            ["posterize"] = new[] { "levels" },
            ["colorbalance"] = new[] { "cyan", "magenta", "yellow", "shadows", "midtones", "highlights", "preserveLuminosity" },
            ["bci"] = new[] { "brightness", "contrast", "intensity" },
            ["hsl"] = new[] { "hue", "saturation", "lightness" }
        };

        private static int Effects(corel.Shape shape)
        {
            return CorelJson.SafeInt(() => shape.Effects.Count) ?? 0;
        }

        private static int Clamp(int value, string name)
        {
            return (int)Clamp((double)value, name);
        }

        private static double Clamp(double value, string name, int most = 100)
        {
            if (value < -most || value > most)
                throw new ToolArgumentException("'" + name + "' must be between -" + most + " and " + most + ".");
            return value;
        }

        private static corel.Color OptionalColor(JsonObject args)
        {
            if (args.ContainsKey("color") || args.ContainsKey("cmyk") || args.ContainsKey("gray"))
                return ShapeTarget.ResolveColor(args);
            return CorelBridge.Application.CreateRGBColor(0, 0, 0);
        }

    }
}
