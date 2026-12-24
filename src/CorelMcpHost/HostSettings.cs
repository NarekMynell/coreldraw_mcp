using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using CorelMcp.Config;

namespace CorelMcp.Host
{
    /// <summary>What the environment says of how the server works (README, "Settings").</summary>
    internal sealed class HostSettings
    {
        public const string BackgroundVariable = "CORELDRAW_MCP_BACKGROUND";
        public const string OwnerVariable = "CORELDRAW_MCP_OWNER";
        /// <summary>Folders file arguments must lie in; none lets them lie anywhere.</summary>
        public string[] AllowedRoots = new string[0];

        /// <summary>Folders whose files the tools read and never write (what a client sent).</summary>
        public string[] ReadOnly = new string[0];

        /// <summary>The folder of the work: a file that is there already outside it is never written over.</summary>
        public string Folder;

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

        /// <summary>Where what is not saved goes when the CorelDRAW ends with this server.</summary>
        public string Unsaved = LocalFolder("unsaved");

        /// <summary>
        /// What windows said that CorelDRAW showed as it started and that a person has seen since: one that comes all the
        /// same tells of something and asks nothing (how many days are left of a trial).
        /// </summary>
        public HashSet<string> Notices = new HashSet<string>();

        /// <summary>The longest one call may take.</summary>
        public TimeSpan Timeout = TimeSpan.FromMinutes(15);

        public static HostSettings FromEnvironment()
        {
            // Asked for one by one, a variable that is there and empty may pass for one that isn't.
            var given = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (DictionaryEntry one in Environment.GetEnvironmentVariables()) given[(string)one.Key] = (string)one.Value;
            return From(name => given.TryGetValue(name, out var value) ? value : null);
        }

        internal static HostSettings From(Func<string, string> read)
        {
            var settings = new HostSettings();
            settings.AllowedRoots = Folders(read, "CORELDRAW_MCP_ALLOWED_ROOTS");
            settings.ReadOnly = Folders(read, "CORELDRAW_MCP_READ_ONLY");
            settings.Folder = Folders(read, "CORELDRAW_MCP_FOLDER", one: true).SingleOrDefault();
            settings.DisabledTools = read("CORELDRAW_MCP_DISABLED_TOOLS") ?? "";
            settings.Background = Switch(read(BackgroundVariable), false);
            settings.Owner = settings.Background && Switch(read(OwnerVariable), false);
            settings.Code = Switch(read("CORELDRAW_MCP_CODE"), true);
            settings.Keeper = Switch(read("CORELDRAW_MCP_KEEPER"), false);
            foreach (var notice in (read("CORELDRAW_MCP_NOTICES") ?? "").Split('\n'))
                if (!string.IsNullOrWhiteSpace(notice)) settings.Notices.Add(Plain(notice));
            var unsaved = read("CORELDRAW_MCP_UNSAVED");
            if (!string.IsNullOrWhiteSpace(unsaved)) settings.Unsaved = unsaved;
            int seconds;
            if (int.TryParse(read("CORELDRAW_MCP_TIMEOUT"), out seconds) && seconds > 0)
                settings.Timeout = TimeSpan.FromSeconds(seconds);
            return settings;
        }

        /// <summary>
        /// The folders of a list, '|' between them: the one of the usual separators that no path can hold. A list that
        /// can't be read holds the server back, an empty one too, for without one every file on the PC is within reach.
        /// </summary>
        private static string[] Folders(Func<string, string> read, string variable, bool one = false)
        {
            var value = read(variable);
            if (value == null) return new string[0];
            var folders = value.Split('|').Select(folder => folder.Trim()).Where(folder => folder.Length > 0).ToArray();
            if (folders.Length == 0) throw new ArgumentException(variable + " names no folder: name one, or leave it out.");
            if (one && folders.Length > 1) throw new ArgumentException(variable + " names more than one folder.");
            foreach (var folder in folders)
                if (!IsWhole(folder))
                    throw new ArgumentException(variable + ": '" + folder + "' is not the full path of a folder.");
            return folders;
        }

        /// <summary>Whether a path means the same whatever folder the server runs in.</summary>
        private static bool IsWhole(string path)
        {
            try { return (Path.GetPathRoot(path) ?? "").Length > 2 && Path.GetFullPath(path).Length > 0; }
            catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException || ex is PathTooLongException)
            {
                return false;
            }
        }

        /// <summary>Where the list of what a work's sessions wrote outside its folder is: a file for each folder.</summary>
        internal static string WrittenOf(string folder)
        {
            folder = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar).ToUpperInvariant();
            using (var hash = SHA256.Create())
            {
                var of = BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(folder)), 0, 12).Replace("-", "");
                return Path.Combine(LocalFolder("written"), of + ".txt");
            }
        }

        /// <summary>A window's words without what changes from day to day: a number is one, whatever it is.</summary>
        internal static string Plain(string text)
        {
            var plain = Regex.Replace(Regex.Replace(text, "[0-9]+", "0"), @"\s+", " ").Trim().ToUpperInvariant();
            return plain.Length > 400 ? plain.Substring(0, 400) : plain; // a long one is cut, and not always at one place
        }

        private static string LocalFolder(string name)
        {
            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CorelMcp", name);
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
                AllowedRootList = AllowedRoots,
                ReadOnlyRoots = ReadOnly,
                WorkFolder = Folder,
                Written = new WrittenFiles(Folder == null ? null : WrittenOf(Folder)),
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
                var folder = LocalFolder("logs");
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
