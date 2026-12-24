namespace CorelMcp.Host
{
    /// <summary>What a client is told as it connects: what no single tool's description can say.</summary>
    internal static class Instructions
    {
        public static string For(HostSettings settings)
        {
            return
                "CorelDRAW through its own object model" + (settings.Background
                    ? ", in a CorelDRAW of this session's own that no screen shows: save what must stay.\n"
                    : ": the CorelDRAW open on this PC, else one is started at the first call.\n") +
                "\n" +
                "- Numbers are millimetres, x to the right and y up from the page's bottom left corner; angles are " +
                "degrees counterclockwise, text sizes points.\n" +
                (settings.Code
                    ? "- `run_code` does anything CorelDRAW can, in one call. Use it for more than an object or two, for " +
                      "loops, for reading many properties at once, and for what no other tool covers; return what you " +
                      "need to know next. `search_api` has this version's whole object model: look a name up there " +
                      "instead of guessing it.\n"
                    : "- `batch` runs many tools in one call and one undo step: use it for more than an object or two.\n") +
                "- A new shape gets CorelDRAW's default outline (a hairline): set or remove it.\n" +
                "- Indices move when shapes are added, deleted or reordered. Name what you make and find it by name.\n" +
                "- Look with `preview` at what you changed before you say it is done.\n" +
                "- Text that is not Latin (Armenian, Cyrillic): `list_fonts` names the fonts that have its letters. " +
                "CorelDRAW does not say when a font lacks them.\n" +
                "- For cutting, everything must be a curve: text and effects are converted first, contours closed. " +
                "`export_dxf` writes true size in millimetres.\n" +
                "- `export_dxf` and `export_pdf` read the file back as a cutting table and a print shop do: it is done " +
                "once `check` says `clean`. `check_dxf` and `check_pdf` do it to any other file.\n";
        }
    }
}
