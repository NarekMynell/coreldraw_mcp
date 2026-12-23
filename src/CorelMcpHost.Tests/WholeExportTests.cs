using System;
using System.IO;
using System.Linq;
using CorelMcp;
using CorelMcp.Host;
using CorelMcp.Json;
using CorelMcp.Tools;
using Xunit;

namespace CorelMcpHost.Tests
{
    /// <summary>An export is whole or isn't there, and an older file stays until a whole one takes its place.</summary>
    [Collection("corel thread")]
    public sealed class WholeExportTests : IDisposable
    {
        private readonly FakeCorel _fake = new FakeCorel(open: false);
        private readonly string _folder = Directory.CreateDirectory(
            Path.Combine(Path.GetTempPath(), "CorelMcpTests-" + Guid.NewGuid().ToString("N"))).FullName;
        private readonly ToolRegistry _registry;

        public WholeExportTests(CorelThread thread)
        {
            thread.Use(_fake);
            HostContext.Settings = new HostSettings();
            WholeExport.Patience = TimeSpan.FromMilliseconds(200);
            _registry = ToolCatalog.Build();
            DxfExport.Follow(_registry);
            WholeExport.Follow(_registry);
        }

        public void Dispose()
        {
            WholeExport.Patience = TimeSpan.FromSeconds(3);
            Directory.Delete(_folder, true);
        }

        [Fact]
        public void A_whole_one_takes_the_older_ones_place()
        {
            var path = Yesterdays("sign.svg");
            var hidden = false;
            Answer("Export", written =>
            {
                hidden = new DirectoryInfo(Path.GetDirectoryName(written)).Attributes.HasFlag(FileAttributes.Hidden);
                Assert.Equal("yesterday's", File.ReadAllText(path)); // still there while the new one is made
                File.WriteAllText(written, "today's");
            });

            var said = Export("export_svg", path);

            Assert.True(hidden);
            Assert.Equal("today's", File.ReadAllText(path));
            Assert.Equal(path, said["path"].AsString());
            Assert.Equal(7, said["bytes"].Value<int>());
            Alone("sign.svg");
        }

        [Fact]
        public void Half_a_one_leaves_the_older_as_it_was()
        {
            var path = Yesterdays("sign.dxf");
            Answer("Export", written =>
            {
                File.WriteAllText(written, "0\nSECT");
                throw new IOException("the disk is full, at " + written);
            });

            var failed = Assert.ThrowsAny<Exception>(() => Export("export_dxf", path));

            Assert.Contains("the disk is full, at " + path, failed.Message);
            Assert.Equal("yesterday's", File.ReadAllText(path));
            Alone("sign.dxf");
        }

        [Fact]
        public void What_comes_beside_it_goes_with_it()
        {
            var path = Path.Combine(_folder, "cutting", "sign.svg"); // a folder that isn't there yet
            Answer("Export", written =>
            {
                File.WriteAllText(written, "<image href='sign_Images/sign_1.png'>");
                var pictures = Path.Combine(Path.GetDirectoryName(written), Path.GetFileNameWithoutExtension(written) + "_Images");
                File.WriteAllText(Path.Combine(Directory.CreateDirectory(pictures).FullName, "sign_1.png"), "a picture");
            });

            Export("export_svg", path);
            Export("export_svg", path); // and over itself

            Assert.True(File.Exists(path));
            Assert.Equal("a picture", File.ReadAllText(Path.Combine(_folder, "cutting", "sign_Images", "sign_1.png")));
            Assert.Equal(2, Directory.GetFileSystemEntries(Path.Combine(_folder, "cutting")).Length);
        }

        [Fact]
        public void One_open_in_another_program_is_left_and_told_of()
        {
            var path = Yesterdays("sign.svg");
            Answer("Export", written => File.WriteAllText(written, "today's"));

            using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                var failed = Assert.Throws<IOException>(() => Export("export_svg", path));
                Assert.Contains("'" + path + "' could not be written", failed.Message);
                Assert.Contains("open in another program", failed.Message);
            }
            Assert.Equal("yesterday's", File.ReadAllText(path));
            Alone("sign.svg");
        }

        [Fact]
        public void A_folder_is_no_file()
        {
            var refused = Assert.Throws<ToolArgumentException>(() => Export("export_svg", _folder));
            Assert.Contains("is a folder", refused.Message);
            Assert.Empty(Directory.GetFileSystemEntries(_folder));
        }

        private string Yesterdays(string name)
        {
            var path = Path.Combine(_folder, name);
            File.WriteAllText(path, "yesterday's");
            return path;
        }

        /// <summary>Nothing else was left in the folder.</summary>
        private void Alone(string name)
        {
            Assert.Equal(new[] { name }, Directory.GetFileSystemEntries(_folder).Select(Path.GetFileName));
        }

        private JsonValue Export(string tool, string path)
        {
            Assert.True(_registry.TryGet(tool, out var found));
            return found.Handler(new JsonObject { ["path"] = path });
        }

        /// <summary>The open document writes so where it is told to.</summary>
        private void Answer(string member, Action<string> write)
        {
            _fake.Open.Clear();
            _fake.Open.Add(_fake.Document("written", "", "Untitled-1",
                (member, given => { write((string)given[0]); return null; })));
        }
    }
}
