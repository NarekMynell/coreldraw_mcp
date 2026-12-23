using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CorelMcp.Tools;

namespace CorelMcp.Config
{
    /// <summary>
    /// Enforces <see cref="AddonConfig.AllowedRoots"/> for tool arguments that carry a file path.
    /// The check is lexical: <see cref="Path.GetFullPath(string)"/> resolves "..", relative
    /// segments and mixed separators before the comparison, but symlinks and junctions are not
    /// followed. That keeps an agent from reading or writing outside the directories the user
    /// allowed; it is not a defence against a local attacker who already has the file rights of
    /// the CorelDRAW process.
    /// </summary>
    public static class PathPolicy
    {
        /// <summary>
        /// Canonicalise <paramref name="path"/> and, when AllowedRoots is set, require it to sit
        /// inside one of the roots. Throws <see cref="ToolArgumentException"/> — call this before
        /// <c>CorelBridge.Run</c> so the error reaches the tool-argument branch of the protocol
        /// layer instead of being wrapped as a COM failure.
        /// </summary>
        public static string EnsureAllowed(string path, string argumentName)
        {
            return EnsureAllowed(path, argumentName, AddonConfig.Current);
        }

        /// <summary>Same as the two-argument overload, against an explicit configuration.</summary>
        public static string EnsureAllowed(string path, string argumentName, AddonConfig config)
        {
            var name = string.IsNullOrEmpty(argumentName) ? "path" : argumentName;
            if (string.IsNullOrWhiteSpace(path))
                throw new ToolArgumentException("'" + name + "' is required.");

            string full;
            try
            {
                full = Path.GetFullPath(path.Trim().Trim('"'));
            }
            catch (Exception ex)
            {
                throw new ToolArgumentException("'" + name + "' is not a valid path: " + ex.Message);
            }

            if (config == null || config.AllowedRootNames().Length == 0) return full;

            // A list whose every entry is unreadable allows nothing.
            var roots = AllowedRoots(config);
            foreach (var root in roots)
            {
                if (IsInside(full, root)) return full;
            }

            throw new ToolArgumentException(
                "'" + name + "' is outside AllowedRoots: '" + full + "'. Allowed roots: " +
                string.Join(", ", roots) + ".");
        }

        /// <summary>The same for a file about to be written, which must not be one that stays as it is.</summary>
        public static string EnsureWritable(string path, string argumentName)
        {
            var full = EnsureAllowed(path, argumentName);
            var why = WhyKept(full);
            if (why != null)
                throw new ToolArgumentException(
                    "'" + argumentName + "' " + why + ": '" + full + "'. Write " + Elsewhere() + ".");
            return full;
        }

        /// <summary>
        /// Why the file at a path stays as it is, whatever is asked: it lies in one of
        /// <see cref="AddonConfig.ReadOnlyRoots"/>, or outside <see cref="AddonConfig.WorkFolder"/>, where it was before
        /// this work. Null when it may be written.
        /// </summary>
        public static string WhyKept(string path)
        {
            var config = AddonConfig.Current;
            if (config == null || string.IsNullOrEmpty(path)) return null;
            var full = Path.GetFullPath(path);
            if (config.ReadOnlyRoots != null && config.ReadOnlyRoots.Any(root => IsUnder(full, root)))
                return "is in a directory whose files stay as they are";
            if (IsOutside(full, config) && File.Exists(full) && !config.Written.Has(full))
                return "is a file from outside this work's directory, which stays as it is";
            return null;
        }

        /// <summary>A tool has written this file: from now on it is one of this work's, wherever it is.</summary>
        internal static void Wrote(string path)
        {
            var config = AddonConfig.Current;
            if (config == null) return;
            var full = Path.GetFullPath(path);
            if (IsOutside(full, config)) config.Written.Add(full);
        }

        private static bool IsOutside(string full, AddonConfig config)
        {
            return !string.IsNullOrEmpty(config.WorkFolder) && !IsUnder(full, config.WorkFolder);
        }

        /// <summary>Where to write instead, for whoever is told that a file stays as it is.</summary>
        internal static string Elsewhere()
        {
            var folder = AddonConfig.Current?.WorkFolder;
            return string.IsNullOrEmpty(folder) ? "in another one" : "in '" + folder + "'";
        }

        private static bool IsUnder(string full, string root)
        {
            return IsInside(full, Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar));
        }

        /// <summary>
        /// True when <paramref name="path"/> is <paramref name="root"/> itself or sits below it.
        /// The trailing separator in the prefix keeps "C:\out2" from matching the root "C:\out".
        /// </summary>
        internal static bool IsInside(string path, string root)
        {
            if (string.Equals(path, root, StringComparison.OrdinalIgnoreCase)) return true;
            return path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Canonical, separator-trimmed roots; blank and unparsable entries are dropped.</summary>
        private static string[] AllowedRoots(AddonConfig config)
        {
            var roots = new List<string>();
            foreach (var part in config.AllowedRootNames())
            {
                string root;
                try { root = Path.GetFullPath(part); }
                catch (Exception ex)
                {
                    Log.Warn("Ignoring AllowedRoots entry '" + part + "': " + ex.Message);
                    continue;
                }
                root = root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                if (root.Length > 0) roots.Add(root);
            }
            return roots.ToArray();
        }
    }
}
