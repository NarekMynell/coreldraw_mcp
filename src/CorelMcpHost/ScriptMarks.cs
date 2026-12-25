using System.Collections.Generic;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace CorelMcp.Host
{
    /// <summary>
    /// Puts <c>At(line);</c> before every statement of the code, and first in every loop's body. So a failure can name
    /// its line, and the code can be stopped at any statement. No statement moves to another line. What CorelDRAW alone
    /// can make is asked of it (<see cref="ScriptNew"/>).
    /// </summary>
    internal sealed class ScriptMarks : CSharpSyntaxRewriter
    {
        /// <summary>The method each mark calls, in the class around the code.</summary>
        internal const string Mark = "__at";

        private readonly SyntaxTree _tree;

        private ScriptMarks(SyntaxTree tree)
        {
            _tree = tree;
        }

        public static string Text(SyntaxTree tree, MemberDeclarationSyntax member)
        {
            var marks = new ScriptMarks(tree);
            var statement = member as GlobalStatementSyntax;
            var marked = marks.Visit(member).ToString();
            return statement == null ? marked : marks.At(statement.Statement).ToString() + marked;
        }

        private StatementSyntax At(SyntaxNode node)
        {
            var line = _tree.GetLineSpan(node.Span).StartLinePosition.Line + 1;
            return SyntaxFactory.ParseStatement(Mark + "(" + line + "); ");
        }

        public override SyntaxNode VisitBlock(BlockSyntax node)
        {
            var visited = (BlockSyntax)base.VisitBlock(node);
            return visited.WithStatements(SyntaxFactory.List(Marked(node.Statements, visited.Statements)));
        }

        public override SyntaxNode VisitSwitchSection(SwitchSectionSyntax node)
        {
            var visited = (SwitchSectionSyntax)base.VisitSwitchSection(node);
            return visited.WithStatements(SyntaxFactory.List(Marked(node.Statements, visited.Statements)));
        }

        private IEnumerable<StatementSyntax> Marked(SyntaxList<StatementSyntax> own, SyntaxList<StatementSyntax> visited)
        {
            for (var i = 0; i < own.Count; i++)
            {
                yield return At(own[i]).WithLeadingTrivia(visited[i].GetLeadingTrivia());
                yield return visited[i].WithLeadingTrivia();
            }
        }

        public override SyntaxNode VisitObjectCreationExpression(ObjectCreationExpressionSyntax node)
        {
            return ScriptNew.Made((ObjectCreationExpressionSyntax)base.VisitObjectCreationExpression(node), _tree);
        }

        /// <summary>A body in braces of its own that begins with a mark, so that an empty one has one too.</summary>
        private StatementSyntax Body(StatementSyntax own, SyntaxNode visited)
        {
            return SyntaxFactory.Block(At(own), ((StatementSyntax)visited).WithoutTrailingTrivia())
                .WithTrailingTrivia(visited.GetTrailingTrivia());
        }

        public override SyntaxNode VisitWhileStatement(WhileStatementSyntax node)
        {
            var visited = (WhileStatementSyntax)base.VisitWhileStatement(node);
            return visited.WithStatement(Body(node.Statement, visited.Statement));
        }

        public override SyntaxNode VisitDoStatement(DoStatementSyntax node)
        {
            var visited = (DoStatementSyntax)base.VisitDoStatement(node);
            return visited.WithStatement(Body(node.Statement, visited.Statement));
        }

        public override SyntaxNode VisitForStatement(ForStatementSyntax node)
        {
            var visited = (ForStatementSyntax)base.VisitForStatement(node);
            return visited.WithStatement(Body(node.Statement, visited.Statement));
        }

        public override SyntaxNode VisitForEachStatement(ForEachStatementSyntax node)
        {
            var visited = (ForEachStatementSyntax)base.VisitForEachStatement(node);
            return visited.WithStatement(Body(node.Statement, visited.Statement));
        }

        public override SyntaxNode VisitForEachVariableStatement(ForEachVariableStatementSyntax node)
        {
            var visited = (ForEachVariableStatementSyntax)base.VisitForEachVariableStatement(node);
            return visited.WithStatement(Body(node.Statement, visited.Statement));
        }

        public override SyntaxNode VisitIfStatement(IfStatementSyntax node)
        {
            var visited = (IfStatementSyntax)base.VisitIfStatement(node);
            return node.Statement is BlockSyntax ? visited
                : visited.WithStatement(Body(node.Statement, visited.Statement));
        }

        public override SyntaxNode VisitElseClause(ElseClauseSyntax node)
        {
            var visited = (ElseClauseSyntax)base.VisitElseClause(node);
            return node.Statement is BlockSyntax || node.Statement is IfStatementSyntax ? visited
                : visited.WithStatement(Body(node.Statement, visited.Statement));
        }
    }
}
