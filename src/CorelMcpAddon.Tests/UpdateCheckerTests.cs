using System;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using CorelMcp.Json;
using CorelMcp.Updates;
using Xunit;

namespace CorelMcpAddon.Tests
{
    /// <summary>
    /// The network-free half of the updater: release parsing, asset choice, version comparison
    /// and the SHA-256 published in the release notes. The HTTP calls and the installer process
    /// are exercised by hand.
    /// </summary>
    public class UpdateCheckerTests
    {
        private const string Hash27 =
            "1111111111111111111111111111111111111111111111111111111111111111";
        private const string Hash27Ru =
            "2222222222222222222222222222222222222222222222222222222222222222";

        private static string ReleaseJson()
        {
            return "{" +
                   "\"tag_name\":\"v1.0.40\"," +
                   "\"html_url\":\"https://github.com/pefedotov/coreldraw_mcp/releases/tag/v1.0.40\"," +
                   "\"body\":\"SHA-256:\\n\\n```\\n" +
                   Hash27 + "  CorelMcpAddon-27.msi\\n" +
                   Hash27Ru + "  CorelMcpAddon-27-ru.msi\\n```\"," +
                   "\"assets\":[" +
                   "{\"name\":\"CorelMcpAddon-27.msi\",\"size\":123," +
                   "\"browser_download_url\":\"https://github.com/pefedotov/coreldraw_mcp/releases/download/v1.0.40/CorelMcpAddon-27.msi\"}," +
                   "{\"name\":\"CorelMcpAddon-27-ru.msi\",\"size\":456," +
                   "\"browser_download_url\":\"https://github.com/pefedotov/coreldraw_mcp/releases/download/v1.0.40/CorelMcpAddon-27-ru.msi\"}]" +
                   "}";
        }

        [Theory]
        [InlineData("v1.0.40", "1.0.39", true)]
        [InlineData("1.0.40", "1.0.39.0", true)]
        [InlineData("v1.0.39", "1.0.39", false)]
        [InlineData("v1.0.39", "1.0.39.0", false)]
        [InlineData("v1.0.38", "1.0.39", false)]
        [InlineData("v1.0.40.1", "1.0.40", true)]
        public void IsNewer_ComparesTagAndAssemblyVersions(string tag, string current, bool expected)
        {
            Assert.Equal(expected, UpdateChecker.IsNewer(tag, current));
        }

        [Fact]
        public void ParseVersion_NormalisesMissingPartsAndRejectsGarbage()
        {
            Assert.Equal(new Version(1, 0, 40, 0), UpdateChecker.ParseVersion("v1.0.40"));
            Assert.Equal(new Version(2, 3, 4, 9), UpdateChecker.ParseVersion("2.3.4.9"));
            Assert.Equal(new Version(0, 0, 0, 0), UpdateChecker.ParseVersion("nightly"));
        }

        [Fact]
        public void ParseRelease_PicksTheRussianPackageAndItsHash()
        {
            var info = UpdateChecker.ParseRelease(ReleaseJson(), "1.0.39", 27, "ru");

            Assert.NotNull(info);
            Assert.Equal("v1.0.40", info.Tag);
            Assert.Equal(new Version(1, 0, 40, 0), info.Version);
            Assert.Equal("CorelMcpAddon-27-ru.msi", info.AssetName);
            Assert.Equal(456, info.AssetSize);
            Assert.Equal(Hash27Ru, info.Sha256);
            Assert.Equal(
                "https://github.com/pefedotov/coreldraw_mcp/releases/download/v1.0.40/CorelMcpAddon-27-ru.msi",
                info.DownloadUrl);
            Assert.Equal(
                "https://github.com/pefedotov/coreldraw_mcp/releases/tag/v1.0.40",
                info.ReleaseUrl);
        }

        [Fact]
        public void ParseRelease_PicksTheNeutralPackageForOtherLanguages()
        {
            var info = UpdateChecker.ParseRelease(ReleaseJson(), "1.0.39", 27, "en");

            Assert.NotNull(info);
            Assert.Equal("CorelMcpAddon-27.msi", info.AssetName);
            Assert.Equal(Hash27, info.Sha256);
            Assert.Equal(123, info.AssetSize);
        }

        [Fact]
        public void ParseRelease_ReturnsNullWhenTheRunningVersionIsCurrentOrNewer()
        {
            Assert.Null(UpdateChecker.ParseRelease(ReleaseJson(), "1.0.40", 27, "en"));
            Assert.Null(UpdateChecker.ParseRelease(ReleaseJson(), "1.0.41", 27, "en"));
        }

        [Fact]
        public void ParseRelease_FailsWhenTheReleaseHasNoPackageForThisCorelDRAW()
        {
            var error = Assert.Throws<InvalidOperationException>(
                () => UpdateChecker.ParseRelease(ReleaseJson(), "1.0.39", 26, "en"));
            Assert.Contains("CorelDRAW 26", error.Message);
        }

        [Fact]
        public void ParseRelease_SurfacesAGitHubErrorMessage()
        {
            var error = Assert.Throws<InvalidOperationException>(
                () => UpdateChecker.ParseRelease("{\"message\":\"API rate limit exceeded\"}", "1.0.39", 27, "en"));
            Assert.Contains("rate limit", error.Message);
        }

        [Fact]
        public void SelectAsset_FallsBackToTheNeutralPackage()
        {
            var assets = JsonValue.Parse(
                "[{\"name\":\"CorelMcpAddon-27.msi\",\"browser_download_url\":\"u\"}]") as JsonArray;

            var asset = UpdateChecker.SelectAsset(assets, 27, "ru");

            Assert.NotNull(asset);
            Assert.Equal("CorelMcpAddon-27.msi", asset["name"].AsString());
        }

        [Fact]
        public void FindSha256_MatchesTheWholeAssetNameOnly()
        {
            var notes = "```\n" + Hash27 + "  CorelMcpAddon-27.msi\n```";

            Assert.Equal(Hash27, UpdateChecker.FindSha256(notes, "CorelMcpAddon-27.msi"));
            Assert.Null(UpdateChecker.FindSha256(notes, "CorelMcpAddon-27-ru.msi"));
            Assert.Null(UpdateChecker.FindSha256("no hashes here", "CorelMcpAddon-27.msi"));
        }

        [Fact]
        public void DescribeNetworkFailure_NamesTheFirewallWhenTheSocketIsAccessDenied()
        {
            var socket = new SocketException((int)SocketError.AccessDenied);
            var web = new WebException("Unable to connect to the remote server", socket);
            var http = new HttpRequestException("An error occurred while sending the request.", web);

            Assert.True(UpdateChecker.IsNetworkFailure(http));
            Assert.True(UpdateChecker.IsAccessDenied(http));

            var message = UpdateChecker.DescribeNetworkFailure(http);
            Assert.Contains("Firewall", message);
            Assert.Contains("CorelDRW.exe", message);
            Assert.Contains(UpdateChecker.ReleasesPage, message);
        }

        [Fact]
        public void DescribeNetworkFailure_KeepsTheReasonForOtherNetworkErrors()
        {
            var http = new HttpRequestException("no route to host");

            Assert.True(UpdateChecker.IsNetworkFailure(http));
            Assert.False(UpdateChecker.IsAccessDenied(http));

            var message = UpdateChecker.DescribeNetworkFailure(http);
            Assert.Contains("no route to host", message);
            Assert.Contains(UpdateChecker.ReleasesPage, message);
        }

        [Fact]
        public void IsNetworkFailure_IgnoresReleasePayloadErrors()
        {
            Assert.False(UpdateChecker.IsNetworkFailure(new InvalidOperationException("GitHub: 404")));
        }

        [Theory]
        [InlineData(@"C:\Program Files\Corel\CorelDRAW Graphics Suite\27\Programs64\Addons\CorelMcp", 27)]
        [InlineData(@"C:\Program Files\Corel\CorelDRAW Technical Suite\26\Programs64\Addons\CorelMcp", 26)]
        [InlineData(@"D:\Apps\Corel\27\Programs64\Addons\CorelMcp", 27)]
        [InlineData(@"C:\Elsewhere\CorelMcp", 0)]
        public void CorelMajorFromAddonPath_ReadsTheVersionFolder(string path, int expected)
        {
            Assert.Equal(expected, UpdateChecker.CorelMajorFromAddonPath(path));
        }
    }
}
