using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using corel = Corel.Interop.VGCore;

namespace CorelMcp.Host
{
    /// <summary>
    /// <c>new ShapeRange()</c>, as CorelDRAW's own macros write it. From outside CorelDRAW such an object has no class to be
    /// made from: the application makes it, <c>app.CreateShapeRange()</c>.
    /// </summary>
    internal static class ScriptNew
    {
        /// <summary>What an object made so is given before it is used, in the class around the code: <c>new X { A = 1 }</c>.</summary>
        internal const string With = "__with";

        /// <summary>The types that the application makes when it is asked for nothing more.</summary>
        private static readonly HashSet<string> Known = new HashSet<string>(typeof(corel.IVGApplication).GetMethods()
            .Where(one => one.Name == "Create" + one.ReturnType.Name && one.GetParameters().All(given => given.IsOptional))
            .Select(one => one.ReturnType.Name));

        /// <summary>The same object as the application makes it, or the code as it was where it can't.</summary>
        public static ExpressionSyntax Made(ObjectCreationExpressionSyntax written, SyntaxTree code)
        {
            var name = (written.Type as IdentifierNameSyntax)?.Identifier.Text;
            if (name == null || !Known.Contains(name) || written.ArgumentList?.Arguments.Count > 0 || IsOwn(name, code)) return written;
            var made = "app.Create" + name + "()";
            if (written.Initializer != null)
            {
                var given = written.Initializer.Expressions;
                if (!given.All(one => one is AssignmentExpressionSyntax set && !(set.Right is InitializerExpressionSyntax))) return written;
                made = With + "(" + made + ", __new => { " + string.Concat(given.Select(one => "__new." + one + "; ")) + "})";
            }
            return SyntaxFactory.ParseExpression(made).WithTriviaFrom(written);
        }

        /// <summary>Whether the code has a type of its own of that name.</summary>
        private static bool IsOwn(string name, SyntaxTree code)
        {
            return code.GetRoot().DescendantNodes().Any(one =>
                one is BaseTypeDeclarationSyntax type && type.Identifier.Text == name ||
                one is UsingDirectiveSyntax use && use.Alias?.Name.Identifier.Text == name);
        }
    }
}
