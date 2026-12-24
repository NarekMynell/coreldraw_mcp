using System;
using System.Collections.Generic;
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
    /// <summary>What a print shop asks of a PDF or a picture, and the document's own settings left as they were.</summary>
    [Collection("corel thread")]
    public sealed class PrintingTests : IDisposable
    {
        private readonly FakeCorel _fake = new FakeCorel(false);
        private readonly string _folder = Path.Combine(Path.GetTempPath(), "CorelMcpTests-" + Guid.NewGuid().ToString("N"));
        private readonly ToolRegistry _registry = ToolCatalog.Build();
        private readonly corel.PDFVBASettings _settings;
        private corel.cdrUnit _unit = corel.cdrUnit.cdrMillimeter;
        private string _published;

        public PrintingTests(CorelThread thread)
        {
            thread.Use(_fake);
            HostContext.Settings = new HostSettings();
            Directory.CreateDirectory(_folder);
            _settings = Settings();
            _fake.Open.Add(Document(_settings));
        }

        public void Dispose()
        {
            Directory.Delete(_folder, true);
        }

        [Fact]
        public void A_pdf_for_print_has_what_was_asked_and_the_document_keeps_its_own()
        {
            _settings.ColorMode = corel.pdfColorMode.pdfRGB;
            _settings.TextAsCurves = false;
            _settings.Bleed = 20000;
            _settings.ColorResolution = 72;
            _settings.pdfVersion = corel.pdfVersion.pdfVersion13;

            Publish(("colors", "CMYK"), ("bleed", 3), ("cropMarks", true), ("textAsCurves", true), ("dpi", 300), ("standard", "x4"));

            Assert.Equal("pdfCMYK bleed True 30000 marks True curves True 300 300 True pdfVersionPDFX4 pdfCurrentPage", _published);
            Assert.Equal("pdfRGB bleed False 20000 marks False curves False 72 0 False pdfVersion13 pdfWholeDocument", Now());
        }

        [Fact]
        public void What_is_not_named_stays_as_the_document_has_it()
        {
            _settings.ColorMode = corel.pdfColorMode.pdfNative;
            Publish(("range", "all"));
            Assert.Equal("pdfNative bleed False 0 marks False curves False 0 0 False pdfVersion12 pdfWholeDocument", _published);
        }

        [Theory]
        [InlineData(corel.cdrUnit.cdrInch, 0.125, 31750)]
        [InlineData(corel.cdrUnit.cdrCentimeter, 0.5, 50000)]
        public void A_bleed_is_in_the_documents_unit(corel.cdrUnit unit, double bleed, int tenths)
        {
            _unit = unit;
            Publish(("bleed", bleed));
            Assert.Contains(" bleed True " + tenths + " ", _published);
        }

        [Fact]
        public void No_bleed_turns_the_documents_own_off()
        {
            _settings.IncludeBleed = true;
            _settings.Bleed = 20000;
            Publish(("bleed", 0));
            Assert.Contains(" bleed False ", _published);
            Assert.True(_settings.IncludeBleed);
        }

        [Fact]
        public void One_setting_this_coreldraw_does_not_take_publishes_nothing()
        {
            _fake.Open.Clear();
            var settings = Settings(("get_ColorMode", _ => corel.pdfColorMode.pdfRGB)); // whatever it is given
            settings.CropMarks = false;
            _fake.Open.Add(Document(settings));
            var failed = Assert.Throws<InvalidOperationException>(() => Publish(("cropMarks", true), ("colors", "cmyk")));
            Assert.Contains("does not take the PDF setting ColorMode = pdfCMYK: it stays pdfRGB", failed.Message);
            Assert.Null(_published);
            Assert.False(settings.CropMarks);
        }

        [Theory]
        [InlineData("colors", "pantone", "'colors' must be one of native, rgb, cmyk, gray.")]
        [InlineData("standard", "a1", "'standard' must be one of x1a, x3, x4.")]
        [InlineData("dpi", "9", "'dpi' must be between 18 and 2400.")]
        [InlineData("bleed", "-1", "'bleed' must be between 0 and 1 m.")]
        public void What_it_does_not_know_is_refused_with_what_it_does(string argument, string value, string message)
        {
            Assert.Equal(message, Assert.Throws<ToolArgumentException>(() => Publish((argument, value))).Message);
            Assert.Null(_published);
        }

        // ------------------------------------------------------------ pictures

        [Theory]
        [InlineData("tiff", "cmyk", corel.cdrImageType.cdrCMYKColorImage)]
        [InlineData("jpg", "gray", corel.cdrImageType.cdrGrayscaleImage)]
        [InlineData("png", null, corel.cdrImageType.cdrRGBColorImage)]
        [InlineData("tif", "bw", corel.cdrImageType.cdrBlackAndWhiteImage)]
        public void A_picture_is_in_the_colours_asked_for(string format, string colors, corel.cdrImageType type)
        {
            Picture(format, colors);
            Assert.Contains("options.set_ImageType(" + type + ")", _fake.Calls);
        }

        [Fact]
        public void A_format_that_holds_no_such_colours_says_which_do()
        {
            Assert.Equal("A png file holds no cmyk colours; tiff, tif, jpg, jpeg, psd do.",
                Assert.Throws<ToolArgumentException>(() => Picture("png", "cmyk")).Message);
            Assert.Contains("'colors' of a picture must be one of rgb, cmyk, gray, bw",
                Assert.Throws<ToolArgumentException>(() => Picture("png", "spot")).Message);
        }

        // ------------------------------------------------------------ the web's PDF

        [Theory]
        [InlineData(210, 297, 200, 406)] // A4
        [InlineData(6000, 3000, 23, 23)] // a banner: 16 megapixels in all
        [InlineData(20000, 6000, 18, 18)]
        public void The_webs_pictures_are_as_fine_as_a_phone_can_hold(double width, double height, int dots, int mono)
        {
            var page = _fake.Make<corel.Page>("page", ("get_SizeWidth", _ => width), ("get_SizeHeight", _ => height));
            _fake.Open.Clear();
            _fake.Open.Add(Document(_settings, ("get_Pages", _ => _fake.Make<corel.Pages>("pages",
                ("get_Count", __ => 1), ("get_Item", __ => page)))));

            WebPdf.Write(_fake.App, null, Path.Combine(_folder, "web.pdf"));

            Assert.Contains("pdf.set_ColorResolution(" + dots + ")", _fake.Calls);
            Assert.Contains("pdf.set_MonoResolution(" + mono + ")", _fake.Calls);
        }

        private void Publish(params (string name, JsonValue value)[] given)
        {
            Assert.True(_registry.TryGet("export_pdf", out var tool));
            var args = new JsonObject { ["path"] = Path.Combine(_folder, "print.pdf") };
            foreach (var one in given) args[one.name] = one.value;
            tool.Handler(args);
        }

        private void Picture(string format, string colors)
        {
            Assert.True(_registry.TryGet("export", out var tool));
            var args = new JsonObject { ["path"] = Path.Combine(_folder, "sign." + format), ["format"] = format, ["dpi"] = 96 };
            if (colors != null) args["colors"] = colors;
            tool.Handler(args);
        }

        private string Now()
        {
            var it = (corel.PDFVBASettings)_fake.Open[0].PDFSettings;
            return it.ColorMode + " bleed " + it.IncludeBleed + " " + it.Bleed + " marks " + it.CropMarks + " curves " +
                   it.TextAsCurves + " " + it.ColorResolution + " " + it.GrayResolution + " " + it.DownsampleColor + " " +
                   it.pdfVersion + " " + it.PublishRange;
        }

        private corel.PDFVBASettings Settings(params (string member, Func<object[], object> answer)[] answers)
        {
            return _fake.Make<corel.PDFVBASettings>("pdf", answers);
        }

        private corel.Document Document(corel.PDFVBASettings settings, params (string, Func<object[], object>)[] answers)
        {
            object Write(object[] given)
            {
                if (given.Length == 1) _published = Now();
                File.WriteAllBytes((string)given[0], _fake.Writes((string)given[0]));
                return null;
            }
            return _fake.Document("doc", _folder, "sign.cdr", new (string, Func<object[], object>)[]
            {
                ("get_PDFSettings", _ => settings), ("PublishToPDF", Write), ("Export", Write), ("get_Unit", _ => _unit),
                ("get_ActivePage", _ => _fake.Doc.ActivePage), ("get_Pages", _ => _fake.Doc.Pages)
            }.Concat(answers).ToArray());
        }
    }
}
