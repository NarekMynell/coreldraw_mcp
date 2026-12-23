using System.Collections.Generic;
using CorelMcp.Json;
using CorelMcp.Tools;

namespace CorelMcp.Host
{
    /// <summary>
    /// How the tools are offered. A client that loads tools only as they are needed (Claude Code) is told which ones
    /// every task starts with; the others wait behind its tool search, and cost nothing until then.
    /// </summary>
    internal static class ToolListing
    {
        internal static readonly string[] Always = { "run_code", "search_api", "preview", "get_document_state" };

        public static void Shape(ToolRegistry registry)
        {
            foreach (var name in Always)
            {
                ToolDescriptor tool;
                if (registry.TryGet(name, out tool))
                    tool.Meta = new JsonObject { ["anthropic/alwaysLoad"] = true };
            }
        }
    }
}
