using System.Reflection;

namespace CorelMcp.Host
{
    /// <summary>What the parts of one server share.</summary>
    internal static class HostContext
    {
        public static HostSettings Settings = new HostSettings();

        public static CorelConnection Connection = new CorelConnection(Settings);

        /// <summary>The server's version: the engine's, and the commit it was built from when the build knew it.</summary>
        public static string Version
        {
            get
            {
                var said = typeof(HostContext).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>();
                return said == null ? typeof(HostContext).Assembly.GetName().Version.ToString(3)
                    : said.InformationalVersion;
            }
        }
    }
}
