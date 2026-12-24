using CorelMcp.Json;
using CorelMcp.Tools;
using Xunit;

namespace CorelMcpAddon.Tests
{
    /// <summary>Argument validation for <c>preview</c>; no CorelDRAW and no COM.</summary>
    public class PreviewToolsTests
    {
        [Fact]
        public void DefaultsArePagePngInline()
        {
            var options = PreviewTools.ParseOptions(new JsonObject());

            Assert.Equal("page", options.Range);
            Assert.Equal(1200, options.MaxSize);
            Assert.Equal("png", options.Format);
            Assert.Equal("image/png", options.MimeType);
            Assert.True(options.Inline);
            Assert.False(options.Refresh);
            Assert.False(options.HasSelector);
        }

        [Fact]
        public void JpgIsNormalisedToJpeg()
        {
            var args = new JsonObject { ["range"] = "selection", ["format"] = "jpg" };
            args["indices"] = new JsonArray(new JsonValue[] { 1 });

            var options = PreviewTools.ParseOptions(args);

            Assert.Equal("jpeg", options.Format);
            Assert.Equal("image/jpeg", options.MimeType);
            Assert.True(options.HasSelector);
        }

        [Fact]
        public void AllRangeIsRejected()
        {
            var args = new JsonObject { ["range"] = "all" };
            Assert.Throws<ToolArgumentException>(() => PreviewTools.ParseOptions(args));
        }

        [Fact]
        public void SelectorWithPageRangeIsRejected()
        {
            var args = new JsonObject { ["name"] = "Title", ["range"] = "page" };
            Assert.Throws<ToolArgumentException>(() => PreviewTools.ParseOptions(args));
        }

        [Theory]
        [InlineData("name")]
        [InlineData("layer")]
        [InlineData("type")]
        public void A_selector_alone_is_what_is_looked_at(string argument)
        {
            var options = PreviewTools.ParseOptions(new JsonObject { [argument] = "text" });
            Assert.Equal("selection", options.Range);
            Assert.True(options.HasSelector);
        }

        [Fact]
        public void FalseAllIsNotASelector()
        {
            var args = new JsonObject { ["all"] = false };
            Assert.False(PreviewTools.ParseOptions(args).HasSelector);
        }

        [Theory]
        [InlineData(199)]
        [InlineData(2401)]
        public void MaxSizeOutsideTheRangeIsRejected(int maxSize)
        {
            var args = new JsonObject { ["maxSize"] = maxSize };
            Assert.Throws<ToolArgumentException>(() => PreviewTools.ParseOptions(args));
        }

        [Theory]
        [InlineData(200)]
        [InlineData(2400)]
        public void MaxSizeAtTheLimitsIsAccepted(int maxSize)
        {
            var args = new JsonObject { ["maxSize"] = maxSize };
            Assert.Equal(maxSize, PreviewTools.ParseOptions(args).MaxSize);
        }

        [Fact]
        public void UnsupportedFormatIsRejected()
        {
            var args = new JsonObject { ["format"] = "gif" };
            Assert.Throws<ToolArgumentException>(() => PreviewTools.ParseOptions(args));
        }

        [Fact]
        public void GroupIsRejectedForSelection()
        {
            var args = new JsonObject { ["range"] = "selection", ["group"] = "Logo" };
            var error = Assert.Throws<ToolArgumentException>(() => PreviewTools.ParseOptions(args));
            Assert.Contains("group", error.Message);
        }

        [Fact]
        public void SelectionWithoutSelectorUsesTheCurrentSelection()
        {
            var args = new JsonObject { ["range"] = "selection" };
            var options = PreviewTools.ParseOptions(args);

            Assert.Equal("selection", options.Range);
            Assert.False(options.HasSelector);
        }

        [Fact]
        public void ReadsInlineAndRefresh()
        {
            var args = new JsonObject { ["inline"] = false, ["refresh"] = true };
            var options = PreviewTools.ParseOptions(args);

            Assert.False(options.Inline);
            Assert.True(options.Refresh);
        }
    }
}
