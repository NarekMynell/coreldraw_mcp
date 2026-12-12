using System;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using CorelMcp.Json;

namespace CorelMcp.Updates
{
    /// <summary>The newer release the add-on offers to install.</summary>
    public sealed class UpdateInfo
    {
        public string Tag;
        public Version Version;
        public string ReleaseUrl;
        public string Notes;
        public string AssetName;
        public string DownloadUrl;
        public long AssetSize;

        /// <summary>SHA-256 published in the release notes for this asset, or null.</summary>
        public string Sha256;
    }

    /// <summary>
    /// Reads the latest GitHub release for this repository and downloads the MSI that matches the
    /// running CorelDRAW release and the user's UI language. Free of WPF and COM so the parsing can
    /// be unit-tested; the UI layer owns the consent dialog and the installer process.
    /// </summary>
    public static class UpdateChecker
    {
        public const string LatestReleaseApi =
            "https://api.github.com/repos/pefedotov/coreldraw_mcp/releases/latest";

        public const string ReleaseDownloadPrefix =
            "https://github.com/pefedotov/coreldraw_mcp/releases/download/";

        public const string ReleasesPage =
            "https://github.com/pefedotov/coreldraw_mcp/releases";

        static UpdateChecker()
        {
            // .NET Framework defaults can be older than GitHub allows; ask for TLS 1.2 explicitly.
            try { ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12; } catch { }
        }

        /// <summary>
        /// Ask GitHub for the latest release. Returns null when the running version is the latest
        /// (or newer), and throws when the release cannot be read or has no MSI for this CorelDRAW.
        /// </summary>
        public static async Task<UpdateInfo> CheckAsync(string currentVersion, int corelMajor,
            string culture, CancellationToken token)
        {
            string json;
            using (var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) })
            {
                http.DefaultRequestHeaders.UserAgent.ParseAdd("coreldraw-mcp/" + (currentVersion ?? "0"));
                http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
                try
                {
                    using (var response = await http.GetAsync(LatestReleaseApi, token).ConfigureAwait(false))
                    {
                        response.EnsureSuccessStatusCode();
                        json = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                    }
                }
                catch (Exception ex) when (IsNetworkFailure(ex))
                {
                    throw new InvalidOperationException(DescribeNetworkFailure(ex), ex);
                }
            }
            return ParseRelease(json, currentVersion, corelMajor, culture);
        }

        /// <summary>True for failures to reach GitHub, as opposed to a malformed release payload.</summary>
        public static bool IsNetworkFailure(Exception exception)
        {
            return exception is HttpRequestException || exception is WebException ||
                   exception is SocketException || exception is TaskCanceledException;
        }

        /// <summary>
        /// A failure message that names the actual obstacle. Windows Firewall can block outbound
        /// connections per executable; CorelDRAW is covered by such a rule on some machines, and
        /// the raw "error occurred while sending the request" hides it.
        /// </summary>
        public static string DescribeNetworkFailure(Exception exception)
        {
            if (IsAccessDenied(exception))
                return "Windows Firewall blocks CorelDRAW's connection to GitHub. Allow " +
                       "CorelDRW.exe outbound access, or download the installer manually from " +
                       ReleasesPage + ".";

            return "Could not reach GitHub (" + exception.Message + "). Check the internet " +
                   "connection or proxy, or download the installer manually from " +
                   ReleasesPage + ".";
        }

        /// <summary>WSAEACCES anywhere in the exception chain (HttpRequestException -> WebException -> SocketException).</summary>
        public static bool IsAccessDenied(Exception exception)
        {
            for (var current = exception; current != null; current = current.InnerException)
            {
                var socket = current as SocketException;
                if (socket != null &&
                    (socket.SocketErrorCode == SocketError.AccessDenied || socket.ErrorCode == 10013))
                    return true;
            }
            return false;
        }

        /// <summary>Parse a release payload. Public and network-free for the unit tests.</summary>
        public static UpdateInfo ParseRelease(string json, string currentVersion, int corelMajor, string culture)
        {
            var root = JsonValue.Parse(json) as JsonObject;
            if (root == null) throw new InvalidOperationException("GitHub returned an unexpected response.");

            var message = root["message"];
            if (message != null && message.Type == JsonType.String)
                throw new InvalidOperationException("GitHub: " + message.AsString());

            var tag = Text(root["tag_name"]);
            if (string.IsNullOrEmpty(tag)) throw new InvalidOperationException("The latest release has no tag.");
            if (!IsNewer(tag, currentVersion)) return null;

            var assets = root["assets"] as JsonArray;
            if (assets == null) throw new InvalidOperationException("The latest release has no assets.");

            var asset = SelectAsset(assets, corelMajor, culture);
            if (asset == null)
                throw new InvalidOperationException(
                    "Release " + tag + " has no MSI for CorelDRAW " + corelMajor + ".");

            var notes = Text(root["body"]);
            var name = Text(asset["name"]);
            return new UpdateInfo
            {
                Tag = tag,
                Version = ParseVersion(tag),
                ReleaseUrl = Text(root["html_url"]),
                Notes = notes,
                AssetName = name,
                DownloadUrl = Text(asset["browser_download_url"]),
                AssetSize = Number(asset["size"]),
                Sha256 = FindSha256(notes, name)
            };
        }

        /// <summary>
        /// Pick the package for this CorelDRAW release. A Russian UI asks for the -ru package; when
        /// that asset does not exist the neutral one is used.
        /// </summary>
        public static JsonObject SelectAsset(JsonArray assets, int corelMajor, string culture)
        {
            var suffix = string.Equals(culture, "ru", StringComparison.OrdinalIgnoreCase) ? "-ru" : "";
            var wanted = "CorelMcpAddon-" + corelMajor + suffix + ".msi";
            var fallbackName = "CorelMcpAddon-" + corelMajor + ".msi";
            JsonObject fallback = null;

            foreach (var item in assets)
            {
                var asset = item as JsonObject;
                if (asset == null) continue;
                var name = Text(asset["name"]);
                if (string.Equals(name, wanted, StringComparison.OrdinalIgnoreCase)) return asset;
                if (string.Equals(name, fallbackName, StringComparison.OrdinalIgnoreCase)) fallback = asset;
            }
            return fallback;
        }

        /// <summary>True when the release tag names a version newer than the running assembly.</summary>
        public static bool IsNewer(string tag, string currentVersion)
        {
            return ParseVersion(tag) > ParseVersion(currentVersion);
        }

        /// <summary>
        /// Turn "v1.0.40" or "1.0.40.0" into a four-part Version so a tag without a revision does
        /// not compare as older than an assembly version that has one.
        /// </summary>
        public static Version ParseVersion(string value)
        {
            var match = Regex.Match(value ?? string.Empty, @"(\d+)\.(\d+)(?:\.(\d+))?(?:\.(\d+))?");
            if (!match.Success) return new Version(0, 0, 0, 0);

            var major = int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
            var minor = int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture);
            var patch = match.Groups[3].Success
                ? int.Parse(match.Groups[3].Value, CultureInfo.InvariantCulture)
                : 0;
            var revision = match.Groups[4].Success
                ? int.Parse(match.Groups[4].Value, CultureInfo.InvariantCulture)
                : 0;
            return new Version(major, minor, patch, revision);
        }

        /// <summary>Pull this asset's SHA-256 out of the release notes, when they publish one.</summary>
        public static string FindSha256(string notes, string assetName)
        {
            if (string.IsNullOrEmpty(notes) || string.IsNullOrEmpty(assetName)) return null;

            var pattern = @"(?im)^\s*([0-9a-f]{64})\s+" + Regex.Escape(assetName) + @"\s*$";
            var match = Regex.Match(notes, pattern);
            return match.Success ? match.Groups[1].Value.ToLowerInvariant() : null;
        }

        /// <summary>
        /// The CorelDRAW release number from the installed add-on path, e.g.
        /// ...\CorelDRAW Graphics Suite\27\Programs64\Addons\CorelMcp -> 27. 0 when unknown.
        /// </summary>
        public static int CorelMajorFromAddonPath(string addonDirectory)
        {
            var match = Regex.Match(addonDirectory ?? string.Empty,
                @"[\\/](\d{2})[\\/]Programs64[\\/]Addons[\\/]", RegexOptions.IgnoreCase);
            if (!match.Success) return 0;
            int major;
            return int.TryParse(match.Groups[1].Value, NumberStyles.Integer,
                CultureInfo.InvariantCulture, out major) ? major : 0;
        }

        /// <summary>Download an asset, reporting progress from 0 to 1.</summary>
        public static async Task DownloadAsync(string url, string path, IProgress<double> progress,
            CancellationToken token)
        {
            if (!url.StartsWith(ReleaseDownloadPrefix, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Refusing to download an update from an unexpected URL.");

            using (var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) })
            {
                http.DefaultRequestHeaders.UserAgent.ParseAdd("coreldraw-mcp-updater");
                using (var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, token)
                    .ConfigureAwait(false))
                {
                    response.EnsureSuccessStatusCode();
                    var total = response.Content.Headers.ContentLength ?? -1;

                    using (var input = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                    using (var output = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None))
                    {
                        var buffer = new byte[81920];
                        long read = 0;
                        int count;
                        while ((count = await input.ReadAsync(buffer, 0, buffer.Length, token)
                            .ConfigureAwait(false)) > 0)
                        {
                            await output.WriteAsync(buffer, 0, count, token).ConfigureAwait(false);
                            read += count;
                            if (total > 0 && progress != null) progress.Report((double)read / total);
                        }
                    }
                }
            }
        }

        /// <summary>Lower-case hex SHA-256 of a file.</summary>
        public static string ComputeSha256(string path)
        {
            using (var sha = SHA256.Create())
            using (var stream = File.OpenRead(path))
            {
                var hash = sha.ComputeHash(stream);
                var text = new StringBuilder(hash.Length * 2);
                foreach (var value in hash) text.Append(value.ToString("x2", CultureInfo.InvariantCulture));
                return text.ToString();
            }
        }

        private static string Text(JsonValue value)
        {
            return value == null || value.Type == JsonType.Null ? null : value.AsString();
        }

        private static long Number(JsonValue value)
        {
            if (value == null || value.Type == JsonType.Null) return 0;
            try { return (long)value.Value<double>(); } catch { return 0; }
        }
    }
}
