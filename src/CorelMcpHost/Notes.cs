using System.Collections.Generic;

namespace CorelMcp.Host
{
    /// <summary>
    /// What happened around a call that its own result doesn't say (CorelDRAW was started, a dialog was closed). It
    /// goes with the next answer, once.
    /// </summary>
    internal static class Notes
    {
        private static readonly List<string> Waiting = new List<string>();

        public static void Add(string note)
        {
            Log.Info("note: " + note);
            lock (Waiting)
            {
                if (!Waiting.Contains(note)) Waiting.Add(note);
            }
        }

        public static string[] Take()
        {
            lock (Waiting)
            {
                var notes = Waiting.ToArray();
                Waiting.Clear();
                return notes;
            }
        }
    }
}
