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
    [Collection("corel thread")]
    public sealed class DxfExportTests : IDisposable
    {
        private readonly FakeCorel _fake = new FakeCorel();
        private readonly string _path = Path.Combine(Path.GetTempPath(), "CorelMcpTests-" + Guid.NewGuid().ToString("N") + ".dxf");
        private readonly ToolDescriptor _tool;

        public DxfExportTests(CorelThread thread)
        {
            thread.Use(_fake);
            HostContext.Settings = new HostSettings();
            var registry = ToolCatalog.Build();
            DxfExport.Follow(registry);
            Assert.True(registry.TryGet("export_dxf", out _tool));
        }

        public void Dispose()
        {
            File.Delete(_path);
        }

        [Fact]
        public void It_is_written_in_millimetres_with_text_as_curves()
        {
            var filter = new DxfFilter(_path);
            Answer("ExportEx", _ => filter);
            var said = Export();
            Assert.Equal("Units 3, Version 1, TextAsCurves True, Finish", string.Join(", ", filter.Told));
            Assert.Equal("mm", said["unit"].AsString());
            Assert.Equal("2000", said["version"].AsString());
            Assert.Null(said["note"]);
            Assert.Contains(_fake.Calls, call => call.StartsWith("written.ExportEx(" + _path + ", cdrDXF, cdrCurrentPage"));
        }

        [Fact]
        public void What_the_call_names_is_what_it_gets()
        {
            var filter = new DxfFilter(_path);
            Answer("ExportEx", _ => filter);
            Export(("unit", "in"), ("version", "2018"), ("textAsCurves", false), ("range", "all"));
            Assert.Equal("Units 0, Version 23, TextAsCurves False, Finish", string.Join(", ", filter.Told));
            Assert.Contains(_fake.Calls, call => call.Contains("cdrDXF, cdrAllPages"));
        }

        [Theory]
        [InlineData("unit", "feet", "'unit' must be one of mm, cm, m, in.")]
        [InlineData("version", "1999", "'version' must be one of 14, 2000, 2004, 2007, 2010, 2013, 2018.")]
        public void A_name_it_does_not_know_is_refused_with_those_it_does(string argument, string value, string message)
        {
            var refused = Assert.Throws<ToolArgumentException>(() => Export((argument, value)));
            Assert.Equal(message, refused.Message);
        }

        [Fact]
        public void When_the_options_are_refused_the_file_is_written_all_the_same_and_the_answer_says_so()
        {
            Answer("ExportEx", _ => { throw new InvalidOperationException("no such filter"); });
            Answer("Export", _ => { File.WriteAllText(_path, "plain"); return null; });
            var said = Export();
            Assert.Equal("plain", File.ReadAllText(_path));
            Assert.Null(said["unit"]);
            Assert.Contains("no such filter", said["note"].AsString());
            Assert.Contains("measure the file", said["note"].AsString());
        }

        [Fact]
        public void Half_a_file_never_passes_for_a_whole_one()
        {
            var filter = new DxfFilter(_path, "the disk is full");
            Answer("ExportEx", _ => filter);
            Assert.ThrowsAny<Exception>(() => Export());

            Answer("Export", _ => { File.WriteAllText(_path, "plain"); return null; });
            var said = Export();
            Assert.Equal("plain", File.ReadAllText(_path));
            Assert.Contains("the disk is full", said["note"].AsString());
        }

        [Fact]
        public void No_file_at_all_is_a_failure()
        {
            Assert.Throws<InvalidOperationException>(() => Export());
        }

        private JsonObject Export(params (string name, object value)[] given)
        {
            var args = new JsonObject { ["path"] = _path };
            foreach (var one in given)
                args[one.name] = one.value is bool on ? (JsonValue)on : (string)one.value;
            return (JsonObject)_tool.Handler(args);
        }

        /// <summary>The open document answers this call so.</summary>
        private void Answer(string member, Func<object[], object> answer)
        {
            _answers = _answers.Concat(new[] { (member, answer) }).ToArray();
            _fake.Open.Clear();
            _fake.Open.Add(_fake.Document("written", "", "Untitled-1", _answers));
        }

        private (string, Func<object[], object>)[] _answers = new (string, Func<object[], object>)[0];

        /// <summary>CorelDRAW's DXF filter, as far as it matters: options of its own, and a file once it is finished.</summary>
        public sealed class DxfFilter : corel.ExportFilter
        {
            public readonly System.Collections.Generic.List<string> Told = new System.Collections.Generic.List<string>();
            private readonly string _path;
            private readonly string _failure;

            public DxfFilter(string path, string failure = null)
            {
                _path = path;
                _failure = failure;
            }

            public int Units { set { Told.Add("Units " + value); } }
            public int Version { set { Told.Add("Version " + value); } }
            public bool TextAsCurves { set { Told.Add("TextAsCurves " + value); } }

            public void Finish()
            {
                Told.Add("Finish");
                File.WriteAllText(_path, "0\nEOF\n");
                if (_failure != null) throw new IOException(_failure);
            }

            public void Reset() { }
            public bool HasDialog { get { return false; } }
            public bool ShowDialog(int hWnd) { return false; }
            public string ExternalSettings { get { return ""; } }
        }
    }
}
