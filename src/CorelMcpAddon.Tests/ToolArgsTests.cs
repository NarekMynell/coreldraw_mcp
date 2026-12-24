using CorelMcp.Json;
using CorelMcp.Tools;
using Xunit;

namespace CorelMcpAddon.Tests
{
    public class ToolArgsTests
    {
        private static readonly JsonObject Args = new JsonObject
        {
            ["count"] = "3", ["round"] = 2.6, ["on"] = "True", ["words"] = "two", ["list"] = new JsonArray(1), ["none"] = JsonValue.Null
        };

        [Fact]
        public void A_value_is_read_from_its_text_too()
        {
            Assert.Equal(3, ToolArgs.Int(Args, "count", 0));
            Assert.Equal(3, ToolArgs.Int(Args, "round", 0));
            Assert.Equal(3.0, ToolArgs.Number(Args, "count"));
            Assert.True(ToolArgs.Bool(Args, "on", false));
        }

        [Fact]
        public void What_is_not_said_is_as_usual()
        {
            foreach (var name in new[] { "none", "missing" })
            {
                Assert.Equal(7, ToolArgs.Int(Args, name, 7));
                Assert.Equal(7.5, ToolArgs.Number(Args, name, 7.5));
                Assert.True(ToolArgs.Bool(Args, name, true));
            }
        }

        [Theory]
        [InlineData("words")]
        [InlineData("list")]
        public void What_can_not_be_read_is_refused_by_name(string name)
        {
            Assert.Equal("Argument '" + name + "' must be a number.",
                Assert.Throws<ToolArgumentException>(() => ToolArgs.Int(Args, name, 0)).Message);
            Assert.Equal("Argument '" + name + "' must be true or false.",
                Assert.Throws<ToolArgumentException>(() => ToolArgs.Bool(Args, name, false)).Message);
        }
    }
}
