using System;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using CorelMcp.Config;
using CorelMcp.Corel;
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
        /// <summary>The tools that export, and what each writes; null: the call names it.</summary>
        private static readonly (string tool, string format)[] Tools =
        {
            ("export", null), ("export_pdf", "pdf"), ("export_png", "png"), ("export_svg", "svg"), ("export_dxf", "dxf")
        };

        /// <summary>After how long a hidden folder is one that nobody writes into any more.</summary>
        private static readonly TimeSpan Left = TimeSpan.FromDays(1);

        private static readonly Regex Aside = new Regex("^\\.corel-[0-9a-f]{8}$");

        /// <summary>Stand before the engine's exports.</summary>
        public static void Follow(ToolRegistry registry)
        {
            foreach (var one in Tools)
            {
                ToolDescriptor tool;
                if (!registry.TryGet(one.tool, out tool)) continue;
                var export = tool.Handler;
                tool.Handler = args => Run(export, args, one.format ?? ToolArgs.String(args, "format", ""));
            }

            // A copy for an older version is an export too; the document's own file CorelDRAW saves itself.
            ToolDescriptor saveAs;
            if (!registry.TryGet("save_document_as", out saveAs)) return;
            var save = saveAs.Handler;
            saveAs.Handler = args =>
            {
                if (string.IsNullOrEmpty(ToolArgs.String(args, "version", null))) return save(args);
                var path = PathPolicy.EnsureWritable(ToolArgs.String(args, "path"), "path");
                CorelBridge.Run(() => DocumentTools.NotOpen(CorelBridge.Application, path));
                return Run(save, args, "cdr");
            };
        }

        private static JsonValue Run(Func<JsonObject, JsonValue> export, JsonObject args, string format)
        {
            var path = PathPolicy.EnsureWritable(ToolArgs.String(args, "path"), "path");
            var name = Path.GetFileName(path);
            if (name.Length == 0 || Directory.Exists(path))
                throw new ToolArgumentException("'path' is a folder: '" + path + "'. Name the file in it too.");
            var folder = Path.GetDirectoryName(path).TrimEnd(Path.DirectorySeparatorChar);
            var root = folder + Path.DirectorySeparatorChar;
            ClearLeft(root);
            var aside = Path.Combine(root, ".corel-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            try
            {
                Directory.CreateDirectory(aside).Attributes |= FileAttributes.Hidden;
                var asked = new JsonObject();
                foreach (var one in args.Keys) asked[one] = args[one];
                asked["path"] = Path.Combine(aside, name);
                JsonValue said = null;
                Make(Path.Combine(aside, name), format, () => said = export(asked));
                Place(aside, folder, name);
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

        /// <summary>
        /// Have a file written, and fail when it isn't whole. Where the file itself can't tell, a window that came up
        /// meanwhile and was closed is taken for the news that it broke off.
        /// </summary>
        internal static void Make(string file, string format, Action write)
        {
            DialogWatch.Closed = null;
            write();
            var asked = DialogWatch.Closed;
            if (WholeFile.Is(file, format.Trim().TrimStart('.')) ?? asked == null) return;
            Try("clear", file, () => File.Delete(file));
            throw new IOException(
                "CorelDRAW did not finish '" + file + "'" + (asked == null ? "" : " (it asked \"" + asked + "\")") +
                ", and half an export is not kept. The disk may be full.");
        }

        /// <summary>
        /// Everything that was written goes to its place, over what is there, or nothing does: every place is looked at
        /// before the first is taken, and the file that was asked for goes last, when what it names is there.
        /// </summary>
        private static void Place(string aside, string folder, string asked)
        {
            var last = Path.Combine(aside, asked);
            var all = Directory.GetFiles(aside, "*", SearchOption.AllDirectories)
                .OrderBy(file => string.Equals(file, last, StringComparison.OrdinalIgnoreCase))
                .Select(file => (file, place: PathPolicy.EnsureWritable(folder + file.Substring(aside.Length), "path")))
                .ToArray();
            foreach (var one in all) Into(one.place, () => Free(one.place));
            foreach (var one in all)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(one.place));
                Into(one.place, () => Move(one.file, one.place));
                PathPolicy.Wrote(one.place);
            }
        }

        /// <summary>A step into a place, as soon as no other program holds the file there; one held for good is told.</summary>
        private static void Into(string place, Action step)
        {
            try
            {
                WholeFile.Patiently(() => { step(); return true; });
            }
            catch (Exception ex) when (WholeFile.IsHeld(ex))
            {
                throw new IOException(
                    "'" + place + "' could not be written: " + ex.Message.TrimEnd('.') + ". It may be read-only, or open " +
                    "in another program; what was there is as it was. Close it there, or export under another name.", ex);
            }
        }

        /// <summary>Fails while the file at a place, if there is one, can't be written over.</summary>
        private static void Free(string place)
        {
            if (File.Exists(place))
                using (new FileStream(place, FileMode.Open, FileAccess.ReadWrite, FileShare.Delete)) { }
        }

        private static void Move(string written, string place)
        {
            if (!MoveFileEx(written, place, ReplaceExisting | WriteThrough)) throw new Win32Exception();
        }

        /// <summary>What exports have left here whose server was ended on their way.</summary>
        private static void ClearLeft(string root)
        {
            if (!Directory.Exists(root)) return;
            Try("look for what is left in", root, () =>
            {
                foreach (var left in new DirectoryInfo(root).GetDirectories(".corel-*"))
                    if (Aside.IsMatch(left.Name) && left.Attributes.HasFlag(FileAttributes.Hidden) &&
                        DateTime.UtcNow - left.LastWriteTimeUtc > Left) Clear(left.FullName);
            });
        }

        private static void Clear(string aside)
        {
            Try("clear", aside, () => { if (Directory.Exists(aside)) Directory.Delete(aside, true); });
        }

        private static void Try(string what, string where, Action step)
        {
            try { step(); }
            catch (Exception ex) when (WholeFile.IsHeld(ex))
            {
                Log.Warn("Could not " + what + " '" + where + "': " + ex.Message);
            }
        }

        private const int ReplaceExisting = 0x1;
        private const int WriteThrough = 0x8;

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool MoveFileEx(string from, string to, int flags);
    }
}
