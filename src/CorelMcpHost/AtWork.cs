using System;
using System.Threading;
using CorelMcp.Corel;
using CorelMcp.Json;
using CorelMcp.Tools;

namespace CorelMcp.Host
{
    /// <summary>
    /// The sessions whose code, or batch, runs now in a CorelDRAW. Several may work in one, and while such a call lasts its
    /// undo step is open and the screen stands still for all of them: another session leaves both as they are. What it
    /// finds so with nobody at work was left behind.
    /// </summary>
    internal static class AtWork
    {
        /// <summary>
        /// This session is, until it is let go of or its process ends, whatever ends it: the name is there for as long as
        /// anyone holds it.
        /// </summary>
        public static IDisposable In(int pid)
        {
            try { return new Mutex(false, Name(pid)); }
            catch (Exception ex)
            {
                Log.Warn("Other sessions can't tell that this one is at work: " + ex.Message);
                return null;
            }
        }

        /// <summary>Whether any session is, this one too.</summary>
        public static bool Anyone(int pid)
        {
            Mutex held;
            if (!Mutex.TryOpenExisting(Name(pid), out held)) return false;
            held.Dispose();
            return true;
        }

        /// <summary>A batch is such work, as <c>run_code</c> is.</summary>
        public static void Follow(ToolRegistry registry)
        {
            ToolDescriptor batch;
            if (!registry.TryGet("batch", out batch)) return;
            var run = batch.Handler;
            batch.Handler = args => CorelBridge.Run<JsonValue>(() =>
            {
                using (In(HostContext.Connection.Pid)) return run(args);
            });
        }

        private static string Name(int pid)
        {
            return @"Local\CorelMcp.AtWork." + pid;
        }
    }
}
