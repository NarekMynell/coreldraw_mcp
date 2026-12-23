using CorelMcp;
using CorelMcp.Host;
using CorelMcp.Json;
using CorelMcp.Tools;
using Xunit;

namespace CorelMcpHost.Tests
{
    /// <summary>A step taken back, from outside any step that is still open.</summary>
    [Collection("corel thread")]
    public sealed class UndoTests
    {
        private readonly FakeCorel _fake = new FakeCorel();
        private readonly ToolRegistry _registry;

        public UndoTests(CorelThread thread)
        {
            thread.Use(_fake);
            HostContext.Settings = new HostSettings();
            _registry = ToolCatalog.Build();
        }

        [Theory]
        [InlineData(null, "doc.Undo(1)")]
        [InlineData(3, "doc.Undo(3)")]
        public void CorelDRAW_is_told_how_many_steps(int? steps, string call)
        {
            Assert.True(_registry.TryGet("undo", out var tool));
            var arguments = new JsonObject();
            if (steps != null) arguments["steps"] = steps.Value;

            var answer = tool.Handler(arguments);

            Assert.Contains(call, _fake.Calls);
            Assert.Equal(0, answer["shapesOnPage"].Value<int>());
            Assert.DoesNotContain(_fake.Calls, one => one.Contains("CommandGroup"));
        }

        [Fact]
        public void Not_in_a_batch_which_is_a_step_still_open()
        {
            var asked = new JsonObject { ["operations"] = new JsonArray { new JsonObject { ["tool"] = "undo" } } };

            var refused = Assert.Throws<ToolArgumentException>(() => BatchExecutor.Parse(asked, _registry));

            Assert.Contains("'undo' cannot run inside 'batch'", refused.Message);
        }
    }
}
