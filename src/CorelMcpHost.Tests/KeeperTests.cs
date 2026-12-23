using System;
using System.IO;
using System.Linq;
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
            if (Directory.Exists(_folder)) Directory.Delete(_folder, true);
        }

        [Fact]
        public void A_changed_document_goes_into_its_file_and_a_new_one_into_the_folder()
        {
            Directory.CreateDirectory(_folder);
            File.WriteAllText(Path.Combine(_folder, "Untitled-1.cdr"), "somebody's");
            _fake.Open.Add(_fake.Document("sign", @"C:\work", "sign.cdr", ("get_Dirty", _ => true)));
            _fake.Open.Add(_fake.Document("kept", @"C:\work", "kept.cdr", ("get_Dirty", _ => false)));
            _fake.Open.Add(_fake.Document("fresh", "", "Untitled-1", ("get_Dirty", _ => true)));
            _fake.Open.Add(_fake.Document("client", @"C:\work", "client.dxf", ("get_Dirty", _ => true)));

            var said = Unsaved.Save(_fake.App, _folder);

            Assert.Equal(new[]
            {
                @"C:\work\sign.cdr", Path.Combine(_folder, "Untitled-1 (2).cdr"), Path.Combine(_folder, "client.cdr")
            }, ((JsonArray)said["saved"]).Select(one => one.AsString()));
            Assert.Equal(0, said["failed"].Count);
            Assert.Contains("sign.Save()", _fake.Calls);
            Assert.DoesNotContain("client.Save()", _fake.Calls);
            Assert.DoesNotContain(_fake.Calls, call => call.StartsWith("kept.Save"));
        }

        [Fact]
        public void One_that_cannot_be_saved_holds_up_no_other()
        {
            _fake.Open.Add(_fake.Document("locked", @"C:\work", "locked.cdr", ("get_Dirty", _ => true),
                ("Save", _ => { throw new InvalidOperationException("the file is read-only"); })));
            _fake.Open.Add(_fake.Document("sign", @"C:\work", "sign.cdr", ("get_Dirty", _ => true)));

            var said = Unsaved.Save(_fake.App, _folder);

            Assert.Equal(@"C:\work\sign.cdr", said["saved"][0].AsString());
            Assert.Equal("locked.cdr", said["failed"][0]["name"].AsString());
            Assert.Equal("the file is read-only", said["failed"][0]["error"].AsString());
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
                           settings.EncryptType + " [" + settings.OpenPassword + "] " + settings.PublishRange;
                    File.WriteAllText((string)given[0], "%PDF-");
                    return null;
                })));

            var said = WebPdf.Write(_fake.App, @"C:\work\SIGN.cdr", path);

            Assert.Equal("pdfRGB False True pdfEncryptTypeNone [] pdfWholeDocument", seen);
            Assert.Equal(corel.pdfColorMode.pdfCMYK, settings.ColorMode);
            Assert.True(settings.CropMarks);
            Assert.False(settings.TextAsCurves);
            Assert.Equal(corel.pdfEncryptionType.pdfEncryptTypeAES, settings.EncryptType);
            Assert.Equal("secret", settings.OpenPassword);
            Assert.Equal(corel.pdfExportRange.pdfSelection, settings.PublishRange);
            Assert.Contains("sign.set_Dirty(False)", _fake.Calls);
            Assert.Equal(path, said["pdf"].AsString());
            Assert.Equal(new[] { "Page 1", "Page 2" }, ((JsonArray)said["pages"]).Select(page => page["name"].AsString()));
            Assert.Equal(297, said["pages"][1]["height"].Value<double>());
        }

        [Fact]
        public void A_page_is_drawn_whole_and_an_empty_one_says_so()
        {
            var doc = _fake.Doc;
            var path = Path.Combine(Directory.CreateDirectory(_folder).FullName, "page.png");
            void Write()
            {
                ExportTools.WriteRaster(doc, path, corel.cdrFilter.cdrPNG, corel.cdrExportRange.cdrCurrentPage, 100, 141, 72,
                    corel.cdrAntiAliasingType.cdrNormalAntiAliasing, false, false, true, true,
                    corel.cdrCompressionType.cdrCompressionZIP);
            }
            Assert.Contains("The page is empty", Assert.Throws<InvalidOperationException>((Action)Write).Message);
            Assert.Contains("options.set_ExportArea(page area)", _fake.Calls);
            _fake.Shape(corel.cdrShapeType.cdrRectangleShape, 0, 0, 10, 10);
            Assert.Contains("Export produced no file", Assert.Throws<InvalidOperationException>((Action)Write).Message);
        }
    }
}
