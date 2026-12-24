using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using CorelMcp.Corel;
using corel = Corel.Interop.VGCore;

namespace CorelMcp.Tools
{
    /// <summary>
    /// Which version of CorelDRAW a drawing's file is for: an older one opens no newer one's file. The file itself says
    /// it, before CorelDRAW opens it and after CorelDRAW has written it.
    /// </summary>
    internal static class CdrVersion
    {
        /// <summary>What people call the versions; CorelDRAW 2023 writes the files of 24 as 2022 does.</summary>
        private static readonly (string name, int version)[] Names =
        {
            ("X3", 13), ("X4", 14), ("X5", 15), ("X6", 16), ("X7", 17), ("X8", 18), ("2017", 19), ("2018", 20),
            ("2019", 21), ("2020", 22), ("2021", 23), ("2022", 24), ("2023", 24), ("2024", 25), ("2025", 26), ("2026", 27)
        };

        /// <summary>The oldest CorelDRAW still writes for.</summary>
        private const int Oldest = 5;

        /// <summary>"17 (X7)", as people and CorelDRAW say it.</summary>
        public static string Name(int version)
        {
            var name = Names.FirstOrDefault(one => one.version == version).name;
            return version + (name == null ? "" : " (" + name + ")");
        }

        /// <summary>A version as a call names it: X7, 17 or 2020; one this CorelDRAW can write.</summary>
        public static int Parse(string said, int own)
        {
            var text = said.Trim();
            int version;
            if (!int.TryParse(text, out version) || version > 1000)
                version = Names.FirstOrDefault(one => string.Equals(one.name, text, StringComparison.OrdinalIgnoreCase)).version;
            if (version < Oldest || version > own)
                throw new ToolArgumentException(
                    "'version' must be a CorelDRAW up to this one, " + Name(own) + ": X4 to X8, a year from 2017 on, or " +
                    "its number (17 is X7).");
            return version;
        }

        /// <summary>The version whose file a document is, when that is older than the CorelDRAW it is open in.</summary>
        public static int? Older(corel.Document doc)
        {
            if (!DocumentTools.HasItsFile(doc)) return null;
            var version = Of(doc.FullFileName);
            return version < CorelJson.SafeInt(() => CorelBridge.Application.VersionMajor) ? version : null;
        }

        /// <summary>The version a file is for; null when it doesn't say so, or isn't there.</summary>
        public static int? Of(string path)
        {
            try
            {
                using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    var head = First(file);
                    if (Encoding.ASCII.GetString(head, 0, Math.Min(4, head.Length)) == "RIFF") return Said(head);
                    file.Position = 0;
                    // Since X4 the same lies in a ZIP.
                    using (var zip = new ZipArchive(file, ZipArchiveMode.Read))
                    {
                        var root = zip.Entries.FirstOrDefault(one =>
                            string.Equals(one.FullName, "content/root.dat", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(one.FullName, "content/riffData.cdr", StringComparison.OrdinalIgnoreCase));
                        if (root == null) return null;
                        using (var content = root.Open()) return Said(First(content));
                    }
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException ||
                                       ex is ArgumentException || ex is NotSupportedException)
            {
                return null;
            }
        }

        private static byte[] First(Stream from)
        {
            var bytes = new byte[256];
            var got = 0;
            for (int more; got < bytes.Length && (more = from.Read(bytes, got, bytes.Length - got)) > 0;) got += more;
            Array.Resize(ref bytes, got);
            return bytes;
        }

        /// <summary>
        /// After "RIFF", a length and the kind come pieces: a name, a length, what it holds. "vrsn" is among the first,
        /// 1700 for X7; since X6 what it holds stands after a place and a length of its own.
        /// </summary>
        private static int? Said(byte[] head)
        {
            for (var at = 12; at + 8 <= head.Length;)
            {
                var length = BitConverter.ToInt32(head, at + 4);
                if (Encoding.ASCII.GetString(head, at, 4) == "vrsn")
                {
                    var value = at + (length > 2 ? 16 : 8);
                    var version = value + 2 <= head.Length ? BitConverter.ToUInt16(head, value) / 100 : 0;
                    return version > 0 && version < 100 ? version : (int?)null;
                }
                if (length < 0 || length > head.Length) return null;
                at += 8 + length + length % 2;
            }
            return null;
        }
    }
}
