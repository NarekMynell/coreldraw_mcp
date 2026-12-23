using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;

namespace CorelMcp
{
    /// <summary>
    /// Minimal thread-safe logger. Keeps the most recent lines in memory (the docker panel and
    /// server_log read them synchronously) and appends to corelmcp.log on a background thread, so
    /// a tool call never waits for the disk and the write never runs on CorelDRAW's UI thread.
    /// </summary>
    public static class Log
    {
        private const int MaxInMemory = 500;
        private const int MaxPending = 10000;

        /// <summary>The environment variable that names the log file; else it lies beside the assembly.</summary>
        public const string PathVariable = "CORELDRAW_MCP_LOG";

        private static readonly object Gate = new object();
        private static readonly Queue<string> Recent = new Queue<string>();
        private static readonly Queue<string> Pending = new Queue<string>();
        private static readonly AutoResetEvent Signal = new AutoResetEvent(false);
        private static readonly Thread WriterThread;
        private static readonly string LogPath;

        /// <summary>
        /// Where the log goes once the add-on directory turns out to be read-only. The add-on
        /// lives under Program Files, which the running application cannot write to, so without
        /// this fallback a startup failure leaves no trace at all.
        /// </summary>
        private static readonly string FallbackPath;
        private static volatile bool _addonDirWritable = true;
        private static int _dropped;

        public static event Action<string> OnLog;

        static Log()
        {
            try
            {
                LogPath = Environment.GetEnvironmentVariable(PathVariable)
                    ?? Path.Combine(Config.AddonConfig.AddonDirectory, "corelmcp.log");
            }
            catch
            {
                LogPath = null;
            }

            try
            {
                var dir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CorelMcp");
                Directory.CreateDirectory(dir);
                FallbackPath = Path.Combine(dir, "corelmcp.log");
            }
            catch
            {
                FallbackPath = Path.Combine(Path.GetTempPath(), "corelmcp.log");
            }

            WriterThread = new Thread(WriterLoop)
            {
                IsBackground = true,
                Name = "CorelMcp.LogWriter"
            };
            WriterThread.Start();

            AppDomain.CurrentDomain.ProcessExit += (sender, args) => Flush(2000);
        }

        /// <summary>Path of the file the log is actually written to; for diagnostics.</summary>
        public static string CurrentPath { get { return _addonDirWritable ? LogPath : FallbackPath; } }

        public static void Info(string message) { Write("INFO", message); }
        public static void Warn(string message) { Write("WARN", message); }
        public static void Error(string message) { Write("ERROR", message); }

        public static void Error(string message, Exception ex)
        {
            Write("ERROR", message + " :: " + (ex == null ? "(null)" : ex.ToString()));
        }

        public static string[] Snapshot()
        {
            lock (Gate) { return Recent.ToArray(); }
        }

        /// <summary>
        /// Best-effort synchronous drain for shutdown. Returns when the pending queue is empty or
        /// the timeout expires; a hard kill can still lose the last lines, which is acceptable for
        /// a diagnostic log.
        /// </summary>
        public static void Flush(int timeoutMs)
        {
            Signal.Set();

            var deadline = Environment.TickCount + Math.Max(0, timeoutMs);
            while (Environment.TickCount < deadline)
            {
                lock (Gate) { if (Pending.Count == 0) return; }
                Thread.Sleep(10);
            }
        }

        private static void Write(string level, string message)
        {
            string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + " [" + level + "] " + message;

            lock (Gate)
            {
                Recent.Enqueue(line);
                while (Recent.Count > MaxInMemory) Recent.Dequeue();

                Pending.Enqueue(line);
                if (Pending.Count > MaxPending)
                {
                    Pending.Dequeue();
                    _dropped++;
                }
            }

            // Recent and the event stay synchronous: the panel and server_log see the line at once.
            Signal.Set();

            var handler = OnLog;
            if (handler != null)
            {
                try { handler(line); } catch { /* UI handler must never break logging */ }
            }
        }

        private static void WriterLoop()
        {
            while (true)
            {
                Signal.WaitOne();
                Drain();
            }
        }

        private static void Drain()
        {
            string[] lines;
            int dropped;

            lock (Gate)
            {
                if (Pending.Count == 0 && _dropped == 0) return;

                lines = Pending.ToArray();
                Pending.Clear();
                dropped = _dropped;
                _dropped = 0;
            }

            var text = string.Empty;
            if (dropped > 0)
            {
                text += DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + " [WARN] log writer dropped " +
                        dropped + " line(s) because the disk could not keep up." + Environment.NewLine;
            }
            if (lines.Length > 0)
                text += string.Join(Environment.NewLine, lines) + Environment.NewLine;

            if (text.Length > 0) AppendToFile(text);
        }

        private static void AppendToFile(string text)
        {
            if (_addonDirWritable && LogPath != null)
            {
                try
                {
                    File.AppendAllText(LogPath, text);
                    return;
                }
                catch
                {
                    // Program Files is read-only for the running app; switch to the fallback
                    // once and stay there, instead of failing on every batch.
                    _addonDirWritable = false;
                }
            }

            try { File.AppendAllText(FallbackPath, text); } catch { }
        }
    }
}
