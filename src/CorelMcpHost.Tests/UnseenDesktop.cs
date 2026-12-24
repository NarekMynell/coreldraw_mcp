using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using CorelMcp.Host;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace CorelMcpHost.Tests
{
    /// <summary>A desktop no screen shows, so that a test's windows never lie over anybody's work.</summary>
    internal sealed class UnseenDesktop : IDisposable
    {
        public readonly string Name = "CorelMcpTests-" + Guid.NewGuid().ToString("N");
        private readonly IntPtr _desktop;

        public UnseenDesktop()
        {
            _desktop = CreateDesktop(Name, null, IntPtr.Zero, 0, 0x10000000, IntPtr.Zero);
        }

        public void Dispose()
        {
            CloseDesktop(_desktop);
        }

        /// <summary>Do this on a thread of the desktop's.</summary>
        public Thread On(Action work)
        {
            var thread = new Thread(() =>
            {
                if (!SetThreadDesktop(_desktop)) throw new InvalidOperationException("no desktop");
                work();
            }) { IsBackground = true };
            thread.Start();
            return thread;
        }

        /// <summary>What this gives on a thread of the desktop's.</summary>
        public T From<T>(Func<T> work)
        {
            var given = default(T);
            Exception failure = null;
            var thread = On(() =>
            {
                try { given = work(); }
                catch (Exception ex) { failure = ex; }
            });
            Assert.True(thread.Join(20000), "no answer from the desktop");
            if (failure != null) throw failure;
            return given;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr CreateDesktop(string name, string device, IntPtr mode, int flags, uint access,
            IntPtr security);

        [DllImport("user32.dll")]
        private static extern bool CloseDesktop(IntPtr desktop);

        [DllImport("user32.dll")]
        private static extern bool SetThreadDesktop(IntPtr desktop);
    }

    /// <summary>A program by CorelDRAW's name that does only what a test needs of it.</summary>
    internal sealed class StandIn : IDisposable
    {
        public readonly string File;

        public StandIn(string does)
        {
            var folder = Directory.CreateDirectory(
                Path.Combine(Path.GetTempPath(), "CorelMcpTests-" + Guid.NewGuid().ToString("N")));
            File = Path.Combine(folder.FullName, CorelConnection.Program + ".exe");
            var made = CSharpCompilation.Create("StandIn",
                new[] { CSharpSyntaxTree.ParseText(
                    "using System.Windows.Forms; class P { static void Main() { " + does + " } }") },
                new[] { typeof(object), typeof(System.Windows.Forms.Form), typeof(System.ComponentModel.Component) }
                    .Select(type => MetadataReference.CreateFromFile(type.Assembly.Location)),
                new CSharpCompilationOptions(OutputKind.WindowsApplication)).Emit(File);
            Assert.True(made.Success, string.Join("\n", made.Diagnostics));
        }

        /// <summary>One with a window that stays until it is ended.</summary>
        public static StandIn Open()
        {
            return new StandIn("Application.Run(new Form());");
        }

        private const string Main = "CorelDRAW 2024 (64-Bit)";

        /// <summary>
        /// One whose main window ("main") is open, and that does more once it is told to (<see cref="Go"/>); what it does
        /// first, as its window opens.
        /// </summary>
        public static StandIn WithMain(string then, string first = "")
        {
            return new StandIn(
                "var main = new Form { Text = \"" + Main + "\" }; main.Shown += (s, e) => { " + first + " }; " +
                "var go = new Timer { Interval = 30, Enabled = true }; " +
                "go.Tick += (s, e) => { if (!System.IO.File.Exists(Application.ExecutablePath + \".go\")) return; " +
                "go.Stop(); " + then + " }; Application.Run(main);");
        }

        public void Go()
        {
            System.IO.File.WriteAllText(File + ".go", "");
        }

        /// <summary>The main window of the one on a desktop, once it and this other one are shown.</summary>
        public static IntPtr MainOn(UnseenDesktop desktop, string besides = null)
        {
            return desktop.From(() =>
            {
                var watch = Stopwatch.StartNew();
                while (watch.Elapsed.TotalSeconds < 10)
                {
                    var main = FindWindow(null, Main);
                    if (main != IntPtr.Zero && IsWindowVisible(main) &&
                        (besides == null || FindWindow(null, besides) != IntPtr.Zero)) return main;
                    Thread.Sleep(50);
                }
                throw new InvalidOperationException("no main window");
            });
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr FindWindow(string kind, string title);

        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr window);

        /// <summary>Start it on a desktop, and wait until it has a window there.</summary>
        public Process Start(UnseenDesktop desktop)
        {
            BackgroundDesk.Start(desktop.Name, "\"" + File + "\"");
            return desktop.From(() =>
            {
                var watch = Stopwatch.StartNew();
                while (watch.Elapsed.TotalSeconds < 10)
                {
                    foreach (var pid in NativeWindows.ProgramsHere(CorelConnection.Program))
                    {
                        var process = Process.GetProcessById(pid);
                        if (Is(process)) return process;
                        process.Dispose();
                    }
                    Thread.Sleep(50);
                }
                throw new InvalidOperationException("the stand-in has no window");
            });
        }

        public bool Runs { get { return Process.GetProcessesByName(CorelConnection.Program).Any(Is); } }

        private bool Is(Process process)
        {
            try { return process.MainModule.FileName == File; }
            catch (Exception) { return false; } // it is ending, or another person's
        }

        public void End()
        {
            foreach (var process in Process.GetProcessesByName(CorelConnection.Program).Where(Is))
                using (process)
                {
                    process.Kill();
                    process.WaitForExit(5000);
                }
        }

        public void Dispose()
        {
            End();
            for (var attempt = 0; attempt < 20; attempt++)
            {
                try
                {
                    Directory.Delete(Path.GetDirectoryName(File), true);
                    return;
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { Thread.Sleep(100); }
            }
        }
    }
}
