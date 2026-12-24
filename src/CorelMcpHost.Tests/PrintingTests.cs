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
        private string _dots;
        private string _spots;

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
        [InlineData(null, "cmyk", "True False pdfSpotAsSpot")]
        [InlineData(true, null, "True False pdfSpotAsSpot")]
        [InlineData(false, null, "False True pdfSpotAsCMYK")]
        [InlineData(false, "RGB", "False True pdfSpotAsRGB")]
        [InlineData(false, "gray", "False True pdfSpotAsGray")]
        public void Spot_colours_stay_inks_of_their_own_unless_they_are_to_be_mixed(bool? stay, string colors, string spots)
        {
            _settings.ConvertSpotColors = stay != false; // the document has it the other way round
            _settings.OutputSpotColorsAs = corel.pdfSpotType.pdfSpotAsGray;
            Publish(new (string, JsonValue)[] { ("spotColors", stay == null ? null : (JsonValue)stay.Value), ("colors", colors) }
                .Where(one => one.Item2 != null && one.Item2.Type != JsonType.Null).ToArray());
            Assert.Equal(spots, _spots);
            Assert.Equal((stay != false, corel.pdfSpotType.pdfSpotAsGray), (_settings.ConvertSpotColors, _settings.OutputSpotColorsAs));
        }

        [Fact]
        public void One_that_does_not_take_a_setting_for_spot_colours_publishes_without_it()
        {
            _fake.Open.Clear();
            _fake.Open.Add(Document(Settings(("set_OutputSpotColorsAs", _ => throw new ArgumentException("not in this one")),
                ("get_OutputSpotColorsAs", _ => corel.pdfSpotType.pdfSpotAsCMYK))));
            Publish(("bleed", 3));
            Assert.Equal("True False pdfSpotAsCMYK", _spots); // what came of it is seen in the file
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

        [Fact]
        public void What_a_standard_changes_along_is_set_back_too()
        {
            // Setting one sets others, there and back.
            var version = corel.pdfVersion.pdfVersion13;
            var colors = corel.pdfColorMode.pdfRGB;
            var fonts = false;
            void Changes()
            {
                colors = corel.pdfColorMode.pdfCMYK;
                fonts = true;
            }
            _fake.Open.Clear();
            _fake.Open.Add(Document(Settings(
                ("get_pdfVersion", _ => version),
                ("set_pdfVersion", given => { version = (corel.pdfVersion)given[0]; Changes(); return null; }),
                ("get_ColorMode", _ => colors), ("set_ColorMode", given => colors = (corel.pdfColorMode)given[0]),
                ("get_EmbedFonts", _ => fonts), ("set_EmbedFonts", given => fonts = (bool)given[0]),
                ("get_Startup", _ => throw new InvalidOperationException("no answer")))));

            Publish(("standard", "x1a"));

            Assert.Contains("pdfCMYK", _published);
            Assert.Contains("pdfVersionPDFX1a", _published);
            Assert.Equal((corel.pdfVersion.pdfVersion13, corel.pdfColorMode.pdfRGB, false), (version, colors, fonts));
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
        [InlineData(210, 297, 200, "200 200 406")] // A4, with a picture on it
        [InlineData(6000, 3000, 2000, "23 23 23")] // a banner: 16 megapixels in all
        [InlineData(20000, 6000, 2000, "9 9 9")] // a whole facade
        [InlineData(210, 297, 5000, "20 20 20")] // a picture that goes on far beyond its page
        public void The_webs_pictures_are_as_fine_as_a_phone_can_hold(double width, double height, double picture, string dots)
        {
            Web(_settings, width, height, picture);
            Assert.Equal((dots, "False True pdfSpotAsRGB"), (_dots, _spots)); // a screen has no inks
        }

        [Fact]
        public void A_picture_counts_wherever_it_lies_in_what_goes_out()
        {
            corel.Shape Large() => _fake.Shape(corel.cdrShapeType.cdrBitmapShape, 0, 0, 5000, 5000);
            corel.Page Page(params corel.Shape[] shapes) => _fake.Page("Page 1", 210, 297, shapes);
            string Dots(corel.Page page, corel.Page master = null)
            {
                _fake.Master = master ?? _fake.Page("Master Page", 9000, 9000); // no page's size, only that of new ones
                Web(_settings, page);
                return _dots;
            }
            Assert.Equal("200 200 406", Dots(Page(_fake.Rectangle(0, 0, 5000, 5000))));
            foreach (var queries in new[] { true, false }) // some CorelDRAW may not know the question for its frames
            {
                _fake.Queries = queries;
                Assert.Equal("20 20 20", Dots(Page(_fake.Rectangle(0, 0, 9, 9), _fake.Frame(Large()))));
                Assert.Equal("20 20 20", Dots(Page(_fake.Group(_fake.Group(_fake.Frame(_fake.Group(_fake.Frame(Large()))))))));
                Assert.Equal("20 20 20", Dots(Page(), _fake.Page("Master Page", 210, 297, _fake.Frame(Large()))));
            }
            // What isn't printed isn't in the file.
            Assert.Equal("200 200 406", Dots(_fake.Page("Page 1", 210, 297, new[] { _fake.Layer("Layer 1", true, false, Large()) })));
        }

        [Fact]
        public void One_that_takes_no_coarser_pictures_gives_the_coarsest_it_does()
        {
            var fine = 300;
            Web(Settings(("get_ColorResolution", _ => fine), ("set_ColorResolution", given =>
            {
                if ((int)given[0] < 18) throw new ArgumentException("out of range");
                return fine = (int)given[0];
            })), 20000, 6000, 2000);
            Assert.Equal("18 9 9", _dots);
            Assert.Equal(300, fine);
        }

        private void Web(corel.PDFVBASettings settings, double width, double height, double picture)
        {
            Web(settings, _fake.Page("Page 1", width, height, _fake.Rectangle(0, 0, 90000, 90000),
                _fake.Shape(corel.cdrShapeType.cdrBitmapShape, 0, 0, picture, picture)));
        }

        private void Web(corel.PDFVBASettings settings, corel.Page page)
        {
            _fake.Open.Clear();
            _fake.Open.Add(Document(settings, ("get_Pages", _ => _fake.Make<corel.Pages>("pages",
                ("get_Count", __ => 1), ("get_Item", __ => page)))));
            WebPdf.Write(_fake.App, null, Path.Combine(_folder, "web.pdf"));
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
                if (given.Length == 1)
                {
                    _published = Now();
                    _dots = settings.ColorResolution + " " + settings.GrayResolution + " " + settings.MonoResolution;
                    _spots = settings.SpotColors + " " + settings.ConvertSpotColors + " " + settings.OutputSpotColorsAs;
                }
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
