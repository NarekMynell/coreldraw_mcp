using System;
using System.Collections.Generic;
using System.Diagnostics;
using CorelMcp.Json;

namespace CorelMcp.Tools
{
    /// <summary>One planned call inside a batch: a tool and the arguments it receives.</summary>
    public sealed class BatchOperation
    {
        public string Tool;
        public JsonObject Arguments;
        public ToolDescriptor Descriptor;

        /// <summary>
        /// Optional group name: shapes created by this operation are collected and grouped under
        /// this name after the whole batch has run.
        /// </summary>
        public string GroupAs;
    }

    /// <summary>A validated batch request, before anything touches CorelDRAW.</summary>
    public sealed class BatchRequest
    {
        public readonly List<BatchOperation> Operations = new List<BatchOperation>();
        public readonly List<string> Warnings = new List<string>();
        public bool ContinueOnError;
        public bool UndoGroup = true;
        public bool Optimize = true;
    }

    /// <summary>
    /// Validates and runs a batch of tool calls. Deliberately knows nothing about COM or the UI
    /// thread: <see cref="BatchTools"/> supplies the marshalling, the undo group and
    /// Application.Optimization, so this part is unit-testable with fake tools.
    /// </summary>
    public static class BatchExecutor
    {
        /// <summary>Upper bound on one batch. More than this is a runaway client, not a drawing.</summary>
        public const int MaxOperations = 200;

        /// <summary>Largest per-operation result kept verbatim.</summary>
        public const int MaxOperationResultChars = 4096;

        /// <summary>Total budget for successful operation results in one batch.</summary>
        public const int MaxTotalResultChars = 256 * 1024;

        /// <summary>Longest accepted group name in "groupAs".</summary>
        public const int MaxGroupNameLength = 120;

        private const int PreviewChars = 512;

        /// <summary>
        /// Tools that can show a modal dialog or change the active document. They are allowed, but
        /// the caller is warned: they consume the shared timeout and can invalidate the undo target.
        /// </summary>
        private static readonly HashSet<string> SlowOrDocumentChanging = new HashSet<string>(StringComparer.Ordinal)
        {
            "create_document", "open_document", "close_document", "save_document", "save_document_as",
            "export", "export_pdf", "export_png", "export_svg", "export_dxf", "import_image", "import_svg"
        };

        /// <summary>
        /// Parse and validate <c>operations</c> plus the batch options. Throws
        /// <see cref="ToolArgumentException"/> before any edit when the batch is malformed, so a
        /// bad request never half-runs.
        /// </summary>
        public static BatchRequest Parse(JsonObject args, ToolRegistry registry)
        {
            if (registry == null) throw new ArgumentNullException("registry");

            JsonArray operations;
            var token = args?["operations"];
            if (token == null || token.Type == JsonType.Null)
                throw new ToolArgumentException("'operations' is required: an array of { tool, arguments } objects.");

            operations = token as JsonArray;
            if (operations == null)
                throw new ToolArgumentException("'operations' must be an array of { tool, arguments } objects.");
            if (operations.Count == 0)
                throw new ToolArgumentException("'operations' must contain at least one operation.");
            if (operations.Count > MaxOperations)
                throw new ToolArgumentException(
                    "'operations' has " + operations.Count + " entries; the maximum is " + MaxOperations + ".");

            var request = new BatchRequest
            {
                ContinueOnError = ToolArgs.Bool(args, "continueOnError", false),
                UndoGroup = ToolArgs.Bool(args, "undoGroup", true),
                Optimize = ToolArgs.Bool(args, "optimize", true)
            };

            var position = 0;
            foreach (var element in operations)
            {
                position++;

                var item = element as JsonObject;
                if (item == null)
                    throw new ToolArgumentException(
                        "Operation " + position + " must be an object with 'tool' and optional 'arguments'.");

                var name = ToolArgs.String(item, "tool", null);
                if (string.IsNullOrEmpty(name))
                    throw new ToolArgumentException("Operation " + position + " has no 'tool'.");
                if (string.Equals(name, "batch", StringComparison.Ordinal))
                    throw new ToolArgumentException(
                        "Operation " + position + ": 'batch' cannot be nested.");
                if (string.Equals(name, "preview", StringComparison.Ordinal))
                    throw new ToolArgumentException(
                        "Operation " + position + ": 'preview' returns an image and cannot run " +
                        "inside 'batch'; call it after the batch.");

                ToolDescriptor descriptor;
                if (!registry.TryGet(name, out descriptor))
                    throw new ToolArgumentException("Operation " + position + ": unknown tool '" + name + "'.");
                if (registry.IsDisabled(name))
                    throw new ToolArgumentException(
                        "Operation " + position + ": tool '" + name +
                        "' is disabled in the CorelDRAW MCP tool list.");
                if (descriptor.NotInBatch != null)
                    throw new ToolArgumentException(
                        "Operation " + position + ": '" + name + "' cannot run inside 'batch': " +
                        descriptor.NotInBatch + ".");

                var argumentsToken = item["arguments"];
                JsonObject arguments;
                if (argumentsToken == null || argumentsToken.Type == JsonType.Null)
                {
                    arguments = new JsonObject();
                }
                else
                {
                    arguments = argumentsToken as JsonObject;
                    if (arguments == null)
                        throw new ToolArgumentException(
                            "Operation " + position + ": 'arguments' must be an object.");
                }
                try { descriptor.Check(arguments); }
                catch (ToolArgumentException ex)
                {
                    throw new ToolArgumentException("Operation " + position + ": " + ex.Message);
                }

                var groupToken = item["groupAs"];
                if (groupToken != null && groupToken.Type != JsonType.Null &&
                    groupToken.Type != JsonType.String)
                    throw new ToolArgumentException(
                        "Operation " + position + ": 'groupAs' must be a string.");

                var groupAs = ToolArgs.String(item, "groupAs", null);
                if (groupAs != null)
                {
                    groupAs = groupAs.Trim();
                    if (groupAs.Length == 0)
                        throw new ToolArgumentException(
                            "Operation " + position + ": 'groupAs' must not be empty.");
                    if (groupAs.Length > MaxGroupNameLength)
                        throw new ToolArgumentException(
                            "Operation " + position + ": 'groupAs' is longer than " +
                            MaxGroupNameLength + " characters.");
                }

                request.Operations.Add(new BatchOperation
                {
                    Tool = name,
                    Arguments = arguments,
                    Descriptor = descriptor,
                    GroupAs = groupAs
                });

                if (SlowOrDocumentChanging.Contains(name))
                    request.Warnings.Add(
                        "Operation " + position + " (" + name + ") may show a modal dialog or change " +
                        "the active document; it shares the batch timeout.");
            }

            return request;
        }

        /// <summary>
        /// Run the parsed operations in order. <paramref name="invoke"/> receives each operation and
        /// returns its result; <paramref name="deadlineMs"/> is an elapsed-time budget (0 = none).
        /// All operations appear in the result, in input order.
        /// </summary>
        public static JsonObject Run(BatchRequest request, Func<BatchOperation, JsonValue> invoke, long deadlineMs)
        {
            if (request == null) throw new ArgumentNullException("request");
            if (invoke == null) throw new ArgumentNullException("invoke");

            var watch = Stopwatch.StartNew();
            var results = new JsonArray();
            int succeeded = 0, failed = 0, skipped = 0;
            int totalChars = 0;
            bool aborted = false;
            bool timedOut = false;
            var abortReason = "not run: an earlier operation failed (continueOnError=false)";

            for (var i = 0; i < request.Operations.Count; i++)
            {
                var operation = request.Operations[i];
                var position = i + 1;

                if (aborted)
                {
                    results.Add(Skipped(position, operation.Tool, abortReason));
                    skipped++;
                    continue;
                }

                if (deadlineMs > 0 && watch.ElapsedMilliseconds > deadlineMs)
                {
                    aborted = true;
                    timedOut = true;
                    abortReason = "not run: batch time budget exceeded";
                    results.Add(Skipped(position, operation.Tool, abortReason));
                    skipped++;
                    continue;
                }

                var opWatch = Stopwatch.StartNew();
                try
                {
                    var result = invoke(operation);
                    opWatch.Stop();

                    var entry = new JsonObject
                    {
                        ["index"] = position,
                        ["tool"] = operation.Tool,
                        ["ok"] = true,
                        ["elapsedMs"] = opWatch.ElapsedMilliseconds
                    };
                    entry["result"] = BoundResult(result, ref totalChars);
                    results.Add(entry);
                    succeeded++;
                }
                catch (ToolArgumentException ex)
                {
                    opWatch.Stop();
                    failed++;
                    results.Add(Failed(position, operation.Tool, ex.Message, "ToolArgumentException", opWatch.ElapsedMilliseconds));
                    if (!request.ContinueOnError) aborted = true;
                }
                catch (Exception ex)
                {
                    opWatch.Stop();
                    failed++;
                    results.Add(Failed(position, operation.Tool, ex.Message, ex.GetType().Name, opWatch.ElapsedMilliseconds));
                    if (!request.ContinueOnError) aborted = true;
                }
            }

            var payload = new JsonObject
            {
                ["ok"] = failed == 0 && !timedOut,
                ["total"] = request.Operations.Count,
                ["succeeded"] = succeeded,
                ["failed"] = failed,
                ["skipped"] = skipped,
                ["aborted"] = aborted,
                ["timedOut"] = timedOut,
                ["continueOnError"] = request.ContinueOnError,
                ["undoGroup"] = request.UndoGroup,
                ["optimized"] = request.Optimize,
                ["elapsedMs"] = watch.ElapsedMilliseconds,
                ["operations"] = results
            };

            if (request.Warnings.Count > 0)
            {
                var warnings = new JsonArray();
                foreach (var warning in request.Warnings) warnings.Add(warning);
                payload["warnings"] = warnings;
            }

            return payload;
        }

        private static JsonObject Skipped(int position, string tool, string reason)
        {
            return new JsonObject
            {
                ["index"] = position,
                ["tool"] = tool,
                ["ok"] = false,
                ["skipped"] = true,
                ["reason"] = reason
            };
        }

        private static JsonObject Failed(int position, string tool, string error, string type, long elapsedMs)
        {
            return new JsonObject
            {
                ["index"] = position,
                ["tool"] = tool,
                ["ok"] = false,
                ["elapsedMs"] = elapsedMs,
                ["error"] = error ?? string.Empty,
                ["type"] = type ?? "Exception"
            };
        }

        /// <summary>
        /// Keep one operation's result when it is small and the batch budget has room; otherwise
        /// replace it with a marker. Errors and skipped entries are never bounded.
        /// </summary>
        private static JsonValue BoundResult(JsonValue result, ref int totalChars)
        {
            if (result == null) return JsonValue.Null;

            var text = result.ToString(JsonFormatting.Compact);
            if (text.Length > MaxOperationResultChars)
            {
                return new JsonObject
                {
                    ["truncated"] = true,
                    ["chars"] = text.Length,
                    ["preview"] = text.Substring(0, PreviewChars)
                };
            }

            if (totalChars + text.Length > MaxTotalResultChars)
            {
                return new JsonObject
                {
                    ["truncated"] = true,
                    ["chars"] = text.Length,
                    ["reason"] = "batch result budget exceeded"
                };
            }

            totalChars += text.Length;
            return result;
        }

        /// <summary>True when the batch contains an operation that can change the active document.</summary>
        public static bool ChangesDocument(BatchRequest request)
        {
            foreach (var operation in request.Operations)
            {
                if (operation.Tool == "create_document" || operation.Tool == "open_document" ||
                    operation.Tool == "close_document" || operation.Tool == "save_document" ||
                    operation.Tool == "save_document_as")
                    return true;
            }
            return false;
        }
    }
}
