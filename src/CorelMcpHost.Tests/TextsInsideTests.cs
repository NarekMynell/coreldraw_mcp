using System;
using CorelMcp;
using CorelMcp.Host;
using CorelMcp.Json;
using Xunit;
using corel = Corel.Interop.VGCore;

namespace CorelMcpHost.Tests
{
    /// <summary>Texts lie in groups and in PowerClips too.</summary>
    [Collection("corel thread")]
    public sealed class TextsInsideTests
    {
        private readonly FakeCorel _fake = new FakeCorel();

        public TextsInsideTests(CorelThread thread)
        {
            thread.Use(_fake);
        }

        [Fact]
        public void Every_text_becomes_curves_also_in_a_group_and_in_a_clip()
        {
            var clip = _fake.Make<corel.PowerClip>("clip", ("get_Shapes", _ => Shapes("clipped", Text("in clip"))));
            var window = Group("inner", Text("in group"), _fake.Make<corel.Shape>("window",
                ("get_Type", _ => corel.cdrShapeType.cdrRectangleShape), ("get_PowerClip", _ => clip)));
            _fake.Shapes.Add(Text("on page"));
            _fake.Shapes.Add(Group("outer", window));
            HostContext.Settings = new HostSettings();
            Assert.True(ToolCatalog.Build().TryGet("convert_text_to_curves", out var tool));

            Assert.Equal(3, tool.Handler(new JsonObject())["converted"].Value<int>());

            foreach (var name in new[] { "on page", "in group", "in clip" })
                Assert.Contains(name + ".ConvertToCurves()", _fake.Calls);
        }

        private corel.Shape Text(string name)
        {
            return _fake.Make<corel.Shape>(name, ("get_Type", _ => corel.cdrShapeType.cdrTextShape));
        }

        private corel.Shape Group(string name, params corel.Shape[] inside)
        {
            return _fake.Make<corel.Shape>(name, ("get_Type", _ => corel.cdrShapeType.cdrGroupShape),
                ("get_Shapes", _ => Shapes(name, inside)));
        }

        private corel.Shapes Shapes(string name, params corel.Shape[] inside)
        {
            return _fake.Make<corel.Shapes>(name + " shapes", ("get_Count", _ => inside.Length),
                ("get_Item", given => inside[Convert.ToInt32(given[0]) - 1]));
        }
    }
}
