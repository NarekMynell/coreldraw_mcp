using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace CorelMcp.Host
{
    /// <summary>
    /// A compiler error with what the next try needs: the names nearest to one that doesn't exist, the signature of a
    /// member called wrongly. It saves the search that would follow.
    /// </summary>
    internal static class ScriptHint
    {
        private static readonly Regex Missing = new Regex(@"^'(?<type>\w+)' does not contain a definition for '(?<name>\w+)'");
        private static readonly Regex Unknown = new Regex(@"^The name '(?<name>\w+)' does not exist in the current context");

        /// <summary>A call with arguments its member doesn't take: too many, too few, of another type or name.</summary>
        private static readonly string[] WrongCall =
            { "CS1501", "CS1503", "CS7036", "CS1739", "CS1615", "CS1620", "CS1729", "CS1744", "CS8323" };

        public static string Say(Diagnostic error, CSharpCompilation compilation)
        {
            var text = error.GetMessage(CultureInfo.InvariantCulture);
            var missing = Missing.Match(text);
            if (missing.Success)
                return missing.Value + Near(missing.Groups["type"].Value, missing.Groups["name"].Value);
            var unknown = Unknown.Match(text);
            if (unknown.Success)
            {
                var number = ApiIndex.Installed.Value.NumberOf(unknown.Groups["name"].Value);
                return unknown.Value + (number == null ? Near(null, unknown.Groups["name"].Value)
                    : ": an export filter's constants go as numbers, this one is " + number);
            }
            if (compilation != null && WrongCall.Contains(error.Id)) text += Signature(error, compilation);
            return text;
        }

        private static string Near(string type, string name)
        {
            var api = ApiIndex.Installed.Value;
            if (type != null) type = ApiIndex.Short(type);
            var names = api.Near(type, name);
            var inside = type == null ? new string[0] : api.Inside(type, name);
            return (inside.Length == 0 ? "" : " (it has " + string.Join(", ", inside) + ")") +
                   (names.Length == 0 ? "" : " (near: " + string.Join(", ", names) + ")");
        }

        private static string Signature(Diagnostic error, CSharpCompilation compilation)
        {
            var tree = error.Location.SourceTree;
            if (tree == null) return "";
            var call = tree.GetRoot().FindNode(error.Location.SourceSpan).AncestorsAndSelf()
                .OfType<InvocationExpressionSyntax>().FirstOrDefault();
            if (call == null) return "";
            var found = compilation.GetSemanticModel(tree).GetSymbolInfo(call);
            var member = found.Symbol ?? found.CandidateSymbols.FirstOrDefault();
            if (member == null || member.ContainingType == null) return "";
            var signature = ApiIndex.Installed.Value.SignatureOf(ApiIndex.Short(member.ContainingType.Name), member.Name);
            return signature == null ? "" : "; it is " + signature;
        }
    }
}
