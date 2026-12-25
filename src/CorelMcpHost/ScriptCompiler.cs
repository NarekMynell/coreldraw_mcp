using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using CorelMcp.Tools;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using corel = Corel.Interop.VGCore;

namespace CorelMcp.Host
{
    /// <summary>
    /// Turns the C# of <c>run_code</c> into a method: statements, or one expression whose value is the result. The
    /// object model's types and all its constants are in scope, so <c>cdrPDF</c> reads as it does in a CorelDRAW macro.
    /// </summary>
    internal static class ScriptCompiler
    {
        /// <summary>The file the code is said to be in: the compiler's errors name its own lines.</summary>
        internal const string CodeName = "code";

        private const int MostErrors = 10;

        /// <summary>The compiler's words for "this has no value": the expression is a call that returns nothing.</summary>
        private static readonly string[] NoValue = { "CS0029", "CS8210", "CS0127" };

        private static readonly CSharpParseOptions Parsing = new CSharpParseOptions(LanguageVersion.Latest);

        private static readonly CSharpCompilationOptions Compiling =
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, platform: Platform.X64,
                optimizationLevel: OptimizationLevel.Release);

        private static readonly Lazy<MetadataReference[]> References =
            new Lazy<MetadataReference[]>(ReadReferences, LazyThreadSafetyMode.ExecutionAndPublication);

        private static readonly Lazy<string> Opening = new Lazy<string>(WriteOpening);

        private static int _count;

        /// <summary>
        /// The code as a method to call. Names written in another case than they have are put right and told of. Throws
        /// <see cref="ToolArgumentException"/> with the compiler's errors, each at its line of the code.
        /// </summary>
        public static Func<ScriptScope, object> Compile(string code)
        {
            if (string.IsNullOrWhiteSpace(code)) throw new ToolArgumentException("'code' is empty.");

            var made = Try(code);
            var names = new List<string>();
            while (made.Method == null && made.Compilation != null)
            {
                // One put right may bring the next to light: a member's type is known only once its owner's is.
                var better = ScriptCase.Mend(code, made.Errors, made.Compilation, names);
                if (better == null) break;
                code = better;
                made = Try(code);
            }
            if (names.Count > 0)
                Notes.Add("C# tells capital letters from small ones, and these were put right: " + string.Join(", ", names) + ".");
            if (made.Method == null) throw Refused(made.Errors, made.Compilation);
            return made.Method;
        }

        private static Attempt Try(string code)
        {
            if (!SyntaxFactory.ParseExpression(code, 0, Parsing, true).ContainsDiagnostics)
            {
                var value = new Attempt(Wrap("return (", code, ");"));
                if (value.Method != null || !value.Errors.Any(error => NoValue.Contains(error.Id))) return value;
                code += "\n;"; // a call that returns nothing: a statement
            }

            var tree = CSharpSyntaxTree.ParseText(code, Parsing, CodeName);
            var errors = Errors(tree.GetDiagnostics());
            if (errors.Count == 1 && errors[0].Id == "CS1002") // one semicolon left out, mostly the last
            {
                var mended = CSharpSyntaxTree.ParseText(code.Insert(errors[0].Location.SourceSpan.Start, ";"), Parsing,
                    CodeName);
                if (Errors(mended.GetDiagnostics()).Count == 0)
                {
                    tree = mended;
                    errors.Clear();
                }
            }
            if (errors.Count > 0) return new Attempt(errors);

            var marked = new Attempt(Wrap(tree, true));
            if (marked.Method != null) return marked;
            // The marks move columns: the code as it was written says where its errors are.
            var written = new Attempt(Wrap(tree, false));
            return written.Method == null ? written : marked;
        }

        /// <summary>Compile something small ahead of time: the first compilation loads the compiler.</summary>
        public static void WarmUp()
        {
            try
            {
                Compile("var n = 0; foreach (Shape s in page.Shapes) n++; return new { n };");
            }
            catch (Exception ex)
            {
                Log.Warn("The compiler could not be warmed up: " + ex.Message);
            }
        }

        private sealed class Attempt
        {
            /// <summary>Null when it isn't C# at all.</summary>
            public readonly CSharpCompilation Compilation;
            public readonly List<Diagnostic> Errors;

            /// <summary>Null when it did not compile.</summary>
            public readonly Func<ScriptScope, object> Method;

            public Attempt(List<Diagnostic> errors)
            {
                Errors = errors;
            }

            public Attempt(string source)
            {
                var tree = CSharpSyntaxTree.ParseText(source, Parsing);
                Compilation = CSharpCompilation.Create("Script" + Interlocked.Increment(ref _count), new[] { tree },
                    References.Value, Compiling);
                using (var image = new MemoryStream())
                {
                    var result = Compilation.Emit(image);
                    Errors = Errors(result.Diagnostics);
                    if (!result.Success) return;
                    var entry = Assembly.Load(image.ToArray()).GetType("Script").GetMethod("Run");
                    Method = (Func<ScriptScope, object>)entry.CreateDelegate(typeof(Func<ScriptScope, object>));
                }
            }
        }

        private static List<Diagnostic> Errors(IEnumerable<Diagnostic> all)
        {
            return all.Where(one => one.Severity == DiagnosticSeverity.Error).ToList();
        }

        private static ToolArgumentException Refused(List<Diagnostic> errors, CSharpCompilation compilation)
        {
            var text = new StringBuilder("The code does not compile; nothing ran.");
            foreach (var error in errors.Take(MostErrors))
            {
                var at = error.Location.GetMappedLineSpan();
                text.Append('\n');
                if (at.Path == CodeName)
                    text.Append("line ").Append(at.StartLinePosition.Line + 1).Append(", column ")
                        .Append(at.StartLinePosition.Character + 1).Append(": ");
                text.Append(ScriptHint.Say(error, compilation));
            }
            if (errors.Count > MostErrors) text.Append("\nand ").Append(errors.Count - MostErrors).Append(" more");
            return new ToolArgumentException(text.ToString());
        }

        // ------------------------------------------------------------ the source around the code

        /// <summary>
        /// Usings, types and statements each to their place on their own lines, with or without
        /// <see cref="ScriptMarks"/>.
        /// </summary>
        private static string Wrap(SyntaxTree tree, bool marks)
        {
            var root = tree.GetCompilationUnitRoot();
            var usings = new StringBuilder();
            var types = new StringBuilder();
            var body = new StringBuilder();
            foreach (var line in root.Usings) Place(usings, tree, line, line.ToString());
            foreach (var member in root.Members)
            {
                // Types of the code stand outside the class the marks are in.
                var own = member is GlobalStatementSyntax;
                Place(own ? body : types, tree, member, own && marks ? ScriptMarks.Text(tree, member) : member.ToString());
            }
            return usings + Opening.Value + body + Closing + types;
        }

        private static string Wrap(string before, string code, string after)
        {
            return Opening.Value + before + "\n#line 1 \"" + CodeName + "\"\n" + code + "\n#line hidden\n" + after + Closing;
        }

        private static void Place(StringBuilder target, SyntaxTree tree, SyntaxNode node, string text)
        {
            var start = tree.GetLineSpan(node.Span).StartLinePosition;
            target.Append("\n#line ").Append(start.Line + 1).Append(" \"").Append(CodeName).Append("\"\n")
                  .Append(' ', start.Character).Append(text).Append("\n#line hidden\n");
        }

        private const string Closing = "\n#pragma warning disable\nreturn null; } }\n";

        private static string WriteOpening()
        {
            var text = new StringBuilder();
            foreach (var name in new[]
            {
                "System", "System.Collections.Generic", "System.Globalization", "System.IO", "System.Linq",
                "System.Text", "System.Text.RegularExpressions", "Corel.Interop.VGCore"
            })
                text.Append("using ").Append(name).Append(";\n");
            foreach (var type in typeof(corel.cdrFilter).Assembly.GetExportedTypes())
                if (type.IsEnum && !type.IsNested)
                    text.Append("using static ").Append(type.FullName).Append(";\n");
            // Properties, not variables: code may declare a 'doc' of its own, and one it just made is the active one. Whole
            // names, as it may have a 'Page' or a 'Color' of its own too.
            return text.Append(
                "public static class Script {\n" +
                "static CorelMcp.Host.ScriptScope scope;\n" +
                "static Corel.Interop.VGCore.Application app => scope.App;\n" +
                "static Corel.Interop.VGCore.Document doc => scope.Doc;\n" +
                "static Corel.Interop.VGCore.Page page => scope.Page;\n" +
                "static Corel.Interop.VGCore.Layer layer => scope.Layer;\n" +
                "static void print(object value) => scope.Print(value);\n" +
                "static Corel.Interop.VGCore.Color Spot(string name, string look = null) => scope.Spot(name, look);\n" +
                "static Corel.Interop.VGCore.Shape Barcode(string text, double x, double y, double width, string kind = \"qr\", " +
                "double height = double.NaN, string correction = null) => scope.Barcode(text, x, y, width, kind, height, correction);\n" +
                "static void " + ScriptMarks.Mark + "(int line) => scope.At(line);\n" +
                "static T " + ScriptNew.With + "<T>(T made, Action<T> given) { given(made); return made; }\n" +
                "public static object Run(CorelMcp.Host.ScriptScope given) { scope = given;\n").ToString();
        }

        private static MetadataReference[] ReadReferences()
        {
            return new[]
            {
                typeof(object), typeof(Uri), typeof(Enumerable), typeof(System.Drawing.PointF),
                typeof(System.Xml.XmlDocument), typeof(System.Xml.Linq.XDocument),
                typeof(Microsoft.CSharp.RuntimeBinder.Binder), typeof(corel.Application), typeof(ScriptScope)
            }
            .Select(type => type.Assembly.Location).Distinct()
            .Select(file => (MetadataReference)MetadataReference.CreateFromFile(file)).ToArray();
        }
    }
}
