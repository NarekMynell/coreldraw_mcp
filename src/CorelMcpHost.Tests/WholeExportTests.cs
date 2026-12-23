using System;
using System.IO;
using System.Linq;
using System.Text;
using CorelMcp;
using CorelMcp.Config;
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
            WholeFile.Patience = TimeSpan.FromMilliseconds(200);
            _registry = ToolCatalog.Build();
            DxfExport.Follow(_registry);
            WholeExport.Follow(_registry);
        }

        public void Dispose()
        {
            WholeFile.Patience = TimeSpan.FromSeconds(3);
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
                File.WriteAllText(written, "<svg>today's</svg>");
            });

            var said = Export("export_svg", path);

            Assert.True(hidden);
            Assert.Equal("<svg>today's</svg>", File.ReadAllText(path));
            Assert.Equal(path, said["path"].AsString());
            Assert.Equal(18, said["bytes"].Value<int>());
            Alone("sign.svg");
        }

        [Theory]
        [InlineData("dxf", "0\nSECTION\n2\nENTIT", "0\nENDSEC\n0\nEOF\n")]
        [InlineData("pdf", "%PDF-1.7\n1 0 obj", "%PDF-1.7\nstartxref\n9\n%%EOF\n")]
        [InlineData("svg", "<svg><path d='M0", "<svg></svg>\n")]
        [InlineData("svg", "<\0s\0v\0g\0>\0<\0p\0", "<\0s\0v\0g\0>\0<\0/\0s\0v\0g\0>\0")] // in UTF-16
        [InlineData("png", "PNG IDAT", "PNG IDAT IEND....")]
        [InlineData("jpg", "\u00FF\u00D8 a picture \u00FF\0\u00D9", "\u00FF\u00D8 a picture \u00FF\u00D9")] // an FF of its own
        public void One_without_its_end_is_none_though_nobody_says_so(string format, string half, string whole)
        {
            var path = Yesterdays("sign." + format);
            _fake.Open.Add(_fake.Touchy("sign", "", "Untitled-1", false));
            var asked = new JsonObject { ["path"] = path, ["format"] = "." + format, ["dpi"] = 72 };
            var letters = Encoding.GetEncoding(28591);

            _fake.Writes = _ => letters.GetBytes(half);
            var failed = Assert.Throws<InvalidOperationException>(() => Call("export", asked));
            Assert.Contains("did not finish '" + path + "'", failed.Message);
            Assert.Equal("yesterday's", File.ReadAllText(path));
            Alone("sign." + format);

            var all = letters.GetBytes(new string(' ', 3000) + whole);
            _fake.Writes = _ => all;
            Call("export", asked);
            Assert.Equal(all, File.ReadAllBytes(path));
        }

        [Theory]
        [InlineData("dxf", "0\nEOF\n", true)] // its own end says that it is whole
        [InlineData("plt", "PU0,0;SP0;", false)] // nothing does
        public void Where_a_window_came_up_only_one_known_to_be_whole_is_kept(string format, string writes, bool kept)
        {
            var path = Yesterdays("sign." + format);
            var asked = new JsonObject { ["path"] = path, ["format"] = format };
            Answer("Export", written =>
            {
                File.WriteAllText(written, writes);
                DialogWatch.Closed = "The disk is full. OK";
            });
            if (kept) Call("export", asked);
            else
                Assert.Contains("did not finish '" + path + "' (it asked \"The disk is full. OK\")",
                    Assert.Throws<InvalidOperationException>(() => Call("export", asked)).Message);
            Assert.Equal(kept ? writes : "yesterday's", File.ReadAllText(path));

            Answer("Export", written => File.WriteAllText(written, writes));
            Call("export", asked); // that window was the last one's
            Assert.Equal(writes, File.ReadAllText(path));
            Alone("sign." + format);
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
            Answer("Export", WithPictures("today's"));

            Export("export_svg", path);
            Export("export_svg", path); // and over itself

            Assert.True(File.Exists(path));
            Assert.Equal("today's 1", File.ReadAllText(Path.Combine(_folder, "cutting", "sign_Images", "sign_1.png")));
            Assert.Equal(2, Directory.GetFileSystemEntries(Path.Combine(_folder, "cutting")).Length);
        }

        [Fact]
        public void With_one_of_its_pictures_held_open_all_stay_as_they_were()
        {
            var path = Path.Combine(_folder, "sign.svg");
            Answer("Export", WithPictures("yesterday's"));
            Export("export_svg", path);
            Answer("Export", WithPictures("today's"));

            using (new FileStream(Path.Combine(_folder, "sign_Images", "sign_2.png"), FileMode.Open, FileAccess.Read, FileShare.Read))
                Assert.Contains("sign_2.png' could not be written",
                    Assert.Throws<IOException>(() => Export("export_svg", path)).Message);

            Assert.Contains("yesterday's", File.ReadAllText(path));
            foreach (var number in new[] { "1", "2" })
                Assert.Equal("yesterday's " + number,
                    File.ReadAllText(Path.Combine(_folder, "sign_Images", "sign_" + number + ".png")));
        }

        [Fact]
        public void The_drawing_comes_after_its_pictures()
        {
            var path = Yesterdays("sign.svg");
            File.WriteAllText(Path.Combine(_folder, "sign_Images"), "a file where their folder would be");
            Answer("Export", WithPictures("today's"));
            Assert.Throws<IOException>(() => Export("export_svg", path));
            Assert.Equal("yesterday's", File.ReadAllText(path));
        }

        [Fact]
        public void Where_a_picture_may_not_go_the_drawing_does_not_either()
        {
            var client = Directory.CreateDirectory(Path.Combine(_folder, "client", "sign_Images")).Parent.FullName;
            File.WriteAllText(Path.Combine(client, "sign_Images", "sign_2.png"), "the client's");
            Answer("Export", WithPictures("today's"));
            AddonConfig.Current = new AddonConfig { WorkFolder = Path.Combine(_folder, "work") };
            try
            {
                Assert.Throws<ToolArgumentException>(() => Export("export_svg", Path.Combine(client, "sign.svg")));
            }
            finally
            {
                AddonConfig.Current = null;
            }
            Assert.Equal(new[] { Path.Combine(client, "sign_Images", "sign_2.png") },
                Directory.GetFiles(client, "*", SearchOption.AllDirectories));
        }

        [Fact]
        public void What_a_server_left_that_was_ended_on_its_way_goes_a_day_later()
        {
            string Left(string name, int hours, bool hidden = true)
            {
                var folder = Directory.CreateDirectory(Path.Combine(_folder, name));
                File.WriteAllText(Path.Combine(folder.FullName, "sign.dxf"), "half");
                if (hidden) folder.Attributes |= FileAttributes.Hidden;
                folder.LastWriteTimeUtc = DateTime.UtcNow.AddHours(-hours);
                return name;
            }
            Left(".corel-0123abcd", 25);
            var others = new[]
            {
                Left(".corel-1123abcd", 23), // another export may be under way
                Left(".corel-2123abcd", 25, hidden: false), Left(".corel-notes", 25), Left("a.corel-3123abcd", 25)
            };
            Answer("Export", written => File.WriteAllText(written, "<svg></svg>"));

            Export("export_svg", Path.Combine(_folder, "sign.svg"));

            Assert.Equal(others.Concat(new[] { "sign.svg" }).OrderBy(name => name, StringComparer.Ordinal),
                Directory.GetFileSystemEntries(_folder).Select(Path.GetFileName).OrderBy(name => name, StringComparer.Ordinal));
        }

        [Fact]
        public void One_open_in_another_program_is_left_and_told_of()
        {
            var path = Yesterdays("sign.svg");
            Answer("Export", written => File.WriteAllText(written, "<svg>today's</svg>"));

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
            return Call(tool, new JsonObject { ["path"] = path });
        }

        private JsonValue Call(string tool, JsonObject asked)
        {
            Assert.True(_registry.TryGet(tool, out var found));
            return found.Handler(asked);
        }

        /// <summary>The open document writes so where it is told to.</summary>
        private void Answer(string member, Action<string> write)
        {
            _fake.Open.Clear();
            _fake.Open.Add(_fake.Document("written", "", "Untitled-1",
                (member, given => { write((string)given[0]); return null; })));
        }

        /// <summary>A drawing with two pictures, in a folder named after it.</summary>
        private static Action<string> WithPictures(string whose)
        {
            return written =>
            {
                File.WriteAllText(written, "<svg>" + whose + " <image href='sign_Images/sign_1.png'/></svg>");
                var pictures = Directory.CreateDirectory(Path.Combine(
                    Path.GetDirectoryName(written), Path.GetFileNameWithoutExtension(written) + "_Images")).FullName;
                foreach (var number in new[] { "1", "2" })
                    File.WriteAllText(Path.Combine(pictures, "sign_" + number + ".png"), whose + " " + number);
            };
        }
    }
}
