using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using Microsoft.Win32;

namespace CorelMcp.Host
{
    /// <summary>
    /// The CorelDRAW this server was built for, as Windows knows it. Its interop assembly is Corel's, never
    /// shipped with the server: it is found in the global assembly cache, else in CorelDRAW's own folder.
    /// </summary>
    internal static class CorelInstall
    {
        private const string Interop = "Corel.Interop.VGCore";

        /// <summary>The COM name of whichever CorelDRAW was installed last.</summary>
        private const string Any = "CorelDRAW.Application";

        /// <summary>Call before any method that names a CorelDRAW type is compiled.</summary>
        public static void ResolveInterop()
        {
            AppDomain.CurrentDomain.AssemblyResolve += (sender, asked) =>
            {
                var name = new AssemblyName(asked.Name);
                if (name.Name != Interop) return null;
                // Of several on this PC, the one the server was built against: another's has other types.
                var program = ProgramPath(ProgIdOf(name.Version)) ?? ProgramPath(Any);
                if (program == null) return null;
                var file = Path.Combine(Path.GetDirectoryName(program), "Assemblies", Interop + ".dll");
                return File.Exists(file) ? Assembly.LoadFrom(file) : null;
            };
        }

        /// <summary>The COM name of the CorelDRAW whose object model the server was compiled against.</summary>
        public static string ProgId
        {
            [MethodImpl(MethodImplOptions.NoInlining)]
            get { return ProgIdOf(typeof(global::Corel.Interop.VGCore.Application).Assembly.GetName().Version); }
        }

        /// <summary>That CorelDRAW as people call it: CorelDRAW 2024, whose files are of version 25.</summary>
        public static string Name
        {
            get { return NameOf(int.Parse(ProgId.Substring(Any.Length + 1))); }
        }

        internal static string NameOf(int major)
        {
            return "CorelDRAW " + (major < 25 ? 1998 + major : 1999 + major);
        }

        /// <summary>The COM name of the CorelDRAW an interop assembly of this version belongs to.</summary>
        internal static string ProgIdOf(Version version)
        {
            return version == null ? Any : Any + "." + version.Major;
        }

        /// <summary>CorelDRAW's program file by its COM name; null when that version is not installed.</summary>
        public static string ProgramPath(string progId)
        {
            try
            {
                using (var name = Registry.ClassesRoot.OpenSubKey(progId + @"\CLSID"))
                {
                    var clsid = name == null ? null : name.GetValue(null) as string;
                    if (clsid == null) return null;
                    using (var server = Registry.ClassesRoot.OpenSubKey(@"CLSID\" + clsid + @"\LocalServer32"))
                    {
                        var command = server == null ? null : server.GetValue(null) as string;
                        var program = Program(command);
                        return program != null && File.Exists(program) ? program : null;
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Warn("Could not read where CorelDRAW is: " + ex.Message);
                return null;
            }
        }

        /// <summary>The program in a command line such as <c>"C:\...\CorelDRW.exe" /Automation</c>.</summary>
        internal static string Program(string command)
        {
            if (string.IsNullOrWhiteSpace(command)) return null;
            command = command.Trim();
            if (command[0] == '"')
            {
                var end = command.IndexOf('"', 1);
                return end < 0 ? null : command.Substring(1, end - 1);
            }
            var exe = command.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
            return exe < 0 ? command : command.Substring(0, exe + 4);
        }

        /// <summary>The program's version, as its file says it (25.2.1.313).</summary>
        public static string VersionOf(string program)
        {
            try { return FileVersionInfo.GetVersionInfo(program).ProductVersion; }
            catch { return null; }
        }
    }
}
