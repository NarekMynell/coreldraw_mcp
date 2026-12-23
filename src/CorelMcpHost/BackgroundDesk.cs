using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;

namespace CorelMcp.Host
{
    /// <summary>
    /// <c>--background</c>: the server on a desktop of its own, which no screen shows, so the CorelDRAW it starts there
    /// neither shows nor takes the focus, and is never the one a person or another session works in. Windows keeps the
    /// desktops of a session apart, windows and COM's running programs alike. This process stands for the server that
    /// runs there: its streams and its end are the server's.
    /// </summary>
    internal static class BackgroundDesk
    {
        private const uint AllAccess = 0x10000000;
        private const int UseHandles = 0x100;
        private const uint Suspended = 0x4;
        private const uint NoWindow = 0x08000000;
        private const uint Inherit = 1;
        private const uint Forever = 0xFFFFFFFF;

        public static int Run()
        {
            var id = Process.GetCurrentProcess().Id;
            var name = "CorelMcp-" + id;
            var desktop = CreateDesktop(name, null, IntPtr.Zero, 0, AllAccess, IntPtr.Zero);
            if (desktop == IntPtr.Zero) throw new Win32Exception();
            try
            {
                Environment.SetEnvironmentVariable(HostSettings.BackgroundVariable, "1");
                Environment.SetEnvironmentVariable(HostSettings.OwnerVariable, "1");
                return RunOn(name);
            }
            finally
            {
                CloseDesktop(desktop);
            }
        }

        private static int RunOn(string desktop)
        {
            var child = Start(desktop, "\"" + Assembly.GetExecutingAssembly().Location + "\"");
            try
            {
                WaitForSingleObject(child, Forever);
                uint code;
                GetExitCodeProcess(child, out code);
                return unchecked((int)code);
            }
            finally
            {
                CloseHandle(child);
            }
        }

        /// <summary>
        /// Start a program on a desktop, with this process's streams, to end when this process does. The handle is the
        /// caller's to close.
        /// </summary>
        internal static IntPtr Start(string desktop, string command)
        {
            var startup = new StartupInfo { Size = Marshal.SizeOf<StartupInfo>(), Desktop = desktop, Flags = UseHandles };
            startup.Input = Inherited(-10);
            startup.Output = Inherited(-11);
            startup.Error = Inherited(-12);
            ProcessInfo child;
            // Suspended until it belongs to the job, so it never outlives this process.
            if (!CreateProcess(null, new StringBuilder(command), IntPtr.Zero, IntPtr.Zero, true, Suspended | NoWindow,
                    IntPtr.Zero, null, ref startup, out child)) throw new Win32Exception();
            JobObject.Own(child.Process);
            ResumeThread(child.Thread);
            CloseHandle(child.Thread);
            return child.Process;
        }

        private static IntPtr Inherited(int which)
        {
            var handle = GetStdHandle(which);
            if (handle != IntPtr.Zero && handle != new IntPtr(-1)) SetHandleInformation(handle, Inherit, Inherit);
            return handle;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct StartupInfo
        {
            public int Size;
            public string Reserved;
            public string Desktop;
            public string Title;
            public int X, Y, Width, Height, Columns, Rows, Fill;
            public int Flags;
            public short Show;
            public short MoreSize;
            public IntPtr More;
            public IntPtr Input;
            public IntPtr Output;
            public IntPtr Error;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct ProcessInfo
        {
            public IntPtr Process;
            public IntPtr Thread;
            public int ProcessId;
            public int ThreadId;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateDesktop(string name, string device, IntPtr mode, int flags, uint access,
            IntPtr security);

        [DllImport("user32.dll")]
        private static extern bool CloseDesktop(IntPtr desktop);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool CreateProcess(string program, StringBuilder line, IntPtr process, IntPtr thread,
            bool inherit, uint flags, IntPtr environment, string folder, ref StartupInfo startup, out ProcessInfo made);

        [DllImport("kernel32.dll")]
        private static extern uint ResumeThread(IntPtr thread);

        [DllImport("kernel32.dll")]
        private static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);

        [DllImport("kernel32.dll")]
        private static extern bool GetExitCodeProcess(IntPtr process, out uint code);

        [DllImport("kernel32.dll")]
        private static extern bool CloseHandle(IntPtr handle);

        [DllImport("kernel32.dll")]
        private static extern IntPtr GetStdHandle(int which);

        [DllImport("kernel32.dll")]
        private static extern bool SetHandleInformation(IntPtr handle, uint mask, uint flags);
    }

    /// <summary>What is put in it ends with this process, however this process ends.</summary>
    internal static class JobObject
    {
        private const int ExtendedLimits = 9;
        private const uint KillOnClose = 0x2000;

        private static readonly Lazy<IntPtr> Job = new Lazy<IntPtr>(Create);

        public static void Own(Process process)
        {
            Own(process.Handle);
        }

        public static void Own(IntPtr process)
        {
            if (!AssignProcessToJobObject(Job.Value, process)) throw new Win32Exception();
        }

        /// <summary>The job, open for as long as this process lives: Windows ends what is in it as it closes.</summary>
        private static IntPtr Create()
        {
            var job = CreateJobObject(IntPtr.Zero, null);
            if (job == IntPtr.Zero) throw new Win32Exception();
            var limits = new Limits { Flags = KillOnClose };
            if (!SetInformationJobObject(job, ExtendedLimits, ref limits, Marshal.SizeOf<Limits>()))
                throw new Win32Exception();
            return job;
        }

        /// <summary>JOBOBJECT_EXTENDED_LIMIT_INFORMATION, of which only the flags are set.</summary>
        [StructLayout(LayoutKind.Sequential)]
        private struct Limits
        {
            public long ProcessTime, JobTime;
            public uint Flags;
            public UIntPtr LeastWorkingSet, MostWorkingSet;
            public uint Processes;
            public UIntPtr Affinity;
            public uint Priority, Scheduling;
            public ulong Reads, Writes, Others, ReadBytes, WrittenBytes, OtherBytes;
            public UIntPtr ProcessMemory, JobMemory, PeakProcessMemory, PeakJobMemory;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateJobObject(IntPtr security, string name);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetInformationJobObject(IntPtr job, int kind, ref Limits limits, int size);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
    }
}
