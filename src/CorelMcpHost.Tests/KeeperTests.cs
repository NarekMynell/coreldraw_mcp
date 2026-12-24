using System;
using System.IO;
using System.Linq;
using System.Text;
using CorelMcp.Config;
using CorelMcp.Host;
using CorelMcp.Json;
using CorelMcp.Tools;
using Xunit;
using corel = Corel.Interop.VGCore;

namespace CorelMcpHost.Tests
{
    /// <summary>What the Opus app asks after a session: everything saved, and a PDF for the web.</summary>
    [Collection("corel thread")]
    public sealed class KeeperTests : IDisposable
    {
        private readonly FakeCorel _fake = new FakeCorel(open: false);
        private readonly string _folder = Path.Combine(Path.GetTempPath(), "CorelMcpTests-" + Guid.NewGuid().ToString("N"));

        public KeeperTests(CorelThread thread)
        {
            thread.Use(_fake);
        }

        public void Dispose()
        {
            AddonConfig.Current = null;
            if (Directory.Exists(_folder)) Directory.Delete(_folder, true);
        }

        [Fact]
        public void A_changed_document_goes_into_its_file_and_a_new_one_into_the_folder()
        {
            var inside = Directory.CreateDirectory(Path.Combine(_folder, "signs")).FullName;
            File.WriteAllText(Path.Combine(_folder, "Untitled-1.cdr"), "somebody's");
            _fake.Open.Add(_fake.Changed("sign", inside, "sign.cdr"));
            _fake.Open.Add(_fake.Document("kept", _folder, "kept.cdr"));
            _fake.Open.Add(_fake.Changed("fresh", "", "Untitled-1"));
            _fake.Open.Add(_fake.Changed("client", _folder, "client.dxf"));

            var said = Unsaved.Save(_fake.App, _folder.ToUpperInvariant() + @"\");

            Assert.Equal(new[] { Path.Combine(inside, "sign.cdr"), "Untitled-1 (2).cdr", "client.cdr" },
                Texts(said["saved"]).Select((file, at) => at == 0 ? file : Path.GetFileName(file)));
            Assert.Equal(new[] { " > Untitled-1 (2).cdr", Path.Combine(_folder, "client.dxf") + " > client.cdr" },
                ((JsonArray)said["new"]).Select(one =>
                    one["of"].AsString() + " > " + Path.GetFileName(one["file"].AsString())));
            Assert.Equal(0, said["failed"].Count);
            Assert.Contains("sign.Save()", _fake.Calls);
            Assert.DoesNotContain("client.Save()", _fake.Calls);
            Assert.DoesNotContain(_fake.Calls, call => call.StartsWith("kept.Save"));
        }

        [Theory]
        [InlineData(" of a client")] // another folder
        [InlineData(@"\.opus\inputs")] // a read-only one of this folder
        public void A_file_of_somebody_elses_stays_as_it_was_and_its_changes_become_a_copy(string sent)
        {
            Directory.CreateDirectory(_folder);
            _fake.Open.Add(_fake.Changed("logo", _folder + sent, "logo.cdr"));
            AddonConfig.Current = new AddonConfig { ReadOnlyRoots = new[] { Path.Combine(_folder, ".opus") } };

            var said = Unsaved.Save(_fake.App, _folder);

            var copy = Path.Combine(_folder, "logo.cdr");
            Assert.DoesNotContain("logo.Save()", _fake.Calls);
            Assert.True(File.Exists(copy));
            Assert.Equal(new[] { copy }, Texts(said["saved"]));
            Assert.Equal(_folder + sent + @"\logo.cdr", said["new"][0]["of"].AsString());
            Assert.Equal(copy, said["new"][0]["file"].AsString());
        }

        [Theory]
        [InlineData("said")] // by CorelDRAW
        [InlineData("silent")] // a window told it, and was closed: the document is still changed
        [InlineData("half")] // the disk was full for a moment
        public void What_cannot_go_into_its_own_file_goes_beside_it(string how)
        {
            Directory.CreateDirectory(_folder);
            File.WriteAllText(Path.Combine(_folder, "sign.cdr"), "read-only");
            _fake.Open.Add(_fake.Changed("sign", _folder, "sign.cdr", ("Save", _ =>
            {
                if (how == "said") throw new InvalidOperationException("the file is read-only");
                if (how == "half") File.WriteAllText(Path.Combine(_folder, "sign.cdr"), how);
                return null;
            })));

            var said = Unsaved.Save(_fake.App, _folder);

            Assert.Equal(how == "half" ? how : "read-only", File.ReadAllText(Path.Combine(_folder, "sign.cdr")));
            Assert.Equal(Path.Combine(_folder, "sign (2).cdr"), said["new"][0]["file"].AsString());
            Assert.Equal(0, said["failed"].Count);
        }

        [Fact]
        public void One_that_cannot_be_saved_holds_up_no_other()
        {
            _fake.Open.Add(_fake.Changed("stuck", "", "stuck",
                ("SaveAs", _ => { throw new InvalidOperationException("the disk is full"); })));
            _fake.Open.Add(_fake.Changed("silent", "", "silent", ("SaveAs", _ => null)));
            _fake.Open.Add(_fake.Changed("half", "", "half",
                ("SaveAs", given => { File.WriteAllText((string)given[0], "half"); return null; })));
            _fake.Open.Add(_fake.Changed("locked", "", "locked",
                ("get_Dirty", _ => { throw new UnauthorizedAccessException("no answer"); })));
            _fake.Open.Add(_fake.Changed("sign", _folder, "sign.cdr"));

            var said = Unsaved.Save(_fake.App, _folder);

            Assert.Equal(new[] { Path.Combine(_folder, "sign.cdr") }, Texts(said["saved"]));
            Assert.Equal(new[]
                {
                    "stuck: the disk is full",
                    "silent: CorelDRAW wrote no file at '" + Path.Combine(_folder, "silent.cdr") + "'.",
                    "half: CorelDRAW did not finish saving '" + Path.Combine(_folder, "half.cdr") + "'",
                    "locked: no answer"
                },
                ((JsonArray)said["failed"]).Select(one => one["name"].AsString() + ": " + one["error"].AsString())
                    .Select(one => one.StartsWith("half") ? one.Substring(0, one.IndexOf(": what is there")) : one));
        }

        private static string[] Texts(JsonValue array)
        {
            return ((JsonArray)array).Select(one => one.AsString()).ToArray();
        }

        [Theory]
        [InlineData("Untitled-1", "Untitled-1.cdr")]
        [InlineData("client.dxf", "client.cdr")]
        [InlineData("Սալիկ 1.5 մմ", "Սալիկ 1.5 մմ.cdr")]
        [InlineData("a/b:c?", "a_b_c_.cdr")]
        [InlineData("", "Drawing.cdr")]
        public void A_new_file_is_named_as_its_document(string name, string file)
        {
            Assert.Equal(Path.Combine(_folder, file), Unsaved.FreePath(_folder, name));
        }

        [Fact]
        public void The_web_pdf_is_in_screen_colours_and_leaves_the_document_as_it_was()
        {
            var path = Path.Combine(_folder, "deep", "web.pdf");
            var settings = _fake.Make<corel.PDFVBASettings>("pdf");
            settings.ColorMode = corel.pdfColorMode.pdfCMYK;
            settings.CropMarks = true;
            settings.EncryptType = corel.pdfEncryptionType.pdfEncryptTypeAES;
            settings.OpenPassword = "secret";
            settings.Author = "Somebody";
            settings.PublishRange = corel.pdfExportRange.pdfSelection;
            var seen = "";
            var pages = _fake.Make<corel.Pages>("pages", ("get_Count", _ => 2), ("get_Item", given =>
                _fake.Make<corel.Page>("page", ("get_Name", _ => "Page " + given[0]), ("get_SizeWidth", _ => 210.0),
                    ("get_SizeHeight", _ => 297.0004))));
            _fake.Open.Add(_fake.Document("other", @"C:\work", "other.cdr"));
            _fake.Open.Add(_fake.Document("sign", @"C:\work", "sign.cdr", ("get_PDFSettings", _ => settings),
                ("get_Pages", _ => pages), ("PublishToPDF", given =>
                {
                    seen = settings.ColorMode + " " + settings.CropMarks + " " + settings.TextAsCurves + " " +
                           settings.EncryptType + " [" + settings.OpenPassword + settings.Author + "] " +
                           settings.PublishRange;
                    File.WriteAllText((string)given[0], "%PDF-1.7\n%%EOF\n");
                    return null;
                })));

            var said = WebPdf.Write(_fake.App, @"C:\work\SIGN.cdr", path);

            Assert.Equal("pdfRGB False True pdfEncryptTypeNone [] pdfWholeDocument", seen);
            Assert.Equal(corel.pdfColorMode.pdfCMYK, settings.ColorMode);
            Assert.True(settings.CropMarks);
            Assert.False(settings.TextAsCurves);
            Assert.Equal(corel.pdfEncryptionType.pdfEncryptTypeAES, settings.EncryptType);
            Assert.Equal("secret", settings.OpenPassword);
            Assert.Equal("Somebody", settings.Author);
            Assert.Equal(corel.pdfExportRange.pdfSelection, settings.PublishRange);
            Assert.Equal(path, said["pdf"].AsString());
            Assert.Equal(new[] { "Page 1", "Page 2" }, ((JsonArray)said["pages"]).Select(page => page["name"].AsString()));
            Assert.Equal(297, said["pages"][1]["height"].Value<double>());
        }

        [Theory]
        [InlineData(false, false)]
        [InlineData(false, true)]
        [InlineData(true, false)] // it opens the file itself, and one of an older version says it was changed
        public void The_web_pdf_makes_nothing_to_save_and_takes_nothing_for_saved(bool closed, bool changed)
        {
            var path = Path.Combine(Directory.CreateDirectory(_folder).FullName, "facade X7.cdr");
            File.WriteAllText(path, FakeCorel.Drawing);
            var doc = _fake.Touchy("facade", _folder, "facade X7.cdr", closed || changed);
            _fake.Opens = _ => doc;
            if (!closed) _fake.Open.Add(doc);

            WebPdf.Write(_fake.App, path, Path.Combine(_folder, "web.pdf"));

            Assert.Contains("facade pdf.set_TextAsCurves(True)", _fake.Calls);
            Assert.Equal(changed ? 1 : 0, Unsaved.Save(_fake.App, _folder)["saved"].Count);
        }

        [Fact]
        public void Half_a_web_pdf_is_a_failure()
        {
            var path = Path.Combine(Directory.CreateDirectory(_folder).FullName, "web.pdf");
            _fake.Open.Add(_fake.Touchy("sign", _folder, "sign.cdr", false));
            _fake.Writes = _ => Encoding.ASCII.GetBytes("%PDF-1.7\n1 0 obj");
            var failed = Assert.Throws<IOException>(() => WebPdf.Write(_fake.App, null, path));
            Assert.Contains("did not finish '" + path + "'", failed.Message);
            Assert.False(File.Exists(path));
        }

        [Fact]
        public void A_page_is_drawn_whole_and_an_empty_one_says_so()
        {
            var doc = _fake.Doc;
            var path = Path.Combine(Directory.CreateDirectory(_folder).FullName, "page.png");
            void Write()
            {
                ExportTools.WriteRaster(doc, path, corel.cdrFilter.cdrPNG, corel.cdrExportRange.cdrCurrentPage, 100, 141, 72,
                    corel.cdrImageType.cdrRGBColorImage, corel.cdrAntiAliasingType.cdrNormalAntiAliasing, false, false, true,
                    true, corel.cdrCompressionType.cdrCompressionZIP);
            }
            Assert.Contains("The page is empty", Assert.Throws<InvalidOperationException>((Action)Write).Message);
            Assert.Contains("options.set_ExportArea(page area)", _fake.Calls);
            _fake.Shape(corel.cdrShapeType.cdrRectangleShape, 0, 0, 10, 10);
            Assert.Contains("Export produced no file", Assert.Throws<InvalidOperationException>((Action)Write).Message);
        }
    }
}
