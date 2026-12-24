using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace CorelMcp.Host
{
    /// <summary>
    /// Names that differ from a real one only by capital letters (Subpaths, cdrpdf). In a CorelDRAW macro, which most
    /// examples of its object model are, that makes no difference; where exactly one name fits, it is what was meant.
    /// </summary>
    internal static class ScriptCase
    {
        /// <summary>
        /// The code with these names as they are, every place at its line and column still, and in <paramref
        /// name="told"/> what was written for what. Null when there is nothing to put right.
        /// </summary>
        public static string Mend(string code, IEnumerable<Diagnostic> errors, CSharpCompilation compilation, List<string> told)
        {
            var lines = SourceText.From(code).Lines;
            var mended = code.ToCharArray();
            var any = false;
            foreach (var error in errors)
            {
                var at = error.Location.GetMappedLineSpan();
                var tree = error.Location.SourceTree;
                if (tree == null || at.Path != ScriptCompiler.CodeName || at.StartLinePosition.Line >= lines.Count) continue;
                var name = tree.GetRoot().FindNode(error.Location.SourceSpan).DescendantNodesAndSelf()
                    .OfType<SimpleNameSyntax>().FirstOrDefault();
                if (name == null) continue;
                var written = name.Identifier.Text;
                var start = lines[at.StartLinePosition.Line].Start + at.StartLinePosition.Character +
                            name.SpanStart - error.Location.SourceSpan.Start;
                if (string.CompareOrdinal(code, start, written, 0, written.Length) != 0) continue;
                var meant = Meant(name, written, compilation.GetSemanticModel(tree));
                if (meant == null) continue;
                meant.CopyTo(0, mended, start, meant.Length);
                any = true;
                var said = meant + " for " + written;
                if (!told.Contains(said)) told.Add(said);
            }
            return any ? new string(mended) : null;
        }

        /// <summary>The one name there that is written so but for its capitals, or null.</summary>
        private static string Meant(SimpleNameSyntax name, string written, SemanticModel model)
        {
            var names = Names(name, model)
                .Where(one => string.Equals(one, written, StringComparison.OrdinalIgnoreCase)).Distinct().ToArray();
            return names.Length == 1 && names[0] != written ? names[0] : null;
        }

        /// <summary>Every name that could stand in its place.</summary>
        private static IEnumerable<string> Names(SimpleNameSyntax name, SemanticModel model)
        {
            if (name.Parent is NameColonSyntax)
            {
                var call = name.Ancestors().OfType<InvocationExpressionSyntax>().FirstOrDefault();
                if (call == null) return new string[0];
                var found = model.GetSymbolInfo(call);
                return found.CandidateSymbols.Concat(model.GetMemberGroup(call.Expression)).OfType<IMethodSymbol>()
                    .SelectMany(method => method.Parameters).Select(parameter => parameter.Name);
            }
            ExpressionSyntax of = null;
            var member = name.Parent as MemberAccessExpressionSyntax;
            if (member != null && member.Name == name) of = member.Expression;
            if (name.Parent is MemberBindingExpressionSyntax)
            {
                var asked = name.Ancestors().OfType<ConditionalAccessExpressionSyntax>()
                    .FirstOrDefault(one => one.WhenNotNull.Span.Contains(name.Span));
                if (asked != null) of = asked.Expression;
            }
            if (of != null)
            {
                var type = model.GetSymbolInfo(of).Symbol as ITypeSymbol ?? model.GetTypeInfo(of).Type;
                return type == null ? new string[0]
                    : model.LookupSymbols(name.SpanStart, type, includeReducedExtensionMethods: true).Select(one => one.Name);
            }
            // A type for a value would only be another mistake: 'shape' of code that has no shape isn't Shape.
            var types = SyntaxFacts.IsInTypeOnlyContext(name);
            return model.LookupSymbols(name.SpanStart).Where(one => one is ITypeSymbol == types).Select(one => one.Name);
        }
    }
}
