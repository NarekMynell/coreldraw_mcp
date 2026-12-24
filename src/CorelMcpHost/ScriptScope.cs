using System;
using System.Globalization;
using System.Text;
using CorelMcp.Json;
using CorelMcp.Tools;
using corel = Corel.Interop.VGCore;

namespace CorelMcp.Host
{
    /// <summary>
    /// What the code of <c>run_code</c> finds in scope: CorelDRAW, and its active document, page and layer as they are
    /// when they are named, in the working unit. Public because the compiled code is an assembly of its own.
    /// </summary>
    public sealed class ScriptScope
    {
        /// <summary>The most that is printed; what comes after is counted, not kept.</summary>
        internal const int MostPrinted = 20000;

        private readonly StringBuilder _printed = new StringBuilder();
        private int _left;

        internal ScriptScope(corel.Application app, Action step)
        {
            App = app;
            _step = step;
        }

        private readonly Action _step;

        /// <summary>The line of the code that runs, by its marks; 0 before the first.</summary>
        internal int Line { get; private set; }

        /// <summary>The code comes to a statement: the place to stop it, when it is to stop.</summary>
        public void At(int line)
        {
            _step();
            Line = line;
        }

        public corel.Application App { get; private set; }

        public corel.Document Doc
        {
            get
            {
                var doc = App.ActiveDocument;
                if (doc == null)
                    throw new InvalidOperationException(
                        "No document is open: app.CreateDocument() or app.OpenDocument(path) comes first.");
                return WorkingUnit.Apply(doc);
            }
        }

        public corel.Page Page { get { return Doc.ActivePage; } }

        public corel.Layer Layer { get { return Doc.ActiveLayer; } }

        /// <summary>
        /// A spot colour by its name, from wherever it is found: the drawing, the palettes. <paramref name="look"/>, "C,M,Y,K"
        /// or hex, is how one looks that no palette has.
        /// </summary>
        public corel.Color Spot(string name, string look = null)
        {
            return ShapeTarget.Spot(name ?? "",
                look == null ? new JsonObject() : ShapeTarget.WithColor(new JsonObject { ["look"] = look }, "look"));
        }

        /// <summary>A QR code or a barcode on the active layer, as the tool create_barcode draws it.</summary>
        public corel.Shape Barcode(string text, double x, double y, double width, string kind, double height, string correction)
        {
            return Host.Barcode.Of(text ?? "", kind, correction).Draw(x, y, width, height);
        }

        public void Print(object value)
        {
            var text = value as string ?? ScriptValue.ToJson(value).ToString();
            if (_printed.Length + text.Length > MostPrinted)
            {
                _left++;
                return;
            }
            _printed.Append(text).Append('\n');
        }

        internal string Printed
        {
            get
            {
                if (_left == 0) return _printed.ToString();
                return _printed + "(" + _left.ToString(CultureInfo.InvariantCulture) + " more prints left out)\n";
            }
        }
    }
}
