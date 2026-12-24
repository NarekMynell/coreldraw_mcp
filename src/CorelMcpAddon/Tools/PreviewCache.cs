using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace CorelMcp.Tools
{
    /// <summary>One rendered preview, kept in memory so an unchanged page is not rendered twice.</summary>
    public sealed class PreviewCacheEntry
    {
        public string Key;
        public string Path;
        public string Mime;
        public byte[] Bytes;

        /// <summary>What CorelDRAW left out of the shapes it is of, in words; null when it took them all.</summary>
        public string LeftOut;
        public int Width;
        public int Height;
        public long LastUsed;
    }

    /// <summary>What happened to the document between two preview calls.</summary>
    public sealed class PreviewNotice
    {
        public bool ChangedSinceLastPreview;
        public bool ManualEditSinceLastPreview;
    }

    /// <summary>
    /// In-memory preview cache plus the edit revision that invalidates it. The revision is bumped
    /// by <c>McpProtocol.CallTool</c> for every tool that can change the drawing and by
    /// <see cref="DocumentWatcher"/> for CorelDRAW's own document events, so a manual fill, font
    /// or effect change also reaches the preview. Events that arrive while an MCP tool is running
    /// are attributed to that tool, not to the user.
    /// </summary>
    public static class PreviewCache
    {
        public const int MaxEntries = 4;
        public const long MaxTotalBytes = 24L * 1024 * 1024;
        public const int MaxEntryBytes = 8 * 1024 * 1024;

        /// <summary>Raw image bytes above this are returned as a path only, not as an image block.</summary>
        public const int MaxInlineBytes = 2 * 1024 * 1024;

        private static readonly object Gate = new object();
        private static readonly Dictionary<string, PreviewCacheEntry> Entries =
            new Dictionary<string, PreviewCacheEntry>(StringComparer.Ordinal);

        private static long _sequence;
        private static long _revision;
        private static long _lastPreviewRevision;
        private static int _manualSincePreview;
        private static int _mcpCallDepth;

        /// <summary>Monotonic edit counter; part of every preview key.</summary>
        public static long Revision
        {
            get { return Interlocked.Read(ref _revision); }
        }

        /// <summary>Called by <c>McpProtocol</c> around every tool handler.</summary>
        public static void BeginToolCall()
        {
            Interlocked.Increment(ref _mcpCallDepth);
        }

        /// <summary>Called by <c>McpProtocol</c> in the handler's finally block.</summary>
        public static void EndToolCall()
        {
            Interlocked.Decrement(ref _mcpCallDepth);
        }

        /// <summary>True while an MCP tool handler is executing on this process.</summary>
        public static bool IsMcpCallActive
        {
            get { return Interlocked.CompareExchange(ref _mcpCallDepth, 0, 0) > 0; }
        }

        /// <summary>Invalidate every cached preview and move the revision forward.</summary>
        public static void BumpRevision()
        {
            MarkDocumentChanged(false);
        }

        /// <summary>
        /// The document changed: either through an MCP tool or through CorelDRAW itself.
        /// <paramref name="manual"/> is true only for events that arrived outside an MCP call.
        /// </summary>
        public static void MarkDocumentChanged(bool manual)
        {
            Interlocked.Increment(ref _revision);
            if (manual) Interlocked.Exchange(ref _manualSincePreview, 1);
            lock (Gate) { Entries.Clear(); }
        }

        /// <summary>
        /// Read and reset the between-previews state. Called once at the start of a preview.
        /// </summary>
        public static PreviewNotice TakePreviewNotice()
        {
            var revision = Interlocked.Read(ref _revision);
            var last = Interlocked.Read(ref _lastPreviewRevision);
            var manual = Interlocked.Exchange(ref _manualSincePreview, 0) == 1;
            Interlocked.Exchange(ref _lastPreviewRevision, revision);
            return new PreviewNotice
            {
                ChangedSinceLastPreview = revision != last,
                ManualEditSinceLastPreview = manual
            };
        }

        public static void Clear()
        {
            lock (Gate) { Entries.Clear(); }
        }

        public static bool TryGet(string key, out PreviewCacheEntry entry)
        {
            if (key == null)
            {
                entry = null;
                return false;
            }

            lock (Gate)
            {
                if (!Entries.TryGetValue(key, out entry)) return false;
                entry.LastUsed = Interlocked.Increment(ref _sequence);
                return true;
            }
        }

        public static void Put(PreviewCacheEntry entry)
        {
            if (entry == null || entry.Key == null || entry.Bytes == null) return;
            if (entry.Bytes.Length > MaxEntryBytes) return;

            lock (Gate)
            {
                entry.LastUsed = Interlocked.Increment(ref _sequence);
                Entries[entry.Key] = entry;
                Evict();
            }
        }

        /// <summary>
        /// True for tools that cannot change what a page or a selection looks like. Anything not
        /// named here is treated as mutating: a forgotten classification costs an extra render,
        /// never a stale picture.
        /// </summary>
        public static bool IsCacheNeutral(string name)
        {
            var tool = name ?? string.Empty;
            if (tool == "preview" || tool == "clear_selection" ||
                tool == "set_zoom" || tool == "set_grid" ||
                tool == "set_active_page" || tool == "set_active_layer")
                return true;

            return tool.StartsWith("get_", StringComparison.Ordinal)
                || tool.StartsWith("list_", StringComparison.Ordinal)
                || tool.StartsWith("server_", StringComparison.Ordinal)
                || tool.StartsWith("export", StringComparison.Ordinal)
                || tool.StartsWith("select_", StringComparison.Ordinal);
        }

        /// <summary>Stable 16-hex-character hash for cache keys and preview file names.</summary>
        public static string Hash(string value)
        {
            using (var sha = SHA256.Create())
            {
                var bytes = sha.ComputeHash(Encoding.UTF8.GetBytes(value ?? string.Empty));
                var builder = new StringBuilder(16);
                for (var i = 0; i < 8; i++) builder.Append(bytes[i].ToString("x2"));
                return builder.ToString();
            }
        }

        private static void Evict()
        {
            while (Entries.Count > MaxEntries || TotalBytes() > MaxTotalBytes)
            {
                string oldest = null;
                var oldestUse = long.MaxValue;
                foreach (var pair in Entries)
                {
                    if (pair.Value.LastUsed >= oldestUse) continue;
                    oldestUse = pair.Value.LastUsed;
                    oldest = pair.Key;
                }

                if (oldest == null) return;
                Entries.Remove(oldest);
            }
        }

        private static long TotalBytes()
        {
            long total = 0;
            foreach (var entry in Entries.Values)
            {
                if (entry.Bytes != null) total += entry.Bytes.Length;
            }
            return total;
        }
    }
}
