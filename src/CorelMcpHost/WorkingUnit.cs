using CorelMcp.Tools;
using corel = Corel.Interop.VGCore;

namespace CorelMcp.Host
{
    /// <summary>
    /// The unit numbers are in. CorelDRAW gives every document it opens inches to scripts, whatever its rulers show, so
    /// the active document gets the working unit before each call: millimetres, or what <c>set_document_unit</c> chose.
    /// The rulers, and what the file says, stay as they are.
    /// </summary>
    internal static class WorkingUnit
    {
        private static corel.cdrUnit _unit = corel.cdrUnit.cdrMillimeter;

        public static void Apply(corel.Application app)
        {
            Apply(app.ActiveDocument);
        }

        /// <summary>
        /// The document itself, its numbers in the working unit from here on: nothing its file has, so nothing to save.
        /// </summary>
        public static corel.Document Apply(corel.Document doc)
        {
            if (doc == null || doc.Unit == _unit) return doc;
            var changed = doc.Dirty;
            doc.Unit = _unit;
            if (!changed && doc.Dirty) doc.Dirty = false;
            return doc;
        }

        /// <summary>What a tool chose holds on; one that chooses nothing gets the unit in use.</summary>
        public static void Follow(ToolRegistry registry)
        {
            foreach (var name in new[] { "set_document_unit", "create_document", "open_document" })
            {
                ToolDescriptor tool;
                if (!registry.TryGet(name, out tool)) continue;
                var inner = tool.Handler;
                tool.Handler = args =>
                {
                    var chosen = ToolArgs.String(args, "unit", null);
                    if (chosen == null && name != "set_document_unit") args["unit"] = Name(_unit);
                    var result = inner(args);
                    if (chosen != null) _unit = DocumentTools.ParseUnit(chosen);
                    return result;
                };
            }
        }

        private static string Name(corel.cdrUnit unit)
        {
            switch (unit)
            {
                case corel.cdrUnit.cdrCentimeter: return "cm";
                case corel.cdrUnit.cdrInch: return "inch";
                case corel.cdrUnit.cdrPixel: return "px";
                case corel.cdrUnit.cdrPoint: return "pt";
                default: return "mm";
            }
        }
    }
}
