using System;
using CorelMcp;
using CorelMcp.Host;
using CorelMcp.Json;
using Xunit;

namespace CorelMcpHost.Tests
{
    /// <summary>A document is saved into a file of its own, or the call says which tool gives it one.</summary>
    [Collection("corel thread")]
    public sealed class SavingTests
    {
        private readonly FakeCorel _fake = new FakeCorel(open: false);

        public SavingTests(CorelThread thread)
        {
            thread.Use(_fake);
            HostContext.Settings = new HostSettings();
        }

        [Fact]
        public void One_with_its_file_is_saved_there()
        {
            _fake.Open.Add(_fake.Document("sign", @"C:\work", "sign.cdr"));

            Assert.True(Call("save_document", new JsonObject())["saved"].Value<bool>());

            Assert.Contains("sign.Save()", _fake.Calls);
        }

        [Theory]
        [InlineData("", "Untitled-1", "save_document")]
        [InlineData("", "Untitled-1", "close_document")]
        [InlineData(@"C:\work", "client.dxf", "save_document")]
        public void One_without_opens_no_window_and_overwrites_nothing(string folder, string name, string tool)
        {
            _fake.Open.Add(_fake.Document("doc", folder, name));

            var refused = Assert.Throws<InvalidOperationException>(
                () => Call(tool, new JsonObject { ["save"] = true }));

            Assert.Contains("save_document_as", refused.Message);
            Assert.DoesNotContain("doc.Save()", _fake.Calls);
            Assert.DoesNotContain("doc.Close()", _fake.Calls);
        }

        private static JsonValue Call(string name, JsonObject arguments)
        {
            Assert.True(ToolCatalog.Build().TryGet(name, out var tool));
            return tool.Handler(arguments);
        }
    }
}
