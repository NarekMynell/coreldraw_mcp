using System;
using System.IO;
using System.Linq;
using CorelMcp;
using CorelMcp.Config;
using CorelMcp.Host;
using CorelMcp.Json;
using CorelMcp.Tools;
using Xunit;
using corel = Corel.Interop.VGCore;

namespace CorelMcpHost.Tests
{
    /// <summary>
    /// A document is saved into a file of its own, and nowhere else; what a call says was done was done.
    /// </summary>
    [Collection("corel thread")]
    public sealed class SavingTests : IDisposable
    {
        private readonly FakeCorel _fake = new FakeCorel(open: false);
        private readonly string _folder = Path.Combine(Path.GetTempPath(), "CorelMcpTests-" + Guid.NewGuid().ToString("N"));

        public SavingTests(CorelThread thread)
        {
            thread.Use(_fake);
            HostContext.Settings = new HostSettings();
            AddonConfig.Current = new AddonConfig { ReadOnlyRoots = new[] { @"C:\work\sent\" } };
        }

        public void Dispose()
        {
            AddonConfig.Current = null;
            if (Directory.Exists(_folder)) Directory.Delete(_folder, true);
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

        [Theory]
        [InlineData("save_document")]
        [InlineData("close_document")]
        public void A_clients_file_from_outside_the_work_is_never_written_over(string tool)
        {
            var (work, client) = WorkAndClient();
            _fake.Open.Add(_fake.Changed("logo", client, "logo.cdr"));

            var refused = Assert.Throws<InvalidOperationException>(
                () => Call(tool, new JsonObject { ["save"] = true }));

            Assert.Contains("from outside this work's directory", refused.Message);
            Assert.Contains("save_document_as with a path in '" + work + "'", refused.Message);
            Assert.DoesNotContain("logo.Save()", _fake.Calls);
            Assert.DoesNotContain("logo.Close()", _fake.Calls);
        }

        [Fact]
        public void Outside_the_work_only_a_new_file_is_written()
        {
            var (work, client) = WorkAndClient();
            _fake.Open.Add(_fake.Changed("sign", "", "Untitled-1"));
            foreach (var (tool, name) in new[] { ("save_document_as", "logo.cdr"), ("export_dxf", "logo.dxf") })
            {
                var refused = Assert.Throws<ToolArgumentException>(
                    () => Call(tool, new JsonObject { ["path"] = Path.Combine(client, name) }));
                Assert.Contains("Write in '" + work + "'", refused.Message);
                Assert.Equal("the client's", File.ReadAllText(Path.Combine(client, name)));
            }

            Call("save_document_as", new JsonObject { ["path"] = Path.Combine(client, "logo, ours.cdr") });
            Call("save_document", new JsonObject()); // this work made it: it goes on in it
            Call("save_document_as", new JsonObject { ["path"] = Path.Combine(work, "logo.cdr") });
            Call("save_document_as", new JsonObject { ["path"] = Path.Combine(work, "logo.cdr") }); // its own by now
            Call("save_document_as", new JsonObject { ["path"] = Path.Combine(client, "logo, ours.cdr") });

            Assert.True(File.Exists(Path.Combine(client, "logo, ours.cdr")));
            Assert.Equal(new[] { "SaveAs", "Save", "SaveAs", "Save", "SaveAs" }, _fake.Calls
                .Where(call => call.StartsWith("sign.Save")).Select(call => call.Substring(5, call.IndexOf('(') - 5)));
        }

        [Fact]
        public void An_export_outside_the_work_may_be_made_again()
        {
            var (_, client) = WorkAndClient();
            var path = Path.Combine(client, "ours.svg");
            _fake.Open.Add(_fake.Touchy("sign", "", "Untitled-1", true));

            Call("export_svg", new JsonObject { ["path"] = path });
            Call("export_svg", new JsonObject { ["path"] = path });

            File.WriteAllText(Path.Combine(client, "theirs.svg"), "the client's");
            Assert.Throws<ToolArgumentException>(
                () => Call("export_svg", new JsonObject { ["path"] = Path.Combine(client, "theirs.svg") }));
        }

        [Fact]
        public void The_next_session_writes_its_own_again_until_somebody_else_has_changed_it()
        {
            var (work, client) = WorkAndClient();
            var list = Path.Combine(_folder, "lists", "work.txt");
            void Session()
            {
                AddonConfig.Current = new AddonConfig { WorkFolder = work, Written = new WrittenFiles(list) };
            }
            var saves = 0;
            var drawing = Path.Combine(client, "Ցուցանակ, 2-րդ.cdr");
            _fake.Open.Add(_fake.Changed("sign", "", "Untitled-1",
                ("Save", _ =>
                {
                    File.WriteAllText(drawing, new string('s', ++saves) + FakeCorel.Drawing);
                    _fake.Open[0].Dirty = false;
                    return null;
                }),
                ("Export", given => { File.WriteAllText((string)given[0], "<svg></svg>"); return null; })));
            var asked = new JsonObject { ["path"] = Path.Combine(client, "Ցուցանակ, 2-րդ.svg") };

            Session();
            Call("export_svg", asked);
            Call("save_document_as", new JsonObject { ["path"] = drawing });
            Call("save_document", new JsonObject());
            Session();
            Call("export_svg", asked);
            Call("save_document", new JsonObject());
            Session();
            File.SetLastWriteTimeUtc(asked["path"].AsString(), DateTime.UtcNow.AddMinutes(5));
            File.AppendAllText(drawing, "somebody's own by now");

            Assert.Contains("from outside this work's directory",
                Assert.Throws<ToolArgumentException>(() => Call("export_svg", asked)).Message);
            Assert.Throws<InvalidOperationException>(() => Call("save_document", new JsonObject()));
            Assert.Equal(2, saves);
            Assert.EndsWith("by now", File.ReadAllText(drawing));
        }

        [Fact]
        public void A_list_that_cannot_be_read_or_kept_holds_nobody_up()
        {
            var (work, client) = WorkAndClient();
            var list = Path.Combine(_folder, "list.txt");
            File.WriteAllText(list, "12 nonsense\n\n" + long.MaxValue + " 12 " + Path.Combine(client, "logo.cdr") + "\n");
            using (new FileStream(list, FileMode.Open, FileAccess.Read, FileShare.None))
                AddonConfig.Current = new AddonConfig { WorkFolder = work, Written = new WrittenFiles(list) };
            AddonConfig.Current = new AddonConfig { WorkFolder = work, Written = new WrittenFiles(list) };
            _fake.Open.Add(_fake.Changed("sign", "", "Untitled-1"));
            Assert.Throws<ToolArgumentException>(
                () => Call("save_document_as", new JsonObject { ["path"] = Path.Combine(client, "logo.cdr") }));
            using (new FileStream(list, FileMode.Open, FileAccess.Read, FileShare.None))
                Call("save_document_as", new JsonObject { ["path"] = Path.Combine(client, "ours.cdr") });
            Assert.True(File.Exists(Path.Combine(client, "ours.cdr")));
        }

        [Fact]
        public void Each_work_has_a_list_of_its_own()
        {
            var one = HostSettings.WrittenOf(@"C:\work\signs");
            Assert.Equal(one, HostSettings.WrittenOf(@"c:\WORK\signs\"));
            Assert.NotEqual(one, HostSettings.WrittenOf(@"C:\work\signs 2"));
            Assert.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), one);
        }

        [Fact]
        public void Changes_are_given_up_only_when_the_call_says_so()
        {
            _fake.Open.Add(_fake.Changed("draft", @"C:\work", "draft.cdr"));
            foreach (var (said, answer) in new (JsonValue, string)[]
                         { (null, "say 'save'"), (JsonValue.Null, "say 'save'"), ("perhaps", "must be true or false") })
            {
                var asked = new JsonObject();
                if (said != null) asked["save"] = said;
                Assert.Contains(answer, Assert.Throws<ToolArgumentException>(() => Call("close_document", asked)).Message);
            }
            Assert.Single(_fake.Open);

            Assert.True(Call("close_document", new JsonObject { ["save"] = false })["closed"].Value<bool>());

            Assert.Empty(_fake.Open);
            Assert.DoesNotContain("draft.Save()", _fake.Calls);
        }

        [Fact]
        public void One_without_changes_is_closed_without_a_question()
        {
            _fake.Open.Add(_fake.Document("sign", @"C:\work", "sign.cdr"));
            Call("close_document", new JsonObject());
            Assert.Empty(_fake.Open);
        }

        [Fact]
        public void One_that_stays_open_is_not_said_to_be_closed()
        {
            _fake.Open.Add(_fake.Document("sign", @"C:\work", "sign.cdr", ("Close", _ => null)));
            var failed = Assert.Throws<InvalidOperationException>(() => Call("close_document", new JsonObject()));
            Assert.Contains("did not close 'sign.cdr'", failed.Message);
        }

        [Theory]
        [InlineData("save_document")]
        [InlineData("close_document")]
        public void One_that_was_not_saved_is_not_said_to_be(string tool)
        {
            _fake.Open.Add(_fake.Changed("sign", @"C:\work", "sign.cdr", ("Save", _ => null))); // a window told it
            var failed = Assert.Throws<IOException>(() => Call(tool, new JsonObject { ["save"] = true }));
            Assert.Contains("did not save", failed.Message);
            Assert.Single(_fake.Open);
        }

        [Fact]
        public void A_file_that_was_not_written_is_not_said_to_be()
        {
            var path = Path.Combine(Directory.CreateDirectory(_folder).FullName, "sign.cdr");
            _fake.Open.Add(_fake.Changed("sign", "", "Untitled-1", ("SaveAs", _ => null)));

            var none = Assert.Throws<IOException>(() => Call("save_document_as", new JsonObject { ["path"] = path }));
            Assert.Contains("wrote no file at '" + path + "'.", none.Message);

            File.WriteAllText(path, "yesterday's");
            var older = Assert.Throws<IOException>(() => Call("save_document_as", new JsonObject { ["path"] = path }));
            Assert.Contains("open in another program", older.Message);
        }

        [Theory]
        [InlineData("save_document_as", false)]
        [InlineData("save_document_as", true)]
        [InlineData("save_document", false)]
        [InlineData("save_document", true)]
        public void Whether_a_drawing_was_saved_whole_its_file_says(string tool, bool changed)
        {
            // Whatever CorelDRAW says of the document afterwards.
            var path = Path.Combine(Directory.CreateDirectory(_folder).FullName, "sign.cdr");
            var writes = "half a drawing";
            object Write(object[] _)
            {
                File.WriteAllText(path, writes);
                _fake.Open[0].Dirty = changed;
                return null;
            }
            _fake.Open.Add(_fake.Changed("sign", _folder, tool == "save_document" ? "sign.cdr" : "draft.cdr",
                ("Save", Write), ("SaveAs", Write)));
            var asked = new JsonObject { ["path"] = path };

            Assert.Contains("did not finish saving '" + path + "'",
                Assert.Throws<IOException>(() => Call(tool, asked)).Message);

            writes = FakeCorel.Drawing;
            Assert.True(Call(tool, asked)["saved"].Value<bool>());
            Assert.False(_fake.Open[0].Dirty); // nothing more to save
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void Of_a_file_that_nobody_may_read_CorelDRAWs_own_word_is_taken(bool changed)
        {
            var path = Path.Combine(Directory.CreateDirectory(_folder).FullName, "sign.cdr");
            FileStream held = null;
            _fake.Open.Add(_fake.Changed("sign", "", "Untitled-1", ("SaveAs", _ =>
            {
                held = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
                _fake.Open[0].Dirty = changed;
                return null;
            })));
            WholeFile.Patience = TimeSpan.FromMilliseconds(200);
            try
            {
                var failed = Record.Exception(() => Call("save_document_as", new JsonObject { ["path"] = path }));
                Assert.Equal(changed, failed != null);
                if (changed) Assert.Contains("did not finish saving", failed.Message);
            }
            finally
            {
                WholeFile.Patience = TimeSpan.FromSeconds(3);
                held?.Dispose();
            }
        }

        [Theory]
        [InlineData("sign.pdf")]
        [InlineData("sign.ai")]
        [InlineData("sign")]
        public void A_drawing_is_never_saved_under_another_formats_name(string name)
        {
            _fake.Open.Add(_fake.Changed("sign", "", "Untitled-1"));
            var refused = Assert.Throws<ToolArgumentException>(
                () => Call("save_document_as", new JsonObject { ["path"] = Path.Combine(_folder, name) }));
            Assert.Contains("must end in .cdr", refused.Message);
        }

        [Fact]
        public void One_only_looked_at_has_nothing_to_save()
        {
            // An older version's file is converted as it opens, and says it was changed.
            _fake.Opens = path => _fake.Changed("old", Path.GetDirectoryName(path), Path.GetFileName(path));
            var old = Path.Combine(Directory.CreateDirectory(_folder).FullName, "old.cdr");
            File.WriteAllText(old, FakeCorel.Drawing);

            Call("open_document", new JsonObject { ["path"] = old, ["unit"] = "mm" });

            Assert.False(_fake.Open[0].Dirty);
        }

        [Theory]
        [InlineData("preview", "png")]
        [InlineData("export_png", "png")]
        [InlineData("export_pdf", "pdf")]
        [InlineData("export_svg", "svg")]
        [InlineData("export_dxf", "dxf")]
        [InlineData("set_document_unit", "")]
        public void To_look_at_a_drawing_is_not_to_change_it(string tool, string format)
        {
            Directory.CreateDirectory(_folder);
            foreach (var changed in new[] { false, true })
            {
                _fake.Open.Clear();
                _fake.Open.Add(_fake.Touchy("sign " + changed, @"C:\work", "sign.cdr", changed));

                Call(tool, new JsonObject
                {
                    ["path"] = Path.Combine(_folder, "look." + format), ["dpi"] = 72, ["unit"] = "mm", ["refresh"] = true
                });

                Assert.Equal(changed, _fake.Open[0].Dirty);
                Assert.Equal(corel.cdrUnit.cdrMillimeter, _fake.Open[0].Unit);
                Assert.Contains(_fake.Calls, call => call == "sign " + changed + ".set_Dirty(True)"); // it said it was
            }
        }

        [Fact]
        public void One_that_is_open_already_keeps_what_was_drawn_in_it()
        {
            _fake.Open.Add(_fake.Document("other", @"C:\work", "other.cdr"));
            _fake.Open.Add(_fake.Changed("sign", @"C:\work", "sign.cdr"));
            _fake.Opens = path => throw new InvalidOperationException("opened twice");

            Call("open_document", new JsonObject { ["path"] = @"C:\WORK\sign.cdr", ["unit"] = "mm" });

            Assert.Contains("sign.Activate()", _fake.Calls);
            Assert.True(_fake.Open[1].Dirty);
        }

        [Fact]
        public void A_new_one_nothing_was_drawn_in_leaves_no_file()
        {
            _fake.Creates = () => _fake.Changed("new", "", "Untitled-1"); // its unit was set
            Call("create_document", new JsonObject());
            Assert.Equal(0, Unsaved.Save(_fake.App, _folder)["saved"].Count);
            Assert.False(Directory.Exists(_folder));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void The_unit_numbers_are_in_is_no_change(bool changed)
        {
            var dirty = changed;
            var unit = corel.cdrUnit.cdrInch;
            var doc = _fake.Document("doc", @"C:\work", "sign.cdr",
                ("get_Unit", _ => unit), ("set_Unit", given => { unit = (corel.cdrUnit)given[0]; dirty = true; return null; }),
                ("get_Dirty", _ => dirty), ("set_Dirty", given => dirty = (bool)given[0]));

            WorkingUnit.Apply(doc);

            Assert.Equal(corel.cdrUnit.cdrMillimeter, unit);
            Assert.Equal(changed, dirty);
        }

        /// <summary>The folder of the work, and one of a client's with a drawing and a DXF in it.</summary>
        private (string work, string client) WorkAndClient()
        {
            var work = Directory.CreateDirectory(Path.Combine(_folder, "work")).FullName;
            var client = Directory.CreateDirectory(Path.Combine(_folder, "work of a client")).FullName;
            foreach (var name in new[] { "logo.cdr", "logo.dxf" })
                File.WriteAllText(Path.Combine(client, name), "the client's");
            AddonConfig.Current = new AddonConfig { WorkFolder = work };
            return (work, client);
        }

        private static JsonValue Call(string name, JsonObject arguments)
        {
            var registry = ToolCatalog.Build();
            DxfExport.Follow(registry);
            WholeExport.Follow(registry);
            Assert.True(registry.TryGet(name, out var tool));
            return tool.Handler(arguments);
        }
    }
}
