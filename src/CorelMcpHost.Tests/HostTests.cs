using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using CorelMcp;
using CorelMcp.Config;
using CorelMcp.Host;
using CorelMcp.Json;
using CorelMcp.Tools;
using Xunit;

namespace CorelMcpHost.Tests
{
    [Collection("corel thread")] // the settings are one for the whole process
    public class HostTests
    {
        private static HostSettings Settings(params (string name, string value)[] given)
        {
            var values = given.ToDictionary(one => one.name, one => one.value);
            return HostSettings.From(name => values.TryGetValue(name, out var value) ? value : null);
        }

        [Fact]
        public void With_no_settings_it_is_open_visible_and_runs_code()
        {
            var settings = Settings();
            Assert.False(settings.Background);
            Assert.False(settings.Owner);
            Assert.False(settings.Keeper);
            Assert.True(settings.Code);
            Assert.Empty(settings.AllowedRoots);
            Assert.Null(settings.ToEngine().WorkFolder);
            Assert.EndsWith(@"\CorelMcp\unsaved", settings.Unsaved);
            Assert.False(settings.ToEngine().CheckForUpdates);
        }

        [Fact]
        public void The_environment_sets_it()
        {
            var settings = Settings(("CORELDRAW_MCP_BACKGROUND", "1"), ("CORELDRAW_MCP_CODE", "off"),
                ("CORELDRAW_MCP_ALLOWED_ROOTS", @"C:\a, b;c | C:\d"), ("CORELDRAW_MCP_TIMEOUT", "30"),
                ("CORELDRAW_MCP_UNSAVED", @"C:\work"), ("CORELDRAW_MCP_READ_ONLY", @"C:\d\sent"),
                ("CORELDRAW_MCP_FOLDER", @" C:\d\sign, 2 "));
            Assert.True(settings.Background);
            Assert.False(settings.Owner);
            Assert.False(settings.Code);
            Assert.Equal(new[] { @"C:\a, b;c", @"C:\d" }, settings.ToEngine().AllowedRootNames());
            Assert.Equal(new[] { @"C:\d\sent" }, settings.ToEngine().ReadOnlyRoots);
            Assert.Equal(@"C:\d\sign, 2", settings.ToEngine().WorkFolder);
            Assert.Equal(@"C:\work", settings.Unsaved);
            Assert.Equal(30, settings.Timeout.TotalSeconds);
        }

        [Theory]
        [InlineData("")]
        [InlineData(" ")]
        [InlineData("|")]
        [InlineData("work")]
        [InlineData("C:work")]
        [InlineData(@"\work")]
        [InlineData(@"C:\work|b")]
        [InlineData("C:\\work\u0001")]
        public void Folders_that_cannot_be_read_hold_the_server_back(string given)
        {
            foreach (var variable in new[]
                         { "CORELDRAW_MCP_ALLOWED_ROOTS", "CORELDRAW_MCP_READ_ONLY", "CORELDRAW_MCP_FOLDER" })
            {
                var refused = Assert.Throws<ArgumentException>(() => Settings((variable, given)));
                Assert.Contains(variable, refused.Message);
            }
        }

        [Theory]
        [InlineData("CORELDRAW_MCP_ALLOWED_ROOTS")]
        [InlineData("CORELDRAW_MCP_READ_ONLY")]
        [InlineData("coreldraw_mcp_folder")]
        public void One_that_is_there_and_empty_holds_the_program_itself_back(string variable)
        {
            var start = new ProcessStartInfo(typeof(HostSettings).Assembly.Location, "call server_status")
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true
            };
            start.EnvironmentVariables[variable] = "";
            using (var program = Process.Start(start))
            {
                var said = program.StandardError.ReadToEnd();
                Assert.True(program.WaitForExit(20000));
                Assert.Equal(1, program.ExitCode);
                Assert.Contains(variable.ToUpperInvariant() + " names no folder", said);
            }
        }

        [Fact]
        public void The_folder_of_the_work_is_one()
        {
            var refused = Assert.Throws<ArgumentException>(() => Settings(("CORELDRAW_MCP_FOLDER", @"C:\a|C:\b")));
            Assert.Contains("more than one", refused.Message);
        }

        [Fact]
        public void A_folder_with_a_comma_in_its_name_is_one_folder()
        {
            var engine = Settings(("CORELDRAW_MCP_ALLOWED_ROOTS", @"C:\Work\,x")).ToEngine();
            Assert.Equal(@"C:\Work\,x\a.cdr", PathPolicy.EnsureAllowed(@"C:\Work\,x\a.cdr", "path", engine));
            foreach (var outside in new[] { @"C:\Work\a.cdr", @"C:\Work\Sign\a.cdr", @"C:\Work\,x\..\a.cdr", @"C:\Work\,xy\a.cdr" })
                Assert.Throws<ToolArgumentException>(() => PathPolicy.EnsureAllowed(outside, "path", engine));
        }

        [Fact]
        public void Only_one_in_the_background_ends_its_CorelDRAW()
        {
            Assert.False(Settings(("CORELDRAW_MCP_OWNER", "1")).Owner);
            Assert.True(Settings(("CORELDRAW_MCP_OWNER", "1"), ("CORELDRAW_MCP_BACKGROUND", "1")).Owner);
        }

        [Theory]
        [InlineData("\"C:\\Program Files\\Corel\\CorelDRW.exe\" /Automation", @"C:\Program Files\Corel\CorelDRW.exe")]
        [InlineData("C:\\Corel Suite\\CorelDRW.exe /Automation", @"C:\Corel Suite\CorelDRW.exe")]
        [InlineData("", null)]
        [InlineData(null, null)]
        public void The_program_is_read_out_of_its_command_line(string command, string program)
        {
            Assert.Equal(program, CorelInstall.Program(command));
        }

        [Fact]
        public void Of_several_CorelDRAWs_it_is_the_one_the_server_was_built_for()
        {
            Assert.Equal("CorelDRAW.Application.26", CorelInstall.ProgIdOf(new Version(26, 0)));
            Assert.Equal("CorelDRAW.Application", CorelInstall.ProgIdOf(null));
        }

        [Fact]
        public void A_busy_CorelDRAW_is_asked_again_for_a_while()
        {
            Assert.Equal(100, MessageFilter.Wait(0, 2));
            Assert.Equal(500, MessageFilter.Wait(10000, 1));
            Assert.Equal(-1, MessageFilter.Wait(61000, 2));
            Assert.Equal(-1, MessageFilter.Wait(0, 0)); // not busy: a failure
        }

        [Fact]
        public void The_catalog_has_the_engines_tools_and_the_hosts()
        {
            HostContext.Settings = new HostSettings();
            var registry = ToolCatalog.Build();
            ToolListing.Shape(registry);
            var names = registry.List().Select(tool => tool.Name).ToArray();
            Assert.Contains("create_rectangle", names);
            Assert.Contains("run_code", names);
            Assert.Contains("search_api", names);
            Assert.DoesNotContain("end_coreldraw", names);
            Assert.Equal(ToolListing.Always.OrderBy(name => name, StringComparer.Ordinal),
                registry.List().Where(tool => tool.ToJson()["_meta"] != null).Select(tool => tool.Name));
        }

        [Fact]
        public void Code_can_be_left_out_and_a_keeper_has_its_own_tools()
        {
            try
            {
                HostContext.Settings = new HostSettings { Code = false, Keeper = true };
                var names = ToolCatalog.Build().List().Select(tool => tool.Name).ToArray();
                Assert.DoesNotContain("run_code", names);
                Assert.Contains("search_api", names);
                foreach (var name in new[] { "start_coreldraw", "save_documents", "export_web_pdf", "end_coreldraw" })
                    Assert.Contains(name, names);
            }
            finally
            {
                HostContext.Settings = new HostSettings();
            }
        }
    }

    /// <summary>Against the object model of the CorelDRAW installed here, which the build needs anyway.</summary>
    public class ApiIndexTests
    {
        private static readonly ApiIndex Api = ApiIndex.Installed.Value;

        [Fact]
        public void A_member_comes_with_its_line_and_the_constants_it_takes()
        {
            var said = Api.Search("Shape.CreateDropShadow");
            Assert.StartsWith("Shape: Effect CreateDropShadow(cdrDropShadowType Type = cdrDropShadowFlat", said);
            Assert.Contains("// Applies a dropshadow effect", said);
            Assert.Contains("cdrDropShadowType: cdrDropShadowFlat = 0", said);
        }

        [Fact]
        public void A_type_comes_whole_and_words_find_members()
        {
            Assert.Contains("Shape CreateRectangle2(double x, double y, double Width, double Height", Api.Search("layer"));
            Assert.Contains("cdrPDF = ", Api.Search("cdrFilter"));
            Assert.Contains("Text: Effect FitToPath(Shape Path)", Api.Search("fit text path"));
        }

        [Fact]
        public void The_export_filters_options_are_there()
        {
            Assert.Contains("dxfMillimeters = 3", Api.Search("dxf units"));
            var whole = Api.Search("DXFExport");
            Assert.Contains("f.Finish()", whole);
            Assert.Contains("DxfUnits Units { get; set; }", whole);
            Assert.Contains("DXFExport (", Api.Search("dxf"));
            Assert.Equal("3", Api.NumberOf("dxfMillimeters"));
            Assert.Null(Api.NumberOf("cdrPDF"));
        }

        [Fact]
        public void Words_may_be_in_the_plural_and_need_not_all_be_there()
        {
            Assert.Contains("Shape Weld(", Api.Search("weld shapes"));
            // what is named so, and then what has the word in its name
            Assert.Matches(@"^StyleFill: bool Overprint \{[^\n]*\n(.*\n)*Shape: bool OverprintFill \{", Api.Search("overprint"));
            Assert.EndsWith(" more match: use more exact words, or ask for a type.\n", Api.Search("weld"));
            Assert.DoesNotContain("more match", Api.Search("Shape.Fill"));
            Assert.DoesNotContain("more match", Api.Search("CreateDropShadow"));
            Assert.StartsWith("Nothing has all of these words; nearest:", Api.Search("weld quickly"));
            Assert.Contains("TextAsCurves", Api.Search("PDFVBASettings"));
        }

        [Fact]
        public void Nothing_found_says_so()
        {
            Assert.Contains("Nothing", Api.Search("qwertyuiop"));
            Assert.Contains("Give a type", Api.Search("  "));
        }

        [Fact]
        public void One_step_further_is_looked_for_in_what_is_a_things_own()
        {
            Assert.Equal("Curve.SubPaths", Api.Inside("Shape", "subpaths").First());
            Assert.Empty(Api.Inside("Shape", "ActiveDocument")); // everything leads to the program
            Assert.Empty(Api.Inside("Layer", "Bottom")); // and to what it is in
        }

        [Theory]
        [InlineData("Document", "PublishPDF", "PublishToPDF")]
        [InlineData("Shape", "Fil", "Fill")]
        [InlineData(null, "cdrPdf", "cdrPDF")]
        public void The_nearest_names_are_found(string type, string name, string meant)
        {
            Assert.Contains(meant, Api.Near(type, name));
        }
    }
}
