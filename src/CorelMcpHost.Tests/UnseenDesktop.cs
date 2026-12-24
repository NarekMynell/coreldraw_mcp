using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using CorelMcp.Host;
using CorelMcp.Json;
using CorelMcp.Mcp;
using CorelMcp.Tools;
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

        /// <summary>
        /// One that stands at Corel's own window as it starts, with this page of its folder in it. Where the page leads is
        /// written down (<see cref="Led"/>); a way on opens the program, unless the window stays.
        /// </summary>
        public static StandIn AtPage(string page, bool stays = false)
        {
            return new StandIn(@"
                var ui = new System.Threading.Thread(() =>
                {
                    var window = CreateWindowEx(0, ""#32770"", ""CorelDRAW Graphics Suite"", 0xC80000, 50, 50, 600, 700, Z, Z, Z, Z);
                    var web = new WebBrowser { Width = 590, Height = 660, ScriptErrorsSuppressed = true };
                    SetParent(web.Handle, window);
                    web.DocumentCompleted += (s, e) => ShowWindow(window, web.ReadyState == WebBrowserReadyState.Complete ? 5 : 0);
                    web.Navigating += (s, e) =>
                    {
                        if (e.Url.Scheme != ""pcucmd"") return;
                        e.Cancel = true;
                        System.IO.File.AppendAllText(Application.ExecutablePath + "".led"", e.Url.Host + "" "");
                        if (" + (stays ? "true" : "false") + @") return;
                        web.BeginInvoke(new MethodInvoker(() =>
                        {
                            DestroyWindow(window);
                            System.IO.File.WriteAllText(Application.ExecutablePath + "".open"", """");
                            new Form().Show();
                        }));
                    };
                    web.Navigate(Application.StartupPath + @""\" + page + @""");
                    Application.Run();
                });
                ui.SetApartmentState(System.Threading.ApartmentState.STA);
                ui.Start();
                ui.Join();
            }
            static readonly System.IntPtr Z = System.IntPtr.Zero;
            [System.Runtime.InteropServices.DllImport(""user32.dll"", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
            static extern System.IntPtr CreateWindowEx(int more, string kind, string title, int style, int x, int y, int width,
                int height, System.IntPtr owner, System.IntPtr menu, System.IntPtr program, System.IntPtr with);
            [System.Runtime.InteropServices.DllImport(""user32.dll"")]
            static extern System.IntPtr SetParent(System.IntPtr window, System.IntPtr parent);
            [System.Runtime.InteropServices.DllImport(""user32.dll"")]
            static extern bool ShowWindow(System.IntPtr window, int how);
            [System.Runtime.InteropServices.DllImport(""user32.dll"")]
            static extern bool DestroyWindow(System.IntPtr window);
            static void Rest() {");
        }

        /// <summary>Where the page in its window led, one after another.</summary>
        public string Led
        {
            get { return System.IO.File.Exists(File + ".led") ? System.IO.File.ReadAllText(File + ".led").Trim() : ""; }
        }

        /// <summary>
        /// What a call that starts it is answered with; the last of so many starts, each after the one before has ended. It is
        /// there once it wrote ".open", and what it asks until then is a question after so many seconds.
        /// </summary>
        public JsonValue Started(UnseenDesktop desktop, HostSettings settings, out CorelConnection connection, int starts = 1,
            int seconds = 1)
        {
            var registry = new ToolRegistry();
            registry.Define("start", "As a call that starts CorelDRAW: held until it is there, or COM gives up.", null, args =>
            {
                var clock = Stopwatch.StartNew();
                while (!System.IO.File.Exists(File + ".open") && clock.Elapsed.TotalSeconds < 30) Thread.Sleep(50);
                return JsonValue.Null;
            });
            var request = new JsonRpcRequest
            {
                JsonRpc = "2.0", Id = 1, Method = "tools/call", Params = new JsonObject { ["name"] = "start" }
            };
            connection = new CorelConnection(settings);
            var watch = new DialogWatch(connection, settings)
            {
                AtStart = TimeSpan.FromSeconds(seconds), Unseen = TimeSpan.FromMilliseconds(300), Seen = TimeSpan.FromSeconds(1)
            };
            JsonValue answer = null;
            for (var n = 0; n < starts; n++)
            {
                End();
                System.IO.File.Delete(File + ".open");
                BackgroundDesk.Start(desktop.Name, "\"" + File + "\"");
                answer = desktop.From(() => watch.Answer(new McpProtocol(registry), request).ToJson())["result"];
            }
            var gone = Stopwatch.StartNew();
            while (settings.Background && answer["_meta"] != null && Runs && gone.Elapsed.TotalSeconds < 20) Thread.Sleep(50);
            return answer;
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
                        (besides == null || IsWindowVisible(FindWindow(null, besides)))) return main;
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
                    try { process.Kill(); }
                    catch (System.ComponentModel.Win32Exception) { } // it is ending as it is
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
