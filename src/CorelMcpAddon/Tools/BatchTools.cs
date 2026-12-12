using System;
using System.Collections.Generic;
using CorelMcp.Json;
using CorelMcp.Corel;
using corel = Corel.Interop.VGCore;

namespace CorelMcp.Tools
{
    /// <summary>
    /// The <c>batch</c> meta-tool: many tool calls in one MCP request, marshalled onto
    /// CorelDRAW's UI thread once, optionally in one undo group with screen optimisation on.
    /// </summary>
    public static class BatchTools
    {
        public static void Register(ToolRegistry registry)
        {
            registry.Define(
                "batch",
                "Run several tools in one request, on one CorelDRAW UI-thread call and, by default, " +
                "in one undo group. Use it for a sequence of edits instead of one call per shape. " +
                "Optionally, give an operation 'groupAs' to group the shapes that operation creates " +
                "under that name at the end of the batch; without it the shapes stay loose. 'groupAs' " +
                "only collects shapes created inside the batch — to group objects that already exist, " +
                "call group_shapes instead. Operations run in order and every one is reported; an " +
                "unknown, disabled or nested 'batch' operation rejects the whole batch before anything " +
                "is changed.",
                Schema.Object(
                    new JsonObject
                    {
                        ["operations"] = new JsonObject
                        {
                            ["type"] = "array",
                            ["description"] =
                                "Ordered operations. Each is { \"tool\": \"<registered tool>\", " +
                                "\"arguments\": { ... } }.",
                            ["minItems"] = 1,
                            ["maxItems"] = BatchExecutor.MaxOperations,
                            ["items"] = new JsonObject
                            {
                                ["type"] = "object",
                                ["properties"] = new JsonObject
                                {
                                    ["tool"] = Schema.Str("Registered tool name; 'batch' is rejected."),
                                    ["arguments"] = new JsonObject
                                    {
                                        ["type"] = "object",
                                        ["description"] = "Arguments for that tool. Default {}."
                                    },
                                    ["groupAs"] = Schema.Str(
                                        "Optional group name. Shapes created by this operation are collected " +
                                        "and grouped under it after the batch. Tag the create operations of " +
                                        "one logical block with the same name. For objects that already " +
                                        "exist use group_shapes instead — groupAs only sees new shapes.")
                                },
                                ["required"] = new JsonArray(new JsonValue[] { "tool" })
                            }
                        },
                        ["continueOnError"] = Schema.Bool(
                            "Continue after a failing operation. Default false: stop and mark the rest skipped."),
                        ["undoGroup"] = Schema.Bool(
                            "Wrap the batch in one CorelDRAW undo group. Default true. false makes each " +
                            "operation its own undo step."),
                        ["optimize"] = Schema.Bool(
                            "Set Application.Optimization while the batch runs and restore it afterwards. " +
                            "Default true.")
                    },
                    "operations"),
                args => CorelBridge.Run<JsonValue>(() => Execute(registry, args)));
        }

        /// <summary>
        /// Validate and execute a batch on the current thread. <see cref="BatchTools.Register"/>'s
        /// handler calls it inside one <see cref="CorelBridge.Run{T}"/>, so the nested
        /// <c>Run</c> calls in the individual tools take the UI-thread fast path.
        /// </summary>
        public static JsonValue Execute(ToolRegistry registry, JsonObject args)
        {
            var request = BatchExecutor.Parse(args, registry);

            // Unit tests call this without CorelDRAW; everything COM-related is optional.
            if (!CorelBridge.IsInitialized)
                return BatchExecutor.Run(request, op => op.Descriptor.Handler(op.Arguments), 0);

            var app = CorelBridge.Application;
            var document = app.ActiveDocument;

            var grouping = request.UndoGroup && document != null && !BatchExecutor.ChangesDocument(request);
            var optimizationSet = false;
            var previousOptimization = false;

            try
            {
                if (request.Optimize)
                {
                    try
                    {
                        previousOptimization = app.Optimization;
                        app.Optimization = true;
                        optimizationSet = true;
                    }
                    catch (Exception ex)
                    {
                        Log.Warn("batch: could not enable Application.Optimization: " + ex.Message);
                    }
                }

                if (grouping)
                {
                    try
                    {
                        document.BeginCommandGroup("CorelDRAW MCP batch");
                    }
                    catch (Exception ex)
                    {
                        Log.Warn("batch: could not open an undo group, running without one: " + ex.Message);
                        grouping = false;
                    }
                }

                var groupAccumulators = new Dictionary<string, GroupAccumulator>(StringComparer.Ordinal);
                var groupWarnings = new List<string>();

                var payload = BatchExecutor.Run(request, op =>
                {
                    if (string.IsNullOrEmpty(op.GroupAs))
                        return op.Descriptor.Handler(op.Arguments);

                    var beforeDocument = CorelBridge.Application.ActiveDocument;
                    var beforeLayer = beforeDocument == null ? null : beforeDocument.ActiveLayer;
                    var before = Snapshot(beforeLayer);

                    var result = op.Descriptor.Handler(op.Arguments);

                    var afterDocument = CorelBridge.Application.ActiveDocument;
                    var afterLayer = afterDocument == null ? null : afterDocument.ActiveLayer;

                    if (!SameLayer(beforeLayer, afterLayer))
                    {
                        groupWarnings.Add("Operation '" + op.Tool + "': the active layer changed, so " +
                                          "its shapes were not added to group '" + op.GroupAs + "'.");
                        return result;
                    }

                    GroupAccumulator accumulator;
                    if (!groupAccumulators.TryGetValue(op.GroupAs, out accumulator))
                    {
                        accumulator = new GroupAccumulator { Layer = afterLayer };
                        groupAccumulators[op.GroupAs] = accumulator;
                    }
                    else if (!SameLayer(accumulator.Layer, afterLayer))
                    {
                        groupWarnings.Add("Operation '" + op.Tool + "': group '" + op.GroupAs +
                                          "' spans layers; shapes on '" + LayerName(afterLayer) +
                                          "' were not added.");
                        return result;
                    }

                    CaptureNew(afterLayer, before, accumulator);
                    return result;
                }, DeadlineMs());

                var groups = ApplyGroups(groupAccumulators);
                if (groups.Count > 0) payload["groups"] = groups;
                AddWarnings(payload, groupWarnings);

                // Report what actually happened, not what was requested.
                payload["undoGroup"] = grouping;
                payload["optimized"] = optimizationSet;
                LogSummary(payload);
                return payload;
            }
            finally
            {
                if (grouping)
                {
                    try { document.EndCommandGroup(); }
                    catch (Exception ex) { Log.Warn("batch: EndCommandGroup failed: " + ex.Message); }
                }

                if (optimizationSet)
                {
                    try { app.Optimization = previousOptimization; }
                    catch (Exception ex)
                    {
                        Log.Warn("batch: could not restore Application.Optimization: " + ex.Message);
                    }
                }
            }
        }

        /// <summary>
        /// Stop issuing operations this long before CorelBridge gives up, so the batch returns a
        /// result (with the remaining operations marked skipped) instead of a client-side timeout.
        /// </summary>
        private static long DeadlineMs()
        {
            var budget = CorelBridge.InvokeTimeoutMs - 10000;
            return budget > 1000 ? budget : 1000;
        }

        /// <summary>Top-level shapes of one layer, keyed by the stable StaticID.</summary>
        private static Dictionary<int, corel.Shape> Snapshot(corel.Layer layer)
        {
            var map = new Dictionary<int, corel.Shape>();
            if (layer == null) return map;

            corel.Shapes shapes;
            int count;
            try
            {
                shapes = layer.Shapes;
                count = shapes.Count;
            }
            catch
            {
                return map;
            }

            for (var i = 1; i <= count; i++)
            {
                corel.Shape shape = null;
                try { shape = shapes[i]; } catch { }
                if (shape == null) continue;

                var id = CorelJson.SafeInt(() => shape.StaticID);
                if (id != null) map[id.Value] = shape;
            }
            return map;
        }

        /// <summary>Add the shapes that appeared since <paramref name="before"/> was taken.</summary>
        private static void CaptureNew(corel.Layer layer, Dictionary<int, corel.Shape> before,
            GroupAccumulator accumulator)
        {
            if (layer == null) return;

            corel.Shapes shapes;
            int count;
            try
            {
                shapes = layer.Shapes;
                count = shapes.Count;
            }
            catch
            {
                return;
            }

            for (var i = 1; i <= count; i++)
            {
                corel.Shape shape = null;
                try { shape = shapes[i]; } catch { }
                if (shape == null) continue;

                var id = CorelJson.SafeInt(() => shape.StaticID);
                if (id == null || before.ContainsKey(id.Value)) continue;
                accumulator.Shapes.Add(shape);
            }
        }

        private static string LayerName(corel.Layer layer)
        {
            return layer == null ? null : CorelJson.Safe(() => layer.Name);
        }

        /// <summary>
        /// COM identities are not reliable for interface pointers; a layer name is unique on a page,
        /// which is where a CorelDRAW group lives anyway.
        /// </summary>
        private static bool SameLayer(corel.Layer first, corel.Layer second)
        {
            if (first == null || second == null) return false;
            var firstName = LayerName(first);
            var secondName = LayerName(second);
            return firstName != null && string.Equals(firstName, secondName, StringComparison.Ordinal);
        }

        /// <summary>Group each tag's collected shapes and name the group.</summary>
        private static JsonArray ApplyGroups(Dictionary<string, GroupAccumulator> groups)
        {
            var result = new JsonArray();

            foreach (var pair in groups)
            {
                var tag = pair.Key;
                var accumulator = pair.Value;
                if (accumulator.Shapes.Count == 0) continue;

                try
                {
                    if (accumulator.Shapes.Count == 1)
                    {
                        var single = accumulator.Shapes[0];
                        try { single.Name = tag; } catch { }
                        result.Add(new JsonObject
                        {
                            ["name"] = tag,
                            ["shapes"] = 1,
                            ["index"] = CorelJson.IndexOn(accumulator.Layer, single)
                        });
                        continue;
                    }

                    var range = ShapeTarget.ToRange(accumulator.Shapes);
                    var group = range.Group();
                    if (group != null)
                    {
                        try { group.Name = tag; } catch { }
                    }

                    result.Add(new JsonObject
                    {
                        ["name"] = tag,
                        ["shapes"] = accumulator.Shapes.Count,
                        ["index"] = group == null ? -1 : CorelJson.IndexOn(accumulator.Layer, group)
                    });
                }
                catch (Exception ex)
                {
                    Log.Warn("batch: could not group '" + tag + "': " + ex.Message);
                    result.Add(new JsonObject
                    {
                        ["name"] = tag,
                        ["shapes"] = accumulator.Shapes.Count,
                        ["error"] = ex.Message
                    });
                }
            }

            return result;
        }

        private static void AddWarnings(JsonObject payload, IEnumerable<string> warnings)
        {
            var array = payload["warnings"] as JsonArray;
            foreach (var warning in warnings)
            {
                if (array == null)
                {
                    array = new JsonArray();
                    payload["warnings"] = array;
                }
                array.Add(warning);
            }
        }

        private sealed class GroupAccumulator
        {
            public corel.Layer Layer;
            public readonly List<corel.Shape> Shapes = new List<corel.Shape>();
        }

        private static void LogSummary(JsonObject payload)
        {
            Log.Info("batch: " + payload["total"] + " op(s), " + payload["succeeded"] + " ok, " +
                     payload["failed"] + " failed, " + payload["skipped"] + " skipped in " +
                     payload["elapsedMs"] + " ms");

            var operations = payload["operations"] as JsonArray;
            if (operations == null) return;

            var shown = 0;
            foreach (var entry in operations)
            {
                var item = entry as JsonObject;
                if (item == null || ToolArgs.Bool(item, "ok", false)) continue;
                if (ToolArgs.Bool(item, "skipped", false)) continue;

                Log.Warn("batch op " + item["index"] + " (" + item["tool"] + ") failed: " + item["error"]);
                if (++shown >= 5) { Log.Warn("batch: further failures are only in the tool result."); break; }
            }
        }
    }
}
