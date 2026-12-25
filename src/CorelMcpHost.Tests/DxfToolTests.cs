using System.IO;
using System.Text;
using CorelMcp;
using CorelMcp.Host;
using CorelMcp.Json;
using CorelMcp.Tools;
using Xunit;

namespace CorelMcpHost.Tests
{
    /// <summary>The check as a tool of its own, for any file.</summary>
    [Collection("corel thread")] // which call runs now is one for the whole process
    public sealed class DxfToolTests : DxfTests
    {
        [Fact]
        public void The_tool_says_the_same_of_any_file()
        {
            Write(Rectangle(0, 0, 50, 30, "CUT") + Circle(25, 15, 2, "Holes") + Line(0, 0, 9, 9, "MARK"));
            var said = Call(new JsonObject { ["path"] = _path, ["thickness"] = 5, ["cutLayers"] = " cut , holes" });
            Assert.StartsWith("1 hole narrower than the 5 mm plate, from 4 mm: at (25, 15)", Only(said, "tooThin"));
            Assert.Equal(1, Number(said["notCut"]));

            said = Call(new JsonObject
            {
                ["path"] = _path, ["cutLayers"] = "CUT,HOLES", ["size"] = "30 × 50.5 mm", ["pieces"] = 1, ["holes"] = 2
            });
            Assert.Equal(new[] { "it measures 50 x 30 mm, not 30 x 50.5", "1 hole, not 2" }, Texts(said, "problems"));
        }

        [Fact]
        public void What_it_is_asked_wrongly_is_said_plainly()
        {
            Assert.Contains("There is no file at",
                Assert.Throws<ToolArgumentException>(() => Call(new JsonObject { ["path"] = _path })).Message);
            File.WriteAllText(_path, "%PDF-1.7\n1 0 obj\n");
            Assert.Contains("can't be read as a DXF: \"%PDF-1.7\" is no DXF group code.",
                Assert.Throws<ToolArgumentException>(() => Call(new JsonObject { ["path"] = _path })).Message);
            foreach (var (name, value) in new (string, JsonValue)[]
                         { ("thickness", -1), ("thickness", 1000.5), ("size", "600"), ("size", "60,5x20"), ("pieces", -1), ("holes", "two") })
                Assert.Contains("'" + name + "' must be",
                    Assert.Throws<ToolArgumentException>(() => Call(new JsonObject { ["path"] = _path, [name] = value })).Message);
        }

        private static JsonObject Call(JsonObject args)
        {
            var registry = ToolCatalog.Build();
            DxfExport.Follow(registry);
            Assert.True(registry.TryGet("check_dxf", out var tool));
            return (JsonObject)tool.Handler(args);
        }
    }
}
