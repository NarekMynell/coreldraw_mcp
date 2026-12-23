using System;
using CorelMcp;
using CorelMcp.Config;
using CorelMcp.Host;
using CorelMcp.Json;
using CorelMcp.Tools;
using Xunit;

namespace CorelMcpHost.Tests
{
    /// <summary>A document is saved into a file of its own, or the call says which tool gives it one.</summary>
    [Collection("corel thread")]
    public sealed class SavingTests : IDisposable
    {
        private readonly FakeCorel _fake = new FakeCorel(open: false);

        public SavingTests(CorelThread thread)
        {
            thread.Use(_fake);
            HostContext.Settings = new HostSettings();
            AddonConfig.Current = new AddonConfig { ReadOnlyRoots = new[] { @"C:\work\sent\" } };
        }

        public void Dispose()
        {
            AddonConfig.Current = null;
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

        [Theory]
        [InlineData("save_document")]
        [InlineData("close_document")]
        public void One_of_a_read_only_folder_is_never_written_over(string tool)
        {
            _fake.Open.Add(_fake.Document("logo", @"C:\work\Sent\2026", "logo.cdr"));

            var refused = Assert.Throws<InvalidOperationException>(
                () => Call(tool, new JsonObject { ["save"] = true }));

            Assert.Contains("save_document_as", refused.Message);
            Assert.DoesNotContain("logo.Save()", _fake.Calls);
            Assert.DoesNotContain("logo.Close()", _fake.Calls);
        }

        [Theory]
        [InlineData("save_document_as", "cdr")]
        [InlineData("export", "eps")]
        [InlineData("export_pdf", "pdf")]
        [InlineData("export_png", "png")]
        [InlineData("export_svg", "svg")]
        [InlineData("export_dxf", "dxf")]
        public void Nothing_is_written_into_a_read_only_folder_and_all_is_read_from_it(string tool, string format)
        {
            _fake.Open.Add(_fake.Document("doc", @"C:\work", "sign.cdr"));
            foreach (var path in new[] { @"C:\work\sent\logo.", @"c:\WORK\new\..\sent\deep\logo.", @"C:/work/sent/logo." })
            {
                var refused = Assert.Throws<ToolArgumentException>(
                    () => Call(tool, new JsonObject { ["path"] = path + format, ["format"] = format, ["dpi"] = 100 }));
                Assert.Contains("stay as they are", refused.Message);
            }
            Assert.Equal(@"C:\work\sent\logo.cdr", PathPolicy.EnsureAllowed(@"C:\work\sent\logo.cdr", "path"));
            Assert.Equal(@"C:\work\sentinel\logo.cdr", PathPolicy.EnsureWritable(@"C:\work\sentinel\logo.cdr", "path"));
        }

        private static JsonValue Call(string name, JsonObject arguments)
        {
            var registry = ToolCatalog.Build();
            DxfExport.Follow(registry);
            Assert.True(registry.TryGet(name, out var tool));
            return tool.Handler(arguments);
        }
    }
}
