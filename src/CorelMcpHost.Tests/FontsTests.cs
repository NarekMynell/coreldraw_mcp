using System;
using System.Diagnostics;
using System.Linq;
using CorelMcp;
using CorelMcp.Host;
using CorelMcp.Json;
using CorelMcp.Tools;
using Xunit;

namespace CorelMcpHost.Tests
{
    /// <summary>Asked of the fonts every Windows has: Arial has Armenian letters, Impact and Webdings have none.</summary>
    [Collection("corel thread")]
    public sealed class FontsTests
    {
        private const string Text = "Բարի գալուստ";

        private readonly FakeCorel _fake = new FakeCorel();
        private readonly ToolRegistry _registry;

        public FontsTests(CorelThread thread)
        {
            thread.Use(_fake);
            HostContext.Settings = new HostSettings();
            _registry = ToolCatalog.Build();
            Fonts.Watch(_registry);
            Notes.Take();
        }

        [Fact]
        public void Only_the_fonts_with_every_letter_of_the_text_are_listed()
        {
            var all = Names(Call("list_fonts"));
            Assert.Contains("Arial", all);
            Assert.Contains("Impact", all);
            Assert.DoesNotContain(all, name => name.StartsWith("@"));
            var armenian = Names(Call("list_fonts", ("text", Text)));
            Assert.Contains("Arial", armenian);
            Assert.DoesNotContain("Impact", armenian);
            Assert.True(armenian.Length < all.Length);
        }

        [Fact]
        public void One_asked_for_by_name_says_which_letters_it_lacks()
        {
            var said = Call("list_fonts", ("text", "Aբg ա"), ("contains", "impact"));
            Assert.Equal(0, said["count"].Value<int>());
            Assert.Equal("Impact", said["lacking"][0]["font"].AsString());
            Assert.Equal("բա", said["lacking"][0]["lacks"].AsString());
        }

        [Fact]
        public void All_of_them_are_asked_in_a_moment()
        {
            var clock = Stopwatch.StartNew();
            Call("list_fonts", ("text", Text));
            Assert.InRange(clock.ElapsedMilliseconds, 0, 2000);
        }

        [Theory]
        [InlineData("Arial", Text, null)]
        [InlineData("Impact", "Sale", null)]
        [InlineData("Impact", "Aբ", "\"Impact\" lacks these letters of the text: բ.")]
        [InlineData("No Such Font", "Sale", "Windows has no font \"No Such Font\"")]
        public void A_text_set_in_a_font_without_its_letters_is_told_of(string font, string text, string note)
        {
            Call("create_text", ("text", text), ("font", font), ("x", "0"), ("y", "0"));
            var notes = Notes.Take();
            if (note == null) Assert.Empty(notes);
            else Assert.StartsWith(note, Assert.Single(notes));
        }

        [Fact]
        public void With_no_font_named_the_one_it_got_is_looked_at()
        {
            Call("create_text", ("text", Text), ("x", "0"), ("y", "0"));
            Assert.Empty(Notes.Take());
            _fake.UsualFont = "Impact";
            Call("create_text", ("text", Text), ("x", "0"), ("y", "0"));
            Assert.StartsWith("\"Impact\" lacks these letters", Assert.Single(Notes.Take()));
        }

        private JsonObject Call(string tool, params (string name, string value)[] given)
        {
            var args = new JsonObject();
            foreach (var one in given) args[one.name] = one.value;
            Assert.True(_registry.TryGet(tool, out var found));
            return (JsonObject)found.Handler(args);
        }

        private static string[] Names(JsonObject said)
        {
            return ((JsonArray)said["fonts"]).Select(one => one.AsString()).ToArray();
        }
    }
}
