using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace CorelMcp.Config
{
    /// <summary>
    /// The files the tools have written outside the directory of the work, so that they may write them again. A host may
    /// name a file to keep the list in: then the work's next session knows them too, each for as long as it is as the
    /// tools left it. What somebody else has changed since is theirs.
    /// </summary>
    internal sealed class WrittenFiles
    {
        /// <summary>How far a file server may round the time it keeps of a file.</summary>
        private static readonly long Rounding = TimeSpan.FromSeconds(2).Ticks;

        private readonly HashSet<string> _now = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        private readonly Dictionary<string, (long time, long length)> _earlier =
            new Dictionary<string, (long, long)>(StringComparer.OrdinalIgnoreCase);

        private readonly string _list;

        /// <summary>A line of the list is a file's time, its length and its path; the last one of a path counts.</summary>
        public WrittenFiles(string list = null)
        {
            _list = list;
            if (list == null || !File.Exists(list)) return;
            Quietly(() =>
            {
                foreach (var line in File.ReadAllLines(list))
                {
                    var parts = line.Split(new[] { ' ' }, 3);
                    long time, length;
                    if (parts.Length == 3 && long.TryParse(parts[0], out time) && long.TryParse(parts[1], out length))
                        _earlier[parts[2]] = (time, length);
                }
            });
        }

        public bool Has(string full)
        {
            lock (_now)
            {
                (long time, long length) left;
                if (_now.Contains(full)) return true;
                if (!_earlier.TryGetValue(full, out left)) return false;
                var file = new FileInfo(full);
                return file.Length == left.length && Math.Abs(file.LastWriteTimeUtc.Ticks - left.time) <= Rounding;
            }
        }

        public void Add(string full)
        {
            lock (_now)
            {
                _now.Add(full);
                if (_list == null) return;
                Quietly(() =>
                {
                    var file = new FileInfo(full);
                    var line = string.Format(CultureInfo.InvariantCulture, "{0} {1} {2}\n",
                        file.LastWriteTimeUtc.Ticks, file.Length, full);
                    Directory.CreateDirectory(Path.GetDirectoryName(_list));
                    File.AppendAllText(_list, line);
                });
            }
        }

        /// <summary>Without the list the tools work all the same, and the next session writes beside.</summary>
        private static void Quietly(Action action)
        {
            try { action(); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                Log.Warn("The list of written files: " + ex.Message);
            }
        }
    }
}
