using System;
using System.IO;
using CorelMcp.Config;

namespace CorelMcp.Host
{
    /// <summary>What the environment says of how the server works (README, "Settings").</summary>
    internal sealed class HostSettings
    {
        public const string BackgroundVariable = "CORELDRAW_MCP_BACKGROUND";
        public const string OwnerVariable = "CORELDRAW_MCP_OWNER";

        /// <summary>Folders file arguments must lie in; empty lets them lie anywhere.</summary>
        public string AllowedRoots = "";

        /// <summary>Tools the client neither sees nor may call.</summary>
        public string DisabledTools = "";

        /// <summary>Whether <c>run_code</c> is there.</summary>
        public bool Code = true;

        /// <summary>Whether this desktop is one no screen shows: the CorelDRAW on it is nobody's but the server's.</summary>
        public bool Background;

        /// <summary>Whether the CorelDRAW on that desktop ends with this server (<see cref="BackgroundDesk"/>).</summary>
        public bool Owner;

        /// <summary>The program that runs the server's work for it (the Opus app): it gets the tools meant for one.</summary>
        public bool Keeper;

        /// <summary>The longest one call may take.</summary>
        public TimeSpan Timeout = TimeSpan.FromMinutes(15);

        public static HostSettings FromEnvironment()
        {
            return From(Environment.GetEnvironmentVariable);
        }

        internal static HostSettings From(Func<string, string> read)
        {
            var settings = new HostSettings();
            settings.AllowedRoots = read("CORELDRAW_MCP_ALLOWED_ROOTS") ?? "";
            settings.DisabledTools = read("CORELDRAW_MCP_DISABLED_TOOLS") ?? "";
            settings.Background = Switch(read(BackgroundVariable), false);
            settings.Owner = settings.Background && Switch(read(OwnerVariable), false);
            settings.Code = Switch(read("CORELDRAW_MCP_CODE"), true);
            settings.Keeper = Switch(read("CORELDRAW_MCP_KEEPER"), false);
            int seconds;
            if (int.TryParse(read("CORELDRAW_MCP_TIMEOUT"), out seconds) && seconds > 0)
                settings.Timeout = TimeSpan.FromSeconds(seconds);
            return settings;
        }

        private static bool Switch(string value, bool otherwise)
        {
            if (string.IsNullOrWhiteSpace(value)) return otherwise;
            value = value.Trim().ToLowerInvariant();
            return value != "0" && value != "false" && value != "no" && value != "off";
        }

        /// <summary>The engine's own configuration, from these settings alone: no file is read or written.</summary>
        public AddonConfig ToEngine()
        {
            return new AddonConfig
            {
                AllowedRoots = AllowedRoots,
                DisabledTools = DisabledTools,
                CheckForUpdates = false,
                AutoStart = false
            };
        }

        /// <summary>
        /// Name this process's own log, unless the environment did, and clear out old ones. Call before anything
        /// is logged.
        /// </summary>
        public static void NameLog()
        {
            if (Environment.GetEnvironmentVariable(Log.PathVariable) != null) return;
            try
            {
                var folder = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CorelMcp", "logs");
                Directory.CreateDirectory(folder);
                var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
                var id = System.Diagnostics.Process.GetCurrentProcess().Id;
                Environment.SetEnvironmentVariable(Log.PathVariable, Path.Combine(folder, stamp + "-" + id + ".log"));
                Prune(folder, 20);
            }
            catch (Exception)
            {
                // The engine's log falls back to a file of its own.
            }
        }

        private static void Prune(string folder, int keep)
        {
            var logs = Directory.GetFiles(folder, "*.log");
            Array.Sort(logs, StringComparer.Ordinal);
            for (var i = 0; i < logs.Length - keep; i++)
            {
                try { File.Delete(logs[i]); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }
}
