using System;
using System.Collections.Generic;
using System.Linq;
using CorelMcp;
using CorelMcp.Host;
using CorelMcp.Json;
using CorelMcp.Tools;
using Xunit;
using corel = Corel.Interop.VGCore;

namespace CorelMcpHost.Tests
{
    /// <summary>Texts lie in groups, in PowerClips and on the master page too.</summary>
    [Collection("corel thread")]
    public sealed class TextsInsideTests
    {
        private readonly FakeCorel _fake = new FakeCorel();

        public TextsInsideTests(CorelThread thread)
        {
            thread.Use(_fake);
        }

        [Fact]
        public void Every_text_becomes_curves_also_in_a_group_in_a_clip_and_on_the_master_page()
        {
            var clip = _fake.Make<corel.PowerClip>("clip", ("get_Shapes", _ => Shapes("clipped", Text("in clip"))));
            var window = Group("inner", Text("in group"), _fake.Make<corel.Shape>("window",
                ("get_Type", _ => corel.cdrShapeType.cdrRectangleShape), ("get_PowerClip", _ => clip)));
            _fake.Shapes.Add(Text("on page"));
            _fake.Shapes.Add(Group("outer", window));
            _fake.Master = _fake.Page("Master Page", 210, 297, Text("on every page"));
            HostContext.Settings = new HostSettings();
            Assert.True(ToolCatalog.Build().TryGet("convert_text_to_curves", out var tool));

            Assert.Equal(4, tool.Handler(new JsonObject())["converted"].Value<int>());

            foreach (var name in new[] { "on page", "in group", "in clip", "on every page" })
                Assert.Contains(name + ".ConvertToCurves()", _fake.Calls);
        }

        [Fact]
        public void Only_the_texts_among_the_chosen_shapes_become_curves()
        {
            _fake.Shapes.Add(Text("title"));
            _fake.Shapes.Add(Group("badge", Text("in badge"), Group("inner", Text("deeper"))));
            _fake.Shapes.Add(_fake.Make<corel.Shape>("plate", ("get_Name", _ => "plate"),
                ("get_Type", _ => corel.cdrShapeType.cdrRectangleShape)));
            _fake.Master = _fake.Page("Master Page", 210, 297, Text("on every page"));
            HostContext.Settings = new HostSettings();
            Assert.True(ToolCatalog.Build().TryGet("convert_text_to_curves", out var tool));
            IEnumerable<string> Curved(int texts, string asked)
            {
                _fake.Calls.Clear();
                Assert.Equal(texts, tool.Handler(JsonObject.Parse(asked))["converted"].Value<int>());
                return _fake.Calls.Where(one => one.EndsWith(".ConvertToCurves()")).Select(one => one.Split('.')[0]);
            }

            Assert.Equal(new[] { "in badge", "deeper" }, Curved(2, @"{""name"": ""badge""}"));
            Assert.Equal(new[] { "deeper" }, Curved(1, @"{""group"": ""badge"", ""name"": ""inner""}"));
            Assert.Equal(new[] { "title" }, Curved(1, @"{""indices"": [1, 3]}"));
            Assert.Equal(new[] { "title", "in badge", "deeper" }, Curved(3, @"{""layer"": ""Layer 1"", ""all"": true}"));

            _fake.Calls.Clear();
            string Refused(string asked) => Assert.Throws<ToolArgumentException>(
                () => tool.Handler(JsonObject.Parse(asked))).Message;
            Assert.Equal("There is no text among the chosen shapes.", Refused(@"{""name"": ""plate""}"));
            Assert.Contains("only say where to look", Refused(@"{""layer"": ""Layer 1""}"));
            Assert.DoesNotContain(_fake.Calls, one => one.EndsWith(".ConvertToCurves()"));
        }

        private corel.Shape Text(string name)
        {
            return _fake.Make<corel.Shape>(name, ("get_Name", _ => name),
                ("get_Type", _ => corel.cdrShapeType.cdrTextShape));
        }

        private corel.Shape Group(string name, params corel.Shape[] inside)
        {
            return _fake.Make<corel.Shape>(name, ("get_Name", _ => name),
                ("get_Type", _ => corel.cdrShapeType.cdrGroupShape),
                ("get_Shapes", _ => Shapes(name, inside)));
        }

        private corel.Shapes Shapes(string name, params corel.Shape[] inside)
        {
            return _fake.Make<corel.Shapes>(name + " shapes", ("get_Count", _ => inside.Length),
                ("get_Item", given => inside[Convert.ToInt32(given[0]) - 1]));
        }
    }
}
