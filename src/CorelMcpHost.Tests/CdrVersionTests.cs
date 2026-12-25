using System;
using System.IO;
using System.Linq;
using CorelMcp;
using CorelMcp.Host;
using CorelMcp.Json;
using CorelMcp.Tools;
using Xunit;
using corel = Corel.Interop.VGCore;

namespace CorelMcpHost.Tests
{
    /// <summary>Whom a drawing's file is for, and a copy for whoever has an older CorelDRAW.</summary>
    [Collection("corel thread")]
    public sealed class CdrVersionTests : IDisposable
    {
        private readonly FakeCorel _fake = new FakeCorel(false);
        private readonly string _folder = Path.Combine(Path.GetTempPath(), "CorelMcpTests-" + Guid.NewGuid().ToString("N"));
        private readonly ToolRegistry _registry;

        public CdrVersionTests(CorelThread thread)
        {
            thread.Use(_fake);
            Directory.CreateDirectory(_folder);
            HostContext.Settings = new HostSettings();
            _registry = ToolCatalog.Build();
            WholeExport.Follow(_registry);
        }

        public void Dispose()
        {
            Directory.Delete(_folder, true);
        }

        [Theory]
        [InlineData(13)] // X3, a plain RIFF
        [InlineData(15)] // X5, a RIFF in a ZIP
        [InlineData(17)]
        [InlineData(25)]
        public void A_file_says_which_version_it_is_for(int version)
        {
            Assert.Equal(version, CdrVersion.Of(Put("client.cdr", FakeCorel.DrawingFor(version))));
        }

        [Fact]
        public void One_that_does_not_say_is_of_no_version()
        {
            Assert.Null(CdrVersion.Of(Path.Combine(_folder, "none.cdr")));
            Assert.Null(CdrVersion.Of(Put("half.cdr", FakeCorel.DrawingFor(17).Take(90).ToArray())));
            Assert.Null(CdrVersion.Of(Put("text.cdr", System.Text.Encoding.ASCII.GetBytes("RIFF....CDRHnone"))));
            Assert.Null(CdrVersion.Of(Put("empty.cdr", new byte[0])));
        }

        [Fact]
        public void It_is_found_behind_other_pieces_unless_one_has_no_length_that_can_be()
        {
            // A piece of so many bytes, of which four are there, then the version.
            int? Said(int length, int hundredfold) => CdrVersion.Of(Put("pieces.cdr", System.Text.Encoding.ASCII.GetBytes("RIFF....CDRDnote")
                .Concat(BitConverter.GetBytes(length)).Concat(new byte[4]).Concat(System.Text.Encoding.ASCII.GetBytes("vrsn"))
                .Concat(BitConverter.GetBytes(2)).Concat(BitConverter.GetBytes((short)hundredfold)).ToArray()));
            foreach (var length in new[] { 4, 3 }) Assert.Equal(13, Said(length, 1300)); // one of an odd length has a byte more
            foreach (var length in new[] { -1, -8, int.MaxValue }) Assert.Null(Said(length, 1300));
            foreach (var none in new[] { 0, 99, 10000 }) Assert.Null(Said(4, none));
        }

        [Theory]
        [InlineData("X7", 17, "17 (X7)")]
        [InlineData(" x7 ", 17, "17 (X7)")]
        [InlineData("17", 17, "17 (X7)")]
        [InlineData("2020", 22, "22 (2020)")]
        [InlineData("2023", 24, "24 (2022)")]
        [InlineData("12", 12, "12")]
        [InlineData("2024", 25, "25 (2024)")]
        public void A_version_is_named_as_people_do(string said, int version, string name)
        {
            Assert.Equal(version, CdrVersion.Parse(said, 25));
            Assert.Equal(name, CdrVersion.Name(version));
        }

        [Theory]
        [InlineData("2025")] // newer than the one that writes
        [InlineData("4")]
        [InlineData("X9")]
        [InlineData("newest")]
        public void One_it_cannot_write_for_is_refused(string said)
        {
            Assert.Contains("up to this one, 25 (2024)",
                Assert.Throws<ToolArgumentException>(() => CdrVersion.Parse(said, 25)).Message);
        }

        [Fact]
        public void An_older_file_is_told_of_before_saving_and_after()
        {
            var path = Put("client.cdr", FakeCorel.DrawingFor(17));
            _fake.Open.Add(_fake.Document("client", _folder, "client.cdr", ("Save", _ =>
            {
                File.WriteAllBytes(path, FakeCorel.DrawingFor(25));
                return null;
            })));

            var before = Call("get_document_info");
            Assert.Equal("17 (X7)", before["fileVersion"].AsString());
            Assert.Contains("version 17 (X7) can't open it then", before["note"].AsString());

            File.SetLastWriteTimeUtc(path, new DateTime(2020, 1, 1));
            var said = Call("save_document");
            Assert.Equal(path, said["path"].AsString());
            Assert.Contains("The file was one of CorelDRAW 17 (X7), which opens it no more", said["note"].AsString());

            Assert.Null(Call("get_document_info")["note"]);
            File.SetLastWriteTimeUtc(path, new DateTime(2020, 1, 1));
            Assert.Null(Call("save_document")["note"]);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void A_copy_for_an_older_one_leaves_the_document_as_it_was(bool changed)
        {
            corel.StructSaveAsOptions asked = null;
            corel.Document doc = null;
            doc = _fake.Document("sign", _folder, "sign.cdr", ("SaveAsCopy", given =>
            {
                asked = (corel.StructSaveAsOptions)given[1];
                File.WriteAllBytes((string)given[0], FakeCorel.DrawingFor(17));
                doc.Dirty = !changed;
                return null;
            }));
            doc.Dirty = changed;
            _fake.Open.Add(doc);
            var path = Path.Combine(_folder, "for the client", "sign X7.cdr");

            var said = Call("save_document_as", ("path", path), ("version", "X7"));

            Assert.Equal(17, CdrVersion.Of(path));
            Assert.Equal(new[] { path, "17 (X7)", "True" },
                new[] { said["path"].AsString(), said["fileVersion"].AsString(), said["copy"].Value<bool>().ToString() });
            Assert.Equal((corel.cdrFileVersion)17, asked.Version);
            Assert.Equal(corel.cdrFilter.cdrCDR, asked.Filter);
            Assert.True(asked.KeepAppearance);
            Assert.Equal(corel.cdrExportRange.cdrAllPages, asked.Range);
            Assert.Equal(changed, doc.Dirty);
            Assert.Equal(Path.Combine(_folder, "sign.cdr"), doc.FullFileName);
            Assert.Equal(new[] { path }, Directory.GetFileSystemEntries(Path.GetDirectoryName(path))); // nothing beside it
        }

        [Fact]
        public void A_copy_for_another_version_than_asked_goes_nowhere()
        {
            var path = Put("sign X7.cdr", FakeCorel.DrawingFor(16));
            _fake.Open.Add(_fake.Document("sign", _folder, "sign.cdr", ("SaveAsCopy", given =>
            {
                File.WriteAllBytes((string)given[0], FakeCorel.DrawingFor(25));
                return null;
            })));
            Assert.Contains("wrote the copy for version 25 (2024), not 17 (X7)",
                Assert.Throws<IOException>(() => Call("save_document_as", ("path", path), ("version", "X7"))).Message);
            Assert.Equal(16, CdrVersion.Of(path)); // yesterday's
        }

        [Fact]
        public void Nor_does_half_a_copy_or_one_over_an_open_drawing()
        {
            _fake.Open.Add(_fake.Document("sign", _folder, "sign.cdr", ("SaveAsCopy", given =>
            {
                File.WriteAllBytes((string)given[0], FakeCorel.DrawingFor(17).Take(90).ToArray());
                return null;
            })));
            var path = Path.Combine(_folder, "sign X7.cdr");
            Assert.Contains("did not write the copy",
                Assert.Throws<IOException>(() => Call("save_document_as", ("path", path), ("version", "X7"))).Message);
            Assert.False(File.Exists(path));
            Assert.Contains("is open in CorelDRAW: give the copy another path", Assert.Throws<ToolArgumentException>(
                () => Call("save_document_as", ("path", Path.Combine(_folder, "sign.cdr")), ("version", "X7"))).Message);
        }

        [Fact]
        public void What_is_not_there_or_does_not_open_says_so()
        {
            Assert.Contains("There is no file at",
                Assert.Throws<FileNotFoundException>(() => Call("open_document", ("path", Path.Combine(_folder, "x.cdr")))).Message);
            _fake.Opens = _ => null;
            Assert.Contains("CorelDRAW did not open", Assert.Throws<IOException>(
                () => Call("open_document", ("path", Put("newer.cdr", FakeCorel.DrawingFor(27))))).Message);
        }

        private string Put(string name, byte[] content)
        {
            var path = Path.Combine(_folder, name);
            File.WriteAllBytes(path, content);
            return path;
        }

        private JsonObject Call(string name, params (string name, JsonValue value)[] given)
        {
            Assert.True(_registry.TryGet(name, out var tool), name);
            var args = new JsonObject();
            foreach (var one in given) args[one.name] = one.value;
            return (JsonObject)tool.Handler(args);
        }
    }
}
