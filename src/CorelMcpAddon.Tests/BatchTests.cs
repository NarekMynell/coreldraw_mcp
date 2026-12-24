using System;
using System.Threading;
using CorelMcp.Json;
using CorelMcp.Tools;
using Xunit;

namespace CorelMcpAddon.Tests
{
    /// <summary>
    /// The batch meta-tool's validation and execution semantics. The handlers are fakes, so the
    /// tests run without CorelDRAW; the COM wrapper (undo group, Optimization) is checked by hand.
    /// </summary>
    public class BatchTests
    {
        private static ToolRegistry Registry()
        {
            var registry = new ToolRegistry();
            registry.Define("echo", "Echoes the value.", Schema.Object(new JsonObject
                {
                    ["value"] = Schema.Str("Value to echo.")
                }),
                args => new JsonObject { ["echoed"] = args?["value"]?.AsString() });
            registry.Define("boom", "Fails with a tool-argument error.", Schema.Object(new JsonObject()),
                args => { throw new ToolArgumentException("boom"); });
            registry.Define("explode", "Fails with a generic exception.", Schema.Object(new JsonObject()),
                args => { throw new InvalidOperationException("explode"); });
            registry.Define("slow", "Sleeps briefly.", Schema.Object(new JsonObject()),
                args => { Thread.Sleep(30); return new JsonObject { ["slept"] = true }; });
            registry.Define("big", "Returns a large result.", Schema.Object(new JsonObject()),
                args => new JsonObject { ["text"] = new string('x', 10000) });
            return registry;
        }

        private static JsonObject Batch(params JsonValue[] operations)
        {
            return new JsonObject { ["operations"] = new JsonArray(operations) };
        }

        private static JsonObject Op(string tool)
        {
            return new JsonObject { ["tool"] = tool };
        }

        private static JsonObject Op(string tool, JsonObject arguments)
        {
            return new JsonObject { ["tool"] = tool, ["arguments"] = arguments };
        }

        private static JsonObject Run(ToolRegistry registry, JsonObject args, long deadlineMs = 0)
        {
            var request = BatchExecutor.Parse(args, registry);
            return BatchExecutor.Run(request, op => op.Descriptor.Handler(op.Arguments), deadlineMs);
        }

        [Fact]
        public void Parse_MissingOperations_Throws()
        {
            Assert.Throws<ToolArgumentException>(() => BatchExecutor.Parse(new JsonObject(), Registry()));
        }

        [Fact]
        public void Parse_EmptyOperations_Throws()
        {
            Assert.Throws<ToolArgumentException>(() => BatchExecutor.Parse(Batch(), Registry()));
        }

        [Fact]
        public void Parse_UnknownTool_Throws()
        {
            Assert.Throws<ToolArgumentException>(() =>
                BatchExecutor.Parse(Batch(Op("nope")), Registry()));
        }

        [Fact]
        public void Parse_UnknownArgument_ThrowsBeforeAnythingRuns()
        {
            var refused = Assert.Throws<ToolArgumentException>(() => BatchExecutor.Parse(
                Batch(Op("echo"), Op("echo", new JsonObject { ["valeu"] = "x" })), Registry()));
            Assert.Equal("Operation 2: 'echo' has no argument 'valeu'; it takes value. Nothing was done.", refused.Message);
        }

        [Fact]
        public void Parse_ArgumentGivenAsNull_IsNotGiven()
        {
            var parsed = BatchExecutor.Parse(Batch(Op("echo", new JsonObject { ["value"] = JsonValue.Null })), Registry());
            Assert.Empty(parsed.Operations[0].Arguments.Keys);
        }

        [Fact]
        public void Parse_NestedBatch_Throws()
        {
            var error = Assert.Throws<ToolArgumentException>(() =>
                BatchExecutor.Parse(Batch(Op("batch")), Registry()));
            Assert.Contains("nested", error.Message);
        }

        [Fact]
        public void Parse_PreviewIsRejected()
        {
            var error = Assert.Throws<ToolArgumentException>(() =>
                BatchExecutor.Parse(Batch(Op("preview")), Registry()));
            Assert.Contains("batch", error.Message);
        }

        [Fact]
        public void Parse_DisabledTool_Throws()
        {
            var registry = Registry();
            registry.SetDisabledCheck(name => name == "echo");

            Assert.Throws<ToolArgumentException>(() =>
                BatchExecutor.Parse(Batch(Op("echo")), registry));
        }

        [Fact]
        public void Parse_NonObjectArguments_Throws()
        {
            var operation = new JsonObject { ["tool"] = "echo", ["arguments"] = "nope" };

            Assert.Throws<ToolArgumentException>(() =>
                BatchExecutor.Parse(Batch(operation), Registry()));
        }

        [Fact]
        public void Parse_ReadsGroupAs()
        {
            var operation = Op("echo");
            operation["groupAs"] = "Title";

            var request = BatchExecutor.Parse(Batch(operation), Registry());

            Assert.Equal("Title", request.Operations[0].GroupAs);
        }

        [Fact]
        public void Parse_EmptyGroupAs_Throws()
        {
            var operation = Op("echo");
            operation["groupAs"] = "   ";

            Assert.Throws<ToolArgumentException>(() =>
                BatchExecutor.Parse(Batch(operation), Registry()));
        }

        [Fact]
        public void Parse_NonStringGroupAs_Throws()
        {
            var operation = Op("echo");
            operation["groupAs"] = 5;

            Assert.Throws<ToolArgumentException>(() =>
                BatchExecutor.Parse(Batch(operation), Registry()));
        }

        [Fact]
        public void Parse_ReadsOptions()
        {
            var args = Batch(Op("echo"));
            args["continueOnError"] = true;
            args["undoGroup"] = false;
            args["optimize"] = false;

            var request = BatchExecutor.Parse(args, Registry());

            Assert.True(request.ContinueOnError);
            Assert.False(request.UndoGroup);
            Assert.False(request.Optimize);
        }

        [Fact]
        public void Run_KeepsInputOrderAndCounts()
        {
            var result = Run(Registry(), Batch(
                Op("echo", new JsonObject { ["value"] = "one" }),
                Op("echo", new JsonObject { ["value"] = "two" })));

            Assert.True(result["ok"].Value<bool>());
            Assert.Equal(2, result["succeeded"].Value<int>());
            Assert.Equal(0, result["failed"].Value<int>());

            var operations = (JsonArray)result["operations"];
            Assert.Equal(2, operations.Count);
            Assert.Equal(1, operations[0]["index"].Value<int>());
            Assert.Equal("echo", operations[0]["tool"].Value<string>());
            Assert.Equal("one", operations[0]["result"]["echoed"].Value<string>());
            Assert.Equal(2, operations[1]["index"].Value<int>());
            Assert.Equal("two", operations[1]["result"]["echoed"].Value<string>());
        }

        [Fact]
        public void Run_StopsOnErrorAndMarksTheRestSkipped()
        {
            var result = Run(Registry(), Batch(Op("echo"), Op("boom"), Op("echo")));

            Assert.False(result["ok"].Value<bool>());
            Assert.True(result["aborted"].Value<bool>());
            Assert.Equal(1, result["succeeded"].Value<int>());
            Assert.Equal(1, result["failed"].Value<int>());
            Assert.Equal(1, result["skipped"].Value<int>());

            var operations = (JsonArray)result["operations"];
            Assert.Equal("ToolArgumentException", operations[1]["type"].Value<string>());
            Assert.True(operations[2]["skipped"].Value<bool>());
        }

        [Fact]
        public void Run_ContinueOnErrorRunsEverything()
        {
            var args = Batch(Op("echo"), Op("boom"), Op("echo"));
            args["continueOnError"] = true;

            var result = Run(Registry(), args);

            Assert.Equal(2, result["succeeded"].Value<int>());
            Assert.Equal(1, result["failed"].Value<int>());
            Assert.Equal(0, result["skipped"].Value<int>());
            Assert.False(result["aborted"].Value<bool>());
        }

        [Fact]
        public void Run_ReportsTheExceptionType()
        {
            var result = Run(Registry(), Batch(Op("explode")));

            var operations = (JsonArray)result["operations"];
            Assert.Equal("InvalidOperationException", operations[0]["type"].Value<string>());
            Assert.Equal("explode", operations[0]["error"].Value<string>());
        }

        [Fact]
        public void Run_TruncatesAnOversizedResult()
        {
            var result = Run(Registry(), Batch(Op("big")));

            var operations = (JsonArray)result["operations"];
            var kept = operations[0]["result"];
            Assert.True(kept["truncated"].Value<bool>());
            Assert.True(kept["chars"].Value<int>() > BatchExecutor.MaxOperationResultChars);
            Assert.NotNull(kept["preview"]);
        }

        [Fact]
        public void Run_TimeBudgetMarksRemainingOperationsSkipped()
        {
            var result = Run(Registry(), Batch(Op("slow"), Op("echo")), deadlineMs: 1);

            Assert.True(result["timedOut"].Value<bool>());
            Assert.Equal(1, result["succeeded"].Value<int>());
            Assert.Equal(1, result["skipped"].Value<int>());

            var operations = (JsonArray)result["operations"];
            Assert.True(operations[1]["skipped"].Value<bool>());
        }
    }
}
