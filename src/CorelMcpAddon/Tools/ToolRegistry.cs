using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using CorelMcp.Json;

namespace CorelMcp.Tools
{
    /// <summary>Describes one MCP tool: metadata + JSON Schema + handler.</summary>
    public class ToolDescriptor
    {
        public string Name;
        public string Description;
        public JsonObject InputSchema;
        public Func<JsonObject, JsonValue> Handler;

        /// <summary>The tool's <c>_meta</c>, for clients that read one; null leaves it out.</summary>
        public JsonObject Meta;

        /// <summary>Why the tool cannot run inside <c>batch</c>; null when it can.</summary>
        public string NotInBatch;

        /// <summary>
        /// Refuse what the tool would pass over: an argument it doesn't have, an index below the first, a name without a
        /// letter, a list where one thing is asked for. 'layers' for 'layer' would export the whole page and 'index': 0 colour
        /// whatever is selected, and the answer would say that all went well. What is given as null isn't given, and is taken
        /// out: 'visible': null must not show a layer. All that it needs and hasn't got is named at once, before a batch it
        /// stands in has begun.
        /// </summary>
        public void Check(JsonObject args)
        {
            var fault = Fault(InputSchema, args, "");
            if (fault != null) throw new ToolArgumentException(fault + " Nothing was done.");
        }

        /// <param name="where">Which of the arguments these lie in, for the words; "" for the arguments themselves.</param>
        private string Fault(JsonObject schema, JsonObject given, string where)
        {
            // An object whose fields the schema doesn't name (a batch's 'arguments') is looked at by whoever takes it.
            if (where.Length > 0 && !schema.ContainsKey("properties")) return null;
            var known = schema["properties"] as JsonObject ?? new JsonObject();
            foreach (var none in given.Keys.Where(one => given[one].Type == JsonType.Null).ToArray()) given.Remove(none);
            var said = given.Keys.ToArray();
            var strange = said.Where(one => !known.ContainsKey(one)).ToArray();
            if (strange.Length > 0)
                return "'" + Name + "' has no argument '" + string.Join("', '", strange) + "'" + where + "; it takes " +
                       (known.Count == 0 ? "none" : string.Join(", ", known.Keys)) + ".";
            var missing = (schema["required"] as JsonArray ?? new JsonArray()).Select(one => one.AsString()).Except(said).ToArray();
            if (missing.Length > 0)
                return "Missing required argument" + (missing.Length > 1 ? "s '" : " '") + string.Join("', '", missing) + "'" + where + ".";
            return said.Select(one => Fault((JsonObject)known[one], given[one], "'" + one + "'" + where))
                       .FirstOrDefault(one => one != null);
        }

        private string Fault(JsonObject schema, JsonValue value, string what)
        {
            if (schema["anyOf"] is JsonArray choices)
            {
                var kind = value is JsonArray ? "array" : "object";
                schema = choices.OfType<JsonObject>().FirstOrDefault(one => one["type"].AsString() == kind) ?? new JsonObject();
            }
            var asked = schema["type"]?.AsString();
            var many = value is JsonArray ? "array" : value is JsonObject ? "object" : null;
            if (many != null && asked != null && asked != many)
                return what + " must be " + Called(asked) + ", not " + Called(many) + ".";
            if (value is JsonObject fields) return Fault(schema, fields, " in " + what);
            if (value is JsonArray list)
                return schema["items"] is JsonObject item
                    ? list.Select((one, i) => Fault(item, one, what + " " + (i + 1))).FirstOrDefault(one => one != null)
                    : null;
            if (schema.ContainsKey("minimum") && Said(value) < Said(schema["minimum"]))
                return what + " must be " + schema["minimum"].AsString() + " or more, not " + value.AsString() + ".";
            if (schema.ContainsKey("minLength") && string.IsNullOrWhiteSpace(value.AsString()))
                return what + " is empty: say which, or leave it out.";
            return null;
        }

        /// <summary>A kind of value, as the refusal calls it.</summary>
        private static string Called(string type)
        {
            switch (type)
            {
                case "array": return "a list";
                case "object": return "an object";
                case "string": return "a text";
                case "boolean": return "true or false";
                default: return "a number";
            }
        }

        /// <summary>The number a value is, also one written as text; one that is none is for the tool to refuse.</summary>
        private static double Said(JsonValue value)
        {
            double number;
            return double.TryParse(value.AsString(), NumberStyles.Any, CultureInfo.InvariantCulture, out number)
                ? number : double.NaN;
        }

        public JsonObject ToJson()
        {
            var json = new JsonObject
            {
                ["name"] = Name,
                ["description"] = Description,
                ["inputSchema"] = InputSchema
            };
            if (Meta != null) json["_meta"] = Meta;
            return json;
        }
    }

    /// <summary>Name -> tool descriptor registry.</summary>
    public class ToolRegistry
    {
        private readonly Dictionary<string, ToolDescriptor> _tools =
            new Dictionary<string, ToolDescriptor>(StringComparer.Ordinal);

        public void Add(ToolDescriptor tool)
        {
            if (tool == null) throw new ArgumentNullException("tool");
            _tools[tool.Name] = tool;
        }

        public void Define(string name, string description, JsonObject schema, Func<JsonObject, JsonValue> handler)
        {
            Add(new ToolDescriptor
            {
                Name = name,
                Description = description,
                InputSchema = schema ?? new JsonObject { ["type"] = "object", ["properties"] = new JsonObject() },
                Handler = handler
            });
        }

        public bool TryGet(string name, out ToolDescriptor tool)
        {
            return _tools.TryGetValue(name ?? string.Empty, out tool);
        }

        /// <summary>
        /// Set by <c>McpProtocol</c> so a batch cannot reach a tool the user disabled. The check is
        /// read at call time, because the disabled set is replaced wholesale while the server runs.
        /// </summary>
        public void SetDisabledCheck(Func<string, bool> check)
        {
            _isDisabled = check;
        }

        public bool IsDisabled(string name)
        {
            var check = _isDisabled;
            return check != null && check(name ?? string.Empty);
        }

        private volatile Func<string, bool> _isDisabled;

        public IReadOnlyList<ToolDescriptor> List()
        {
            return _tools.Values.OrderBy(t => t.Name, StringComparer.Ordinal).ToList();
        }

        public JsonArray ListAsJson()
        {
            var array = new JsonArray();
            foreach (var tool in List()) array.Add(tool.ToJson());
            return array;
        }
    }

    /// <summary>Helpers for reading typed values out of a tool-call arguments object.</summary>
    public static class ToolArgs
    {
        public static JsonObject Object(JsonObject args)
        {
            return args ?? new JsonObject();
        }

        private static JsonValue Require(JsonObject args, string name)
        {
            var token = args?[name];
            if (token == null || token.Type == JsonType.Null)
                throw new ToolArgumentException("Missing required argument '" + name + "'.");
            return token;
        }

        public static double Number(JsonObject args, string name)
        {
            var token = Require(args, name);
            if (token.Type == JsonType.Integer || token.Type == JsonType.Float)
                return token.Value<double>();
            double parsed;
            if (double.TryParse(token.AsString(), System.Globalization.NumberStyles.Any,
                    System.Globalization.CultureInfo.InvariantCulture, out parsed))
                return parsed;
            throw new ToolArgumentException("Argument '" + name + "' must be a number.");
        }

        public static double Number(JsonObject args, string name, double fallback)
        {
            var token = args?[name];
            if (token == null || token.Type == JsonType.Null) return fallback;
            return Number(args, name);
        }

        public static string String(JsonObject args, string name)
        {
            var token = Require(args, name);
            return token.AsString();
        }

        public static string String(JsonObject args, string name, string fallback)
        {
            var token = args?[name];
            if (token == null || token.Type == JsonType.Null) return fallback;
            var value = token.AsString();
            return string.IsNullOrEmpty(value) ? fallback : value;
        }

        public static bool Bool(JsonObject args, string name, bool fallback)
        {
            var token = args?[name];
            if (token == null || token.Type == JsonType.Null) return fallback;
            if (token.Type == JsonType.Boolean) return token.Value<bool>();
            bool parsed;
            if (bool.TryParse(token.AsString(), out parsed)) return parsed;
            throw new ToolArgumentException("Argument '" + name + "' must be true or false.");
        }

        public static int Int(JsonObject args, string name, int fallback)
        {
            var token = args?[name];
            if (token == null || token.Type == JsonType.Null) return fallback;
            return (int)Math.Round(Number(args, name));
        }

        /// <summary>
        /// Refuse arguments that say nothing about what the call chose: passed over, the answer would say that all went well.
        /// </summary>
        public static void Idle(JsonObject args, string chosen, params string[] names)
        {
            var idle = names.Where(args.ContainsKey).ToArray();
            if (idle.Length > 0)
                throw new ToolArgumentException(
                    "'" + string.Join("', '", idle) + "' says nothing about " + chosen + ". Nothing was done.");
        }
    }

    /// <summary>Thrown for invalid tool arguments; surfaced as an MCP tool error.</summary>
    public class ToolArgumentException : Exception
    {
        public ToolArgumentException(string message) : base(message) { }
    }

    /// <summary>Builders for small JSON Schema fragments used by tool definitions.</summary>
    public static class Schema
    {
        /// <summary>An object schema from explicit properties plus a list of required names.</summary>
        public static JsonObject Object(JsonObject properties, params string[] required)
        {
            return new JsonObject
            {
                ["type"] = "object",
                ["properties"] = properties ?? new JsonObject(),
                ["required"] = new JsonArray(required ?? new string[0])
            };
        }

        /// <summary>An object schema where every listed property is required.</summary>
        public static JsonObject Required(params (string name, JsonObject schema)[] properties)
        {
            var props = new JsonObject();
            var required = new JsonArray();
            foreach (var (name, schema) in properties)
            {
                props[name] = schema;
                required.Add(name);
            }
            return new JsonObject
            {
                ["type"] = "object",
                ["properties"] = props,
                ["required"] = required
            };
        }

        public static JsonObject Number(string description)
        {
            return new JsonObject { ["type"] = "number", ["description"] = description };
        }

        public static JsonObject Integer(string description)
        {
            return new JsonObject { ["type"] = "integer", ["description"] = description };
        }

        /// <summary>Which one, counted from 1. 0 is refused: the tool would take it for none given.</summary>
        public static JsonObject Index(string description)
        {
            return new JsonObject { ["type"] = "integer", ["minimum"] = 1, ["description"] = description };
        }

        public static JsonObject Str(string description)
        {
            return new JsonObject { ["type"] = "string", ["description"] = description };
        }

        /// <summary>The name of what the call is about. An empty one is refused: the tool would take it for none given.</summary>
        public static JsonObject Name(string description)
        {
            return new JsonObject { ["type"] = "string", ["minLength"] = 1, ["description"] = description };
        }

        public static JsonObject Bool(string description)
        {
            return new JsonObject { ["type"] = "boolean", ["description"] = description };
        }

        /// <summary>An array of plain numbers, e.g. a batch of guide positions or shape indices.</summary>
        public static JsonObject NumberArray(string description)
        {
            return new JsonObject
            {
                ["type"] = "array",
                ["description"] = description,
                ["items"] = new JsonObject { ["type"] = "number" }
            };
        }

        /// <summary>An array of points, each an [x, y] pair or a named point object.</summary>
        public static JsonObject PointArray(string description)
        {
            return new JsonObject
            {
                ["type"] = "array",
                ["description"] = description,
                ["items"] = PointElement()
            };
        }

        /// <summary>A single point, either an [x, y] pair or a named point object.</summary>
        public static JsonObject Point(string description)
        {
            var point = PointElement();
            point["description"] = description;
            return point;
        }

        /// <summary>
        /// A point in either accepted form. The named form additionally carries the Bezier
        /// control points of a path segment.
        /// </summary>
        private static JsonObject PointElement()
        {
            return new JsonObject
            {
                ["anyOf"] = new JsonArray(
                    new JsonObject
                    {
                        ["type"] = "array",
                        ["items"] = new JsonObject { ["type"] = "number" },
                        ["minItems"] = 2
                    },
                    new JsonObject
                    {
                        ["type"] = "object",
                        ["properties"] = new JsonObject
                        {
                            ["x"] = Number("X."),
                            ["y"] = Number("Y."),
                            ["c1x"] = Number("Bezier: incoming control point X."),
                            ["c1y"] = Number("Bezier: incoming control point Y."),
                            ["c2x"] = Number("Bezier: outgoing control point X."),
                            ["c2y"] = Number("Bezier: outgoing control point Y.")
                        },
                        ["required"] = new JsonArray(new JsonValue[] { "x", "y" })
                    })
            };
        }

        /// <summary>Adds optional (non-required) properties to an existing object schema.</summary>
        public static JsonObject WithOptional(this JsonObject schema, params (string name, JsonObject property)[] optional)
        {
            var props = schema["properties"] as JsonObject;
            if (props == null)
            {
                props = new JsonObject();
                schema["properties"] = props;
            }
            foreach (var (name, property) in optional) props[name] = property;
            return schema;
        }

        /// <summary>
        /// Standard "which shapes" selector shared by every tool that acts on existing
        /// shapes. When nothing is given the current selection is used.
        /// </summary>
        public static JsonObject Target()
        {
            return Object(Selector());
        }

        /// <summary>The selector properties shared by every tool that acts on existing shapes.</summary>
        private static readonly string[] SelectorKeys = { "index", "indices", "name", "type", "all", "layer", "group" };

        /// <summary>The selector properties, without the schema wrapper.</summary>
        private static JsonObject Selector()
        {
            return new JsonObject
            {
                ["index"] = Index("1-based index in the target container (the layer, or the group given in 'group')."),
                ["indices"] = NumberArray(
                    "1-based shape indices to act on together, e.g. [1,3,5]. Wins over 'index', 'name', " +
                    "'type' and 'all'; 'layer' and 'group' still say where the indices are counted."),
                ["name"] = Name("Shape name."),
                ["type"] = Name("Shape type: rectangle, ellipse, curve, polygon, text, group, bitmap."),
                ["all"] = Bool("Apply to every object in the target container."),
                ["layer"] = Name("Layer to look in. Default: the active layer."),
                ["group"] = Name("Path of a group to look inside, e.g. \"Group\" or \"Group / Nested\".")
            };
        }

        /// <summary>The part of the selector that names one shape.</summary>
        internal static JsonObject WithOne(this JsonObject schema)
        {
            var selector = Selector();
            foreach (var key in new[] { "index", "name", "layer", "group" })
                ((JsonObject)schema["properties"])[key] = selector[key];
            return schema;
        }

        internal static JsonObject WithOne()
        {
            return Object(new JsonObject()).WithOne();
        }

        /// <summary>Schema with the target selector plus extra optional properties.</summary>
        public static JsonObject WithTarget(params (string name, JsonObject property)[] extra)
        {
            var schema = Object(new JsonObject());
            return schema.WithTarget(extra);
        }

        /// <summary>
        /// Adds the standard shape selector and extra optional properties to an existing
        /// object schema (e.g. one built with <see cref="Required"/> that has required fields).
        /// </summary>
        public static JsonObject WithTarget(this JsonObject schema, params (string name, JsonObject property)[] extra)
        {
            var properties = schema["properties"] as JsonObject;
            if (properties == null)
            {
                properties = new JsonObject();
                schema["properties"] = properties;
            }

            var selector = Selector();
            foreach (var key in SelectorKeys)
                properties[key] = selector[key];

            foreach (var (name, property) in extra) properties[name] = property;
            return schema;
        }
    }
}
