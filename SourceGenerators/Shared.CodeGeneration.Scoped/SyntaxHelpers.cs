using System.Diagnostics.Contracts;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace Shared.CodeGeneration.Scoped;

internal static class Types
{
    public static PredefinedTypeSyntax Void { get; } = PredefinedType(Token(SyntaxKind.VoidKeyword));
    public static TypeSyntax Var { get; } =  IdentifierName("var");
    public static TypeSyntax Named(string name) => ParseTypeName(name);
}

internal static class New
{
    public static ObjectCreationExpressionSyntax Object(TypeSyntax type, params ArgumentSyntax[] arguments)
        => ObjectCreationExpression(type).WithArgumentList(ArgumentList(SeparatedList(arguments)));

    public static ImplicitObjectCreationExpressionSyntax Implicit(params ArgumentSyntax[] arguments)
        => ImplicitObjectCreationExpression()
            .WithArgumentList(ArgumentList(SeparatedList(arguments)));
}

internal static class Attribute
{
    public static AttributeSyntax ExcludeFromCodeCoverage { get; } = Create("ExcludeFromCodeCoverage");
    public static AttributeSyntax DebuggerNonUserCode { get; } = Create("DebuggerNonUserCode");

    public static AttributeSyntax GeneratedCode(string generatorName, System.Version version)
        => Create("GeneratedCode", arguments: [String(generatorName), String(version.ToString())]);
    public static AttributeSyntax[] CommonAttributes(string generatorName, System.Version version)
        => [ExcludeFromCodeCoverage, DebuggerNonUserCode, GeneratedCode(generatorName, version)];

    public static AttributeSyntax Create(string name, params AttributeArgumentSyntax[] arguments)
    {
        var attribute = Attribute(ParseName(name));
        return arguments.Length == 0
            ? attribute
            : attribute.WithArgumentList(AttributeArgumentList(SeparatedList(arguments)));
    }

    public static AttributeArgumentSyntax String(string value) =>
        AttributeArgument(LiteralExpression(SyntaxKind.StringLiteralExpression, Literal(value)));

    public static AttributeArgumentSyntax TypeOf(TypeSyntax type) => AttributeArgument(TypeOfExpression(type));
}

internal static class Literals
{
    [Pure]
    public static LiteralExpressionSyntax String(string value)
        => LiteralExpression(SyntaxKind.StringLiteralExpression, Literal(value));

    [Pure]
    public static LiteralExpressionSyntax Default { get; } = LiteralExpression(SyntaxKind.DefaultLiteralExpression);

    [Pure]
    public static LiteralExpressionSyntax Null { get; } = LiteralExpression(SyntaxKind.NullLiteralExpression);

    [Pure]
    public static DefaultExpressionSyntax DefaultOf(TypeSyntax type) => DefaultExpression(type);

    extension(ExpressionSyntax expression)
    {
        [Pure]
        public PostfixUnaryExpressionSyntax Exclamation
            => PostfixUnaryExpression(SyntaxKind.SuppressNullableWarningExpression,
                operand: expression.WithoutTrailingTrivia(),
                Token(SyntaxTriviaList.Empty, SyntaxKind.ExclamationToken, SyntaxTriviaList.Empty));
    }
}

internal static class Operators
{
    [Pure]
    public static InvocationExpressionSyntax NameOf(string value)
    {
        return InvocationExpression(IdentifierName("nameof"))
            .WithArgumentList(ArgumentList(
                SingletonSeparatedList( Argument(IdentifierName(value)))));
    }

    [Pure]
    public static TypeOfExpressionSyntax TypeOf(string value)
        => TypeOfExpression(IdentifierName(value));
}

internal static class Names
{
    /// <summary>event → @event, Spawn → Spawn.</summary>
    [Pure]
    public static IdentifierNameSyntax Id(string name)
        => IdentifierName(SyntaxFacts.GetKeywordKind(name) == SyntaxKind.None
            ? Identifier(name)
            : VerbatimIdentifier(default, name, name, default));
}

internal static class Arguments
{
    public static ArgumentSyntax Ref(ExpressionSyntax expression)
        => Argument(expression).WithRefKindKeyword(Token(SyntaxKind.RefKeyword));

    public static ArgumentSyntax Out(ExpressionSyntax expression)
        => Argument(expression).WithRefKindKeyword(Token(SyntaxKind.OutKeyword));

    public static ArgumentSyntax In(ExpressionSyntax expression)
        => Argument(expression).WithRefKindKeyword(Token(SyntaxKind.InKeyword));

    /// <summary>name: expression</summary>
    public static ArgumentSyntax Named(string name, ExpressionSyntax expression)
        => Argument(expression).WithNameColon(NameColon(name));
}

/// <summary>Preprocessor directives are ordinary Roslyn trivia; none of them mention Unity.</summary>
internal static class Directive
{
    private static SyntaxTrivia Empty { get; } = Whitespace("");

    public static SyntaxTrivia If(string symbol) => Trivia(IfDirectiveTrivia(IdentifierName(symbol), isActive: true, branchTaken: true, conditionValue: true));
    public static SyntaxTrivia Else { get; } = Trivia(ElseDirectiveTrivia(isActive: true, branchTaken: true));
    public static SyntaxTrivia EndIf { get; } = Trivia(EndIfDirectiveTrivia(true));
    public static SyntaxTrivia Define(string symbol) => Trivia(DefineDirectiveTrivia(symbol, true));
    public static SyntaxTrivia NullableEnable { get; } = Trivia(NullableDirectiveTrivia(Token(SyntaxKind.EnableKeyword), true));
    public static SyntaxTrivia NullableDisable { get; } = Trivia(NullableDirectiveTrivia(Token(SyntaxKind.DisableKeyword), true));

    public static SyntaxTrivia When(this SyntaxTrivia definition, bool condition) => condition
        ? definition
        : Empty;
}

internal static class Comment
{
    [Pure]
    public static SyntaxTrivia AutoGenerated { get; } = Comment("// <auto-generated/>");
}

/// <remarks>
/// Each mark is plain spacing that carries an annotation, so it never shows up in the text.
/// Renderer finds it by the annotation and puts it into effect.
/// </remarks>
internal static class Line
{
    public const string BlankKind = "Line.Blank";
    public const string JoinKind = "Line.Join";
    public const int MaxLength = 120;

    /// <summary>
    /// The only line break of the generated code, the same on every platform.
    /// </summary>
    public static SyntaxTrivia Break { get; } = LineFeed;

    /// <summary>
    /// Adds a single blank line.
    /// </summary>
    public static SyntaxTrivia Blank { get; } = LineFeed.WithAdditionalAnnotations(new SyntaxAnnotation(BlankKind));

    public static SyntaxAnnotation Always { get; } = new(JoinKind);

    /// <summary>
    /// Leads a node that stays on the line of the token before it.
    /// </summary>
    public static SyntaxTrivia Join { get; } = Space.WithAdditionalAnnotations(Always);

    /// <summary>
    /// Same as <see cref="Join"/>, unless the joined line would be longer than <see cref="MaxLength"/>.
    /// </summary>
    public static SyntaxTrivia JoinIfFits { get; } = Space.WithAdditionalAnnotations(new SyntaxAnnotation(JoinKind));
}
