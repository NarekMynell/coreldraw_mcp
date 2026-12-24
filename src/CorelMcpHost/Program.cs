using System;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using CorelMcp.Config;
using CorelMcp.Corel;
using CorelMcp.Json;
using CorelMcp.Mcp;

namespace CorelMcp.Host
{
    /// <summary>
    /// <c>coreldraw-mcp</c>: the tools of this repository as an MCP server of its own, over standard input and output.
    /// It reaches CorelDRAW from outside, through COM: nothing is installed in CorelDRAW, no administrator is needed,
    /// and code that goes wrong stops here and not in CorelDRAW.
    /// </summary>
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] arguments)
        {
            // Numbers and messages read alike on every PC, whatever its Windows speaks: a script's ToString() too.
            var english = new CultureInfo("en-US", false);
            CultureInfo.DefaultThreadCurrentCulture = CultureInfo.DefaultThreadCurrentUICulture = english;
            Thread.CurrentThread.CurrentCulture = Thread.CurrentThread.CurrentUICulture = english;

            CorelInstall.ResolveInterop();
            HostSettings.NameLog();
            try
            {
                return Run(arguments);
            }
            catch (Exception ex)
            {
                Log.Error("The server ended", ex);
                Console.Error.WriteLine(ex.Message);
                return 1;
            }
            finally
            {
                Log.Flush(2000);
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int Run(string[] arguments)
        {
            switch (arguments.Length == 0 ? "" : arguments[0])
            {
                case "":
                    Serve();
                    return 0;
                case "--background":
                    return BackgroundDesk.Run();
                case "--version":
                    Console.Out.WriteLine(HostContext.Version);
                    return 0;
                case "call":
                    return Call(arguments);
                default:
                    Console.Error.WriteLine(
                        "coreldraw-mcp                  serve MCP on standard input and output\n" +
                        "coreldraw-mcp --background     the same, in a CorelDRAW of its own that no screen shows\n" +
                        "coreldraw-mcp call TOOL [JSON] call one tool and print its answer ('-' reads the JSON)\n" +
                        "coreldraw-mcp --version");
                    return arguments[0] == "--help" ? 0 : 2;
            }
        }

        /// <summary>The engine with this process's settings, its calls bound to this thread.</summary>
        private static McpProtocol Prepare()
        {
            var settings = HostSettings.FromEnvironment();
            HostContext.Settings = settings;
            HostContext.Connection = new CorelConnection(settings);
            AddonConfig.Current = settings.ToEngine();
            // One nobody sees is ended at the limit (DialogWatch), which ends the call: the bridge waits for that.
            CorelBridge.InvokeTimeoutMs = (int)settings.Timeout.TotalMilliseconds + (settings.Background ? 30000 : 0);
            MessageFilter.Register();
            CorelBridge.InitializeHost(HostContext.Connection.Call);

            var registry = ToolCatalog.Build();
            WorkingUnit.Follow(registry);
            DxfExport.Follow(registry);
            PdfExport.Follow(registry);
            WholeExport.Follow(registry);
            OnPage.Follow(registry);
            Fonts.Watch(registry);
            AtWork.Follow(registry);
            ToolListing.Shape(registry);
            var protocol = new McpProtocol(registry)
            {
                CompactResults = true,
                Instructions = Instructions.For(settings)
            };
            protocol.SetDisabledTools(AddonConfig.Current.DisabledToolNames());
            return protocol;
        }

        private static void Serve()
        {
            var protocol = Prepare();
            var dialogs = new DialogWatch(HostContext.Connection, HostContext.Settings);
            var server = new StdioServer(protocol, dialogs, Console.OpenStandardInput(), Console.OpenStandardOutput());
            if (HostContext.Settings.Code)
                new Thread(ScriptCompiler.WarmUp)
                    { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "CorelMcp.WarmUp" }.Start();
            OnThisThread(server.Run);
        }

        /// <summary>One tool, from the command line: for people, scripts and tests.</summary>
        private static int Call(string[] arguments)
        {
            if (arguments.Length < 2) throw new ArgumentException("call: which tool?");
            var given = arguments.Length < 3 ? "{}" : arguments[2] == "-" ? ReadAll() : arguments[2];
            var request = new JsonRpcRequest
            {
                JsonRpc = "2.0",
                Id = 1,
                Method = "tools/call",
                Params = new JsonObject { ["name"] = arguments[1], ["arguments"] = JsonValue.Parse(given) }
            };
            var protocol = Prepare();
            var dialogs = new DialogWatch(HostContext.Connection, HostContext.Settings);
            var failed = false;
            OnThisThread(() =>
            {
                var response = dialogs.Answer(protocol, request).ToJson();
                var result = response["result"] as JsonObject;
                failed = result == null || result["isError"] != null;
                using (var output = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)))
                {
                    if (result == null) output.WriteLine(response["error"]["message"].AsString());
                    else
                        foreach (var part in (JsonArray)result["content"])
                            output.WriteLine(part["text"] == null ? "(a picture)" : part["text"].AsString());
                }
            });
            return failed ? 1 : 0;
        }

        private static string ReadAll()
        {
            using (var input = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false)))
                return input.ReadToEnd();
        }

        /// <summary>
        /// Do the work on another thread while this one, which CorelDRAW is called from, turns its message loop; then
        /// end a CorelDRAW that was only this server's. A call that CorelDRAW never answers holds nobody up: the process
        /// ends all the same.
        /// </summary>
        private static void OnThisThread(Action work)
        {
            Exception failure = null;
            var context = new ApplicationContext();
            // What goes wrong between two calls would be shown in a window, and everything would wait until somebody closes it.
            Application.ThreadException += (_, thrown) => Log.Error("Something went wrong between two calls", thrown.Exception);
            var here = new Control();
            here.CreateControl();
            GC.KeepAlive(here.Handle);
            new Thread(() =>
            {
                try { work(); }
                catch (Exception ex) { failure = ex; }
                here.BeginInvoke((Action)context.ExitThread);
                Thread.Sleep(HostContext.Settings.Owner ? 30000 : 2000);
                Log.Warn("CorelDRAW still held a call: ended without waiting for it.");
                Log.Flush(1000);
                Environment.Exit(failure == null ? 0 : 1);
            }) { IsBackground = true, Name = "CorelMcp.Server" }.Start();
            Application.Run(context);
            if (HostContext.Settings.Owner && HostContext.Connection.Pid != 0) HostContext.Connection.Leave();
            if (failure != null) throw failure;
        }
    }
}
