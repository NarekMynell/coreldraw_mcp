using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using CorelMcp.Config;
using CorelMcp.Json;
using CorelMcp.Tools;

namespace CorelMcp.Host
{
    /// <summary>
    /// An export is whole or isn't there. CorelDRAW writes it into a hidden folder beside the place it is meant for, under
    /// its own name (an SVG names the folder of its pictures after itself), and only a whole one goes from there to its
    /// place: half a DXF under yesterday's name would be cut, and yesterday's whole one would be gone.
    /// </summary>
    internal static class WholeExport
    {
        private static readonly string[] Tools = { "export", "export_pdf", "export_png", "export_svg", "export_dxf" };

        /// <summary>How long another program (a virus scanner) may hold a file that has just been written.</summary>
        internal static TimeSpan Patience = TimeSpan.FromSeconds(3);

        /// <summary>Stand before the engine's exports.</summary>
        public static void Follow(ToolRegistry registry)
        {
            foreach (var name in Tools)
            {
                ToolDescriptor tool;
                if (!registry.TryGet(name, out tool)) continue;
                var export = tool.Handler;
                tool.Handler = args => Run(export, args);
            }
        }

        private static JsonValue Run(Func<JsonObject, JsonValue> export, JsonObject args)
        {
            var path = PathPolicy.EnsureWritable(ToolArgs.String(args, "path"), "path");
            var name = Path.GetFileName(path);
            if (name.Length == 0 || Directory.Exists(path))
                throw new ToolArgumentException("'path' is a folder: '" + path + "'. Name the file in it too.");
            var folder = Path.GetDirectoryName(path).TrimEnd(Path.DirectorySeparatorChar);
            var aside = Path.Combine(folder + Path.DirectorySeparatorChar, ".corel-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            try
            {
                Directory.CreateDirectory(aside).Attributes |= FileAttributes.Hidden;
                var asked = new JsonObject();
                foreach (var one in args.Keys) asked[one] = args[one];
                asked["path"] = Path.Combine(aside, name);
                var said = export(asked);
                Place(aside, folder);
                if (said is JsonObject answer) answer["path"] = path;
                return said;
            }
            catch (Exception ex) when (ex.Message.Contains(aside))
            {
                throw new InvalidOperationException(ex.Message.Replace(aside, folder), ex);
            }
            finally
            {
                Clear(aside);
            }
        }

        /// <summary>Everything that was written goes to its place, over what is there.</summary>
        private static void Place(string aside, string folder)
        {
            foreach (var written in Directory.GetFiles(aside, "*", SearchOption.AllDirectories))
            {
                var place = PathPolicy.EnsureWritable(folder + written.Substring(aside.Length), "path");
                Directory.CreateDirectory(Path.GetDirectoryName(place));
                Move(written, place);
                PathPolicy.Wrote(place);
            }
        }

        private static void Move(string written, string place)
        {
            var asked = DateTime.UtcNow;
            while (!MoveFileEx(written, place, ReplaceExisting | WriteThrough))
            {
                var error = Marshal.GetLastWin32Error();
                if (DateTime.UtcNow - asked > Patience)
                    throw new IOException(
                        "'" + place + "' could not be written: " + new System.ComponentModel.Win32Exception(error).Message +
                        " (" + error + "). It may be read-only, or open in another program; what was there is as it was. " +
                        "Close it there, or export under another name.");
                Thread.Sleep(100);
            }
        }

        private static void Clear(string aside)
        {
            try { if (Directory.Exists(aside)) Directory.Delete(aside, true); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                Log.Warn("Could not clear '" + aside + "': " + ex.Message);
            }
        }

        private const int ReplaceExisting = 0x1;
        private const int WriteThrough = 0x8;

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool MoveFileEx(string from, string to, int flags);
    }
}
