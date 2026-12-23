using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace CorelMcp.Tools
{
    /// <summary>
    /// Whether CorelDRAW wrote the whole of a file. That it broke off (a full disk) it says in a window and to no caller,
    /// so the file itself is asked: whether it ends as a whole one of its format does.
    /// </summary>
    internal static class WholeFile
    {
        /// <summary>What a whole one has at its end. The other formats have nothing that could be looked for.</summary>
        private static readonly Dictionary<string, string[]> Ends =
            new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
            {
                { "cdr", new[] { "PK\u0005\u0006" } }, // a drawing is a ZIP, and the directory of a ZIP is written last
                { "dxf", new[] { "EOF" } },
                { "pdf", new[] { "%%EOF" } },
                { "svg", new[] { "</svg>", "<\0/\0s\0v\0g\0>" } }, // CorelDRAW writes it in UTF-16 too
                { "png", new[] { "IEND" } },
                { "jpg", new[] { "\u00FF\u00D9" } },
                { "jpeg", new[] { "\u00FF\u00D9" } }
            };

        /// <summary>How long another program (a virus scanner) may hold a file that has just been written.</summary>
        internal static TimeSpan Patience = TimeSpan.FromSeconds(3);

        /// <summary>Null when nothing can tell: the format has no end of its own, or nobody may read the file.</summary>
        public static bool? Is(string file, string format)
        {
            string[] ends;
            if (!Ends.TryGetValue(format, out ends)) return null;
            try
            {
                var last = Patiently(() => Last(file));
                return ends.Any(last.Contains);
            }
            catch (Exception ex) when (IsHeld(ex))
            {
                Log.Warn("Could not look whether '" + file + "' is whole: " + ex.Message);
                return null;
            }
        }

        /// <summary>The last of a file, a letter for each byte.</summary>
        private static string Last(string file)
        {
            using (var from = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                from.Seek(-Math.Min(from.Length, 1024), SeekOrigin.End);
                using (var reader = new StreamReader(from, Encoding.GetEncoding(28591), false)) return reader.ReadToEnd();
            }
        }

        /// <summary>Take a step as soon as no other program holds the file.</summary>
        public static T Patiently<T>(Func<T> step)
        {
            var watch = Stopwatch.StartNew();
            while (true)
            {
                try { return step(); }
                catch (Exception ex) when (IsHeld(ex) && watch.Elapsed < Patience) { Thread.Sleep(100); }
            }
        }

        public static bool IsHeld(Exception failure)
        {
            return failure is IOException || failure is UnauthorizedAccessException || failure is Win32Exception;
        }
    }
}
