using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace CorelMcp.Host
{
    /// <summary>
    /// What a program has done until now: the processor's time it had, and the bytes it read and wrote. One that waits for an
    /// answer does next to nothing; one whose window shows how far its work is does not stand still.
    /// </summary>
    internal sealed class Effort
    {
        /// <summary>How much of one processor, and how many bytes a second, is still next to nothing.</summary>
        private const double Little = 0.25;
        private const double FewBytes = 256 * 1024;

        private readonly int _pid;
        private readonly Stopwatch _since = Stopwatch.StartNew();
        private readonly double _seconds;
        private readonly double _bytes;

        private Effort(int pid, Process process)
        {
            _pid = pid;
            _seconds = process.TotalProcessorTime.TotalSeconds;
            Transfers done;
            if (!GetProcessIoCounters(process.Handle, out done)) throw new Win32Exception();
            _bytes = (double)done.ReadBytes + done.WrittenBytes;
        }

        /// <summary>Until now; null when Windows doesn't tell (it is gone, or runs as an administrator).</summary>
        public static Effort Of(int pid)
        {
            try
            {
                using (var process = Process.GetProcessById(pid)) return new Effort(pid, process);
            }
            catch (Exception ex) when (ex is Win32Exception || ex is InvalidOperationException || ex is ArgumentException)
            {
                return null;
            }
        }

        /// <summary>Whether the program was at work since: false too when that can't be told.</summary>
        public bool Goes()
        {
            var now = Of(_pid);
            var seconds = _since.Elapsed.TotalSeconds;
            return now != null && (now._seconds - _seconds > Little * seconds || now._bytes - _bytes > FewBytes * seconds);
        }

        /// <summary>IO_COUNTERS.</summary>
        [StructLayout(LayoutKind.Sequential)]
        private struct Transfers
        {
            public ulong Reads, Writes, Others, ReadBytes, WrittenBytes, OtherBytes;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetProcessIoCounters(IntPtr process, out Transfers done);
    }
}
