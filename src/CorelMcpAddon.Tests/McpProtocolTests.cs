using System;
using CorelMcp.Json;
using Xunit;
using CorelMcp.Mcp;
using CorelMcp.Tools;

namespace CorelMcpAddon.Tests
{
    [Collection("PreviewCache")]
    public class McpProtocolTests
    {
        private static McpProtocol BuildProtocol()
        {
            var registry = new ToolRegistry();
            registry.Define("echo",
                "Echoes the provided value.",
                Schema.Required(("value", Schema.Str("Value to echo."))),
                args => new JsonObject { ["echoed"] = args["value"].AsString() });
            registry.Define("boom",
                "Always fails with a tool-argument error.",
                Schema.Object(new JsonObject()),
                args => { throw new ToolArgumentException("bad argument"); });
            return new McpProtocol(registry);
        }

        private static McpProtocol BuildImageProtocol()
        {
            var registry = new ToolRegistry();
            registry.Define("image",
                "Returns an inline image marker.",
                Schema.Object(new JsonObject()),
                args => new JsonObject
                {
                    ["path"] = "x.png",
                    [McpProtocol.ImageMarkerKey] = new JsonObject
                    {
                        ["data"] = "aGVsbG8=",
                        ["mimeType"] = "image/png"
                    }
                });
            registry.Define("image_broken",
                "Returns a malformed image marker.",
                Schema.Object(new JsonObject()),
                args => new JsonObject
                {
                    ["path"] = "x.png",
                    [McpProtocol.ImageMarkerKey] = new JsonObject
                    {
                        ["data"] = "",
                        ["mimeType"] = "image/png"
                    }
                });
            registry.Define("set_sample", "Pretends to edit.", Schema.Object(new JsonObject()),
                args => new JsonObject { ["ok"] = true });
            registry.Define("get_sample", "Pretends to read.", Schema.Object(new JsonObject()),
                args => new JsonObject { ["ok"] = true });
            return new McpProtocol(registry);
        }

        private static JsonRpcRequest Request(string json)
        {
            return JsonRpcRequest.FromJson(JsonValue.Parse(json));
        }

        [Fact]
        public void Initialize_EchoesClientProtocolVersionWhenSupported()
        {
            var protocol = BuildProtocol();
            var response = protocol.Handle(Request(
                "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"initialize\",\"params\":" +
                "{\"protocolVersion\":\"2024-11-05\",\"clientInfo\":{\"name\":\"test\"}}}"));

            Assert.Null(response.Error);
            Assert.Equal("2024-11-05", response.Result["protocolVersion"].Value<string>());
            Assert.Equal("coreldraw_mcp", response.Result["serverInfo"]["name"].Value<string>());
            Assert.NotNull(response.Result["capabilities"]["tools"]);
        }

        [Fact]
        public void Initialize_FallsBackToLatestVersionForUnknownClientVersion()
        {
            var protocol = BuildProtocol();
            var response = protocol.Handle(Request(
                "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"initialize\",\"params\":" +
                "{\"protocolVersion\":\"1999-01-01\"}}"));

            Assert.Equal(McpProtocol.LatestProtocolVersion, response.Result["protocolVersion"].Value<string>());
        }

        [Fact]
        public void ToolsList_ReturnsRegisteredToolsWithSchemas()
        {
            var protocol = BuildProtocol();
            var response = protocol.Handle(Request(
                "{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"tools/list\"}"));

            var tools = (JsonArray)response.Result["tools"];
            Assert.Equal(2, tools.Count);
            Assert.Equal("boom", tools[0]["name"].Value<string>());
            Assert.Equal("echo", tools[1]["name"].Value<string>());
            Assert.Equal("object", tools[1]["inputSchema"]["type"].Value<string>());
        }

        [Fact]
        public void ToolsCall_UnknownTool_ReturnsInvalidParamsError()
        {
            var protocol = BuildProtocol();
            var response = protocol.Handle(Request(
                "{\"jsonrpc\":\"2.0\",\"id\":3,\"method\":\"tools/call\",\"params\":{\"name\":\"nope\"}}"));

            Assert.NotNull(response.Error);
            Assert.Equal(JsonRpcErrors.InvalidParams, response.Error.Code);
        }

        [Fact]
        public void ToolsCall_Success_ReturnsTextContent()
        {
            var protocol = BuildProtocol();
            var response = protocol.Handle(Request(
                "{\"jsonrpc\":\"2.0\",\"id\":4,\"method\":\"tools/call\"," +
                "\"params\":{\"name\":\"echo\",\"arguments\":{\"value\":\"hi\"}}}"));

            Assert.Null(response.Error);
            Assert.Null(response.Result["isError"]);
            Assert.Equal("text", response.Result["content"][0]["type"].Value<string>());
            var payload = JsonObject.Parse(response.Result["content"][0]["text"].Value<string>());
            Assert.Equal("hi", payload["echoed"].Value<string>());
        }

        [Theory]
        [InlineData("{\"valeu\":1,\"loud\":true}", "'echo' has no argument 'valeu', 'loud'; it takes value. Nothing was done.")]
        [InlineData("{\"value\":\"x\",\"valeu\":null}", null)] // nothing was said by it
        public void ToolsCall_UnknownArgument_IsRefusedByName(string arguments, string refused)
        {
            var response = BuildProtocol().Handle(Request(
                "{\"jsonrpc\":\"2.0\",\"id\":5,\"method\":\"tools/call\",\"params\":{\"name\":\"echo\",\"arguments\":" + arguments + "}}"));
            Assert.Equal(refused != null, response.Result["isError"]?.Value<bool>() == true);
            if (refused != null)
                Assert.Equal(refused, JsonObject.Parse(response.Result["content"][0]["text"].Value<string>())["error"].Value<string>());
        }

        [Theory]
        [InlineData("{'index':0}", "'index' must be 1 or more, not 0.")]
        [InlineData("{'index':'-3'}", "'index' must be 1 or more, not -3.")]
        [InlineData("{'index':0.4}", "'index' must be 1 or more, not 0.4.")]
        [InlineData("{'name':''}", "'name' is empty: say which, or leave it out.")]
        [InlineData("{'name':' '}", "'name' is empty: say which, or leave it out.")]
        [InlineData("{'steps':[{'at':1},{'on':1,'at':2}]}", "'many' has no argument 'on' in 'steps' 2; it takes at, name.")]
        [InlineData("{'steps':[{'at':1,'name':''}]}", "'name' in 'steps' 1 is empty: say which, or leave it out.")]
        [InlineData("{'name':['a','b']}", "'name' must be a text, not a list.")]
        [InlineData("{'index':{'at':1}}", "'index' must be a number, not an object.")]
        [InlineData("{'steps':{'at':1}}", "'steps' must be a list, not an object.")]
        [InlineData("{'free':[1]}", "'free' must be an object, not a list.")]
        [InlineData("{'loud':[true]}", "'loud' must be true or false, not a list.")]
        [InlineData("{'points':[[1,[2]]]}", "'points' 1 2 must be a number, not a list.")]
        [InlineData("{'points':[[1,2],{'x':1,'y':2,'cx':3}]}", "'many' has no argument 'cx' in 'points' 2; it takes x, y, c1x, c1y, c2x, c2y.")]
        [InlineData("{'index':1,'name':'a','steps':[{'at':0},{'name':null}],'points':[[1,2],{'x':1,'y':2}],'free':{'any':0}}", null)]
        [InlineData("{'index':'first','name':3,'steps':'all','points':[7]}", null)] // of another kind: the tool says what it takes
        public void What_a_tool_would_pass_over_is_refused(string arguments, string refused)
        {
            var tool = Many();
            var given = JsonObject.Parse(arguments.Replace('\'', '"'));
            if (refused == null) tool.Check(given);
            else Assert.Equal(refused + " Nothing was done.", Assert.Throws<ToolArgumentException>(() => tool.Check(given)).Message);
        }

        [Fact]
        public void What_is_given_as_null_is_not_given()
        {
            var given = JsonObject.Parse(
                "{\"index\":null,\"name\":\"a\",\"steps\":[{\"at\":1,\"name\":null}],\"points\":[{\"x\":1,\"y\":2,\"c1x\":null}],\"free\":{\"any\":null}}");
            Many().Check(given);
            Assert.Equal("{\"name\":\"a\",\"steps\":[{\"at\":1}],\"points\":[{\"x\":1,\"y\":2}],\"free\":{\"any\":null}}",
                given.ToString().Replace(" ", ""));
        }

        /// <summary>A tool that takes something of every kind.</summary>
        private static ToolDescriptor Many()
        {
            return new ToolDescriptor
            {
                Name = "many",
                InputSchema = Schema.Object(new JsonObject
                {
                    ["index"] = Schema.Index("Which."),
                    ["name"] = Schema.Name("Which."),
                    ["free"] = new JsonObject { ["type"] = "object" },
                    ["loud"] = Schema.Bool("How."),
                    ["points"] = Schema.PointArray("Where."),
                    ["steps"] = new JsonObject
                    {
                        ["type"] = "array",
                        ["items"] = Schema.Object(new JsonObject { ["at"] = Schema.Integer("When."), ["name"] = Schema.Name("Which.") })
                    }
                })
            };
        }

        [Fact]
        public void ToolsCall_ToolThrows_ReturnsErrorContent()
        {
            var protocol = BuildProtocol();
            var response = protocol.Handle(Request(
                "{\"jsonrpc\":\"2.0\",\"id\":5,\"method\":\"tools/call\",\"params\":{\"name\":\"boom\"}}"));

            Assert.Null(response.Error);
            Assert.True(response.Result["isError"].Value<bool>());
            var payload = JsonObject.Parse(response.Result["content"][0]["text"].Value<string>());
            Assert.Equal("bad argument", payload["error"].Value<string>());
        }

        [Fact]
        public void ToolsCall_ImageMarker_BecomesAnImageContentBlock()
        {
            var protocol = BuildImageProtocol();
            var response = protocol.Handle(Request(
                "{\"jsonrpc\":\"2.0\",\"id\":20,\"method\":\"tools/call\",\"params\":{\"name\":\"image\"}}"));

            Assert.Null(response.Error);
            Assert.Null(response.Result["isError"]);

            var content = (JsonArray)response.Result["content"];
            Assert.Equal(2, content.Count);
            Assert.Equal("text", content[0]["type"].Value<string>());
            Assert.Equal("image", content[1]["type"].Value<string>());
            Assert.Equal("aGVsbG8=", content[1]["data"].Value<string>());
            Assert.Equal("image/png", content[1]["mimeType"].Value<string>());

            var text = content[0]["text"].Value<string>();
            Assert.DoesNotContain(McpProtocol.ImageMarkerKey, text);
            Assert.DoesNotContain("aGVsbG8=", text);
            var payload = JsonObject.Parse(text);
            Assert.Equal("x.png", payload["path"].Value<string>());
        }

        [Fact]
        public void ToolsCall_MalformedImageMarker_SendsTextOnly()
        {
            var protocol = BuildImageProtocol();
            var response = protocol.Handle(Request(
                "{\"jsonrpc\":\"2.0\",\"id\":21,\"method\":\"tools/call\",\"params\":{\"name\":\"image_broken\"}}"));

            var content = (JsonArray)response.Result["content"];
            Assert.Equal(1, content.Count);
            Assert.DoesNotContain(McpProtocol.ImageMarkerKey, content[0]["text"].Value<string>());
        }

        [Fact]
        public void ToolsCall_MutatingToolBumpsThePreviewRevision()
        {
            var protocol = BuildImageProtocol();
            var before = PreviewCache.Revision;

            protocol.Handle(Request(
                "{\"jsonrpc\":\"2.0\",\"id\":22,\"method\":\"tools/call\",\"params\":{\"name\":\"set_sample\"}}"));

            Assert.True(PreviewCache.Revision > before);
        }

        [Fact]
        public void ToolsCall_ReadOnlyToolDoesNotBumpThePreviewRevision()
        {
            var protocol = BuildImageProtocol();
            var before = PreviewCache.Revision;

            protocol.Handle(Request(
                "{\"jsonrpc\":\"2.0\",\"id\":23,\"method\":\"tools/call\",\"params\":{\"name\":\"get_sample\"}}"));
            protocol.Handle(Request(
                "{\"jsonrpc\":\"2.0\",\"id\":24,\"method\":\"tools/call\",\"params\":{\"name\":\"get_sample\"}}"));

            Assert.Equal(before, PreviewCache.Revision);
        }

        [Fact]
        public void ToolsList_HidesDisabledToolsAndRejectsTheirCalls()
        {
            var protocol = BuildProtocol();
            protocol.SetDisabledTools(new[] { "boom" });

            var listed = protocol.Handle(Request(
                "{\"jsonrpc\":\"2.0\",\"id\":8,\"method\":\"tools/list\"}"));
            var tools = (JsonArray)listed.Result["tools"];
            Assert.Equal(1, tools.Count);
            Assert.Equal("echo", tools[0]["name"].Value<string>());

            var call = protocol.Handle(Request(
                "{\"jsonrpc\":\"2.0\",\"id\":9,\"method\":\"tools/call\",\"params\":{\"name\":\"boom\"}}"));
            Assert.NotNull(call.Error);
            Assert.Equal(JsonRpcErrors.InvalidParams, call.Error.Code);
        }

        [Fact]
        public void ToolsList_HidesNothingByDefault()
        {
            var protocol = BuildProtocol();
            var response = protocol.Handle(Request(
                "{\"jsonrpc\":\"2.0\",\"id\":10,\"method\":\"tools/list\"}"));

            Assert.Equal(2, ((JsonArray)response.Result["tools"]).Count);
        }

        [Fact]
        public void UnknownMethod_ReturnsMethodNotFound()
        {
            var protocol = BuildProtocol();
            var response = protocol.Handle(Request(
                "{\"jsonrpc\":\"2.0\",\"id\":6,\"method\":\"resources/list\"}"));

            Assert.Equal(JsonRpcErrors.MethodNotFound, response.Error.Code);
        }

        [Fact]
        public void Notification_ProducesNoResponse()
        {
            var protocol = BuildProtocol();
            var response = protocol.Handle(Request(
                "{\"jsonrpc\":\"2.0\",\"method\":\"notifications/initialized\"}"));

            Assert.Null(response);
        }

        [Fact]
        public void Ping_ReturnsEmptyResult()
        {
            var protocol = BuildProtocol();
            var response = protocol.Handle(Request("{\"jsonrpc\":\"2.0\",\"id\":7,\"method\":\"ping\"}"));

            Assert.Null(response.Error);
            Assert.NotNull(response.Result);
        }

        [Fact]
        public void SetDisabledTools_IsVisibleToTheRegistryHook()
        {
            var protocol = BuildProtocol();
            protocol.SetDisabledTools(new[] { "boom" });

            // batch reads this hook, so a disabled tool cannot be reached through it.
            Assert.True(protocol.Tools.IsDisabled("boom"));
            Assert.False(protocol.Tools.IsDisabled("echo"));
        }
    }
}
