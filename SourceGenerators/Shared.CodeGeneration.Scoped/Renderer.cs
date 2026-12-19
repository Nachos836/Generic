using System.Collections.Generic;
using System.Collections.Immutable;
using System.Diagnostics.Contracts;
using System.Globalization;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace Shared.CodeGeneration.Scoped;

internal static class Renderer
{
    extension(CompilationUnitSyntax unit)
    {
        public string Render() => unit.MarkTokens()
            .NormalizeWhitespace(eol: Line.Break.ToFullString())
            .AddBlankLines()
            .JoinLines()
            .Accept(PostfixExclamationRewriter.Instance)!
            .ToFullString();
    }
}

file sealed class PostfixExclamationRewriter : CSharpSyntaxRewriter
{
    public static CSharpSyntaxRewriter Instance { get; } = new PostfixExclamationRewriter();

    public override SyntaxNode? VisitPostfixUnaryExpression(PostfixUnaryExpressionSyntax node)
    {
        if (node.IsKind(SyntaxKind.SuppressNullableWarningExpression))
        {
            return node
                .WithOperand(node.Operand.WithoutTrailingTrivia())
                .WithOperatorToken(node.OperatorToken.WithLeadingTrivia(SyntaxTriviaList.Empty));
        }

        return base.VisitPostfixUnaryExpression(node);
    }
}

/// <remarks>
/// The normalizer drops spacing trivia along with the marks on it, yet keeps the annotations of tokens.
/// So the marks move to their tokens first, and take effect once the code is normalized.
/// </remarks>
file static class RendererExtensions
{
    private const string BlankBeforeToken = "Line.Blank.Leading";
    private const string BlankAfterToken = "Line.Blank.Trailing";

    extension<TNode>(TNode node) where TNode : SyntaxNode
    {
        [Pure]
        public TNode MarkTokens()
        {
            var marked = node.DescendantTokens()
                .Where(static token => token.LeadingTrivia.Any(IsMark) || token.TrailingTrivia.Any(IsMark));

            return node.ReplaceTokens(marked, computeReplacementToken: static (_, rewritten) => rewritten
                .WithAdditionalAnnotations(
                [
                    .. FindBlankLines(rewritten.LeadingTrivia, BlankBeforeToken),
                    .. FindBlankLines(rewritten.TrailingTrivia, BlankAfterToken),
                    .. rewritten.LeadingTrivia.SelectMany(static trivia => trivia.GetAnnotations(Line.JoinKind))
                ]));
        }

        [Pure]
        public TNode AddBlankLines()
        {
            var marked = node.DescendantTokens()
                .Where(static token => token.HasAnnotations(BlankBeforeToken) || token.HasAnnotations(BlankAfterToken));

            return node.ReplaceTokens(marked, computeReplacementToken: static (_, rewritten) => rewritten
                .WithLeadingTrivia(InsertBlankLines(rewritten.LeadingTrivia, rewritten.GetAnnotations(BlankBeforeToken)))
                .WithTrailingTrivia(InsertBlankLines(rewritten.TrailingTrivia, rewritten.GetAnnotations(BlankAfterToken))));
        }

        /// <summary>Joins the marked lines, unless a comment or a directive stands between them.</summary>
        [Pure]
        public TNode JoinLines()
        {
            var lines = node.GetText().Lines;
            var joined = node.DescendantTokens()
                .Where(token => token.HasAnnotations(Line.JoinKind) && CanJoin(token, lines))
                .ToImmutableHashSet();
            var previous = joined.Select(static token => token.GetPreviousToken())
                .ToImmutableHashSet();

            return node.ReplaceTokens(joined.Union(previous), computeReplacementToken: (original, rewritten) =>
            {
                if (joined.Contains(original)) rewritten = rewritten.WithLeadingTrivia(SyntaxTriviaList.Empty);
                if (previous.Contains(original)) rewritten = rewritten.WithTrailingTrivia(Space);

                return rewritten;
            });
        }
    }

    private static bool IsMark(SyntaxTrivia trivia)
        => trivia.HasAnnotations(Line.BlankKind) || trivia.HasAnnotations(Line.JoinKind);

    private static bool IsSpacing(SyntaxTrivia trivia) => trivia.FullSpan.Length == 0
        || trivia.IsKind(SyntaxKind.WhitespaceTrivia)
        || trivia.IsKind(SyntaxKind.EndOfLineTrivia);

    /// <summary>Remembers each blank line by the number of comments and directives before it.</summary>
    private static IEnumerable<SyntaxAnnotation> FindBlankLines(SyntaxTriviaList triviaList, string kind)
        => triviaList.Select((trivia, index) => (Trivia: trivia, Index: index))
            .Where(static item => item.Trivia.HasAnnotations(Line.BlankKind))
            .Select(item => triviaList.Take(item.Index).Count(static trivia => IsSpacing(trivia) is false))
            .Select(position => new SyntaxAnnotation(kind, position.ToString(CultureInfo.InvariantCulture)));

    private static SyntaxTriviaList InsertBlankLines(SyntaxTriviaList triviaList, IEnumerable<SyntaxAnnotation> blankLines)
    {
        var positions = blankLines.Select(static blank => int.Parse(blank.Data!, CultureInfo.InvariantCulture))
            .ToImmutableHashSet();
        var result = new List<SyntaxTrivia>(triviaList.Count + positions.Count);
        var position = 0;

        foreach (var trivia in triviaList)
        {
            if (IsSpacing(trivia) is false) InsertAt(position++);

            result.Add(trivia);
        }

        InsertAt(position);

        return TriviaList(result);

        void InsertAt(int current)
        {
            if (positions.Contains(current) is false) return;

            var indented = result.Count > 0 && result.Last().IsKind(SyntaxKind.WhitespaceTrivia);
            result.Insert(indented ? result.Count - 1 : result.Count, Line.Break);
        }
    }

    private static bool CanJoin(SyntaxToken token, TextLineCollection lines)
    {
        var previous = token.GetPreviousToken();

        if (previous.TrailingTrivia.Concat(token.LeadingTrivia).All(IsSpacing) is false) return false;
        if (token.HasAnnotation(Line.Always)) return true;

        var before = previous.Span.End - lines.GetLineFromPosition(previous.SpanStart).Start;
        var after = lines.GetLineFromPosition(token.SpanStart).End - token.SpanStart;

        return before + Space.FullSpan.Length + after <= Line.MaxLength;
    }
}
