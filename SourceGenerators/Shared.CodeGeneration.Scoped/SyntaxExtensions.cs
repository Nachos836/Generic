using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Diagnostics.Contracts;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace Shared.CodeGeneration.Scoped;

/// <summary>Small, immutable builders around Roslyn syntax nodes.</summary>
internal static class SyntaxExtensions
{
    private static FrozenSet<SyntaxKind> AccessModifiers { get; } = new[]
    {
        SyntaxKind.PublicKeyword,
        SyntaxKind.PrivateKeyword,
        SyntaxKind.ProtectedKeyword,
        SyntaxKind.InternalKeyword
    }.ToFrozenSet();

    extension<TMember>(TMember member) where TMember : MemberDeclarationSyntax
    {
        [Pure] public TMember Public => member.WithAccessibility(SyntaxKind.PublicKeyword);
        [Pure] public TMember Internal => member.WithAccessibility(SyntaxKind.InternalKeyword);
        [Pure] public TMember Private => member.WithAccessibility(SyntaxKind.PrivateKeyword);
        [Pure] public TMember Protected => member.WithAccessibility(SyntaxKind.ProtectedKeyword);
        [Pure] public TMember PublicWhen(bool condition) => condition ? member.Public : member;
        [Pure] public TMember InternalWhen(bool condition) => condition ? member.Internal : member;
        [Pure] public TMember PrivateWhen(bool condition) => condition ? member.Private : member;
        [Pure] public TMember ProtectedWhen(bool condition) => condition ? member.Protected : member;
        [Pure] public TMember Sealed => member.WithModifier(SyntaxKind.SealedKeyword);
        [Pure] public TMember Partial => member.WithModifier(SyntaxKind.PartialKeyword);
        [Pure] public TMember Override => member.WithModifier(SyntaxKind.OverrideKeyword);
        [Pure] public TMember Static => member.WithModifier(SyntaxKind.StaticKeyword);
        [Pure] public TMember SealedWhen(bool condition) => condition ? member.Sealed : member;
        [Pure] public TMember PartialWhen(bool condition) => condition ? member.Partial : member;
        [Pure] public TMember OverrideWhen(bool condition) => condition ? member.Override : member;
        [Pure] public TMember StaticWhen(bool condition) => condition ? member.Static : member;

        [Pure]
        public TMember AddAttribute(AttributeSyntax attribute)
            => (TMember)member.AddAttributeLists(AttributeList(SingletonSeparatedList(attribute)));

        [Pure]
        public TMember AddAttributes(params AttributeSyntax[] attributes)
        {
            return (TMember)member.AddAttributeLists([
                .. attributes.Select(static attribute => AttributeList(SingletonSeparatedList(attribute)))
            ]);
        }

        [Pure]
        private TMember WithAccessibility(SyntaxKind keyword)
        {
            var modifiers = member.Modifiers
                .Where(static token => !AccessModifiers.Contains(token.Kind()))
                .Append(Token(keyword));
            return (TMember)member.WithModifiers(TokenList(modifiers));
        }

        [Pure]
        private TMember WithModifier(SyntaxKind keyword)
            => member.Modifiers.Any(token => token.IsKind(keyword))
                ? member
                : (TMember)member.WithModifiers(member.Modifiers.Add(Token(keyword)));
    }

    extension<TType>(TType type) where TType : TypeDeclarationSyntax
    {
        [Pure]
        public TType AddBaseType(TypeSyntax baseType)
            => (TType)type.AddBaseListTypes(SimpleBaseType(baseType));
    }

    extension(CompilationUnitSyntax compilation)
    {
        [Pure]
        public CompilationUnitSyntax AddNamespace(string name, Func<NamespaceDeclarationSyntax, NamespaceDeclarationSyntax> build)
        {
            var global = string.IsNullOrWhiteSpace(name);
            var @namespace = build(NamespaceDeclaration(ParseName(global ? "_" : name)));

            return global
                ? compilation
                    .AddExterns([.. @namespace.Externs])
                    .AddUsings([.. @namespace.Usings])
                    .AddMembers([.. @namespace.Members])
                : compilation.AddMembers(@namespace);
        }
    }

    extension(NamespaceDeclarationSyntax @namespace)
    {
        [Pure]
        public NamespaceDeclarationSyntax AddClass(string name, Func<ClassDeclarationSyntax, ClassDeclarationSyntax> build)
            => @namespace.AddMembers(build(ClassDeclaration(name)));
    }

    extension(ClassDeclarationSyntax @class)
    {
        [Pure]
        public ClassDeclarationSyntax AddClass(string name, Func<ClassDeclarationSyntax, ClassDeclarationSyntax> build)
            => @class.AddMembers(build(ClassDeclaration(name)));

        [Pure]
        public ClassDeclarationSyntax AddMethod(TypeSyntax returnType, string name, Func<MethodDeclarationSyntax, MethodDeclarationSyntax> build)
            => @class.AddMembers(build(MethodDeclaration(returnType, Identifier(name))));

        [Pure]
        public ClassDeclarationSyntax BlankLine
        {
            get
            {
                if (@class.Members.Count == 0) return @class;

                var last = @class.Members.Last();
                return @class.ReplaceNode(last, last.WithTrailingTrivia(last.GetTrailingTrivia().Add(Line.HardBlank)));
            }
        }
    }

    extension<TSyntax>(TSyntax syntaxNode) where TSyntax : CSharpSyntaxNode
    {
        [Pure]
        public TSyntax Aggregate<T>(IEnumerable<T> income, Func<TSyntax, T, TSyntax> build)
            => income.Aggregate(syntaxNode, build);

        [Pure]
        public TSyntax When(bool condition, Func<TSyntax, TSyntax> then, Func<TSyntax, TSyntax> or)
            => condition ? then(syntaxNode) : or(syntaxNode);

        [Pure]
        public TSyntax When(bool condition, Func<TSyntax, TSyntax> then)
            => condition ? then(syntaxNode) : syntaxNode;
    }

    extension(MethodDeclarationSyntax method)
    {
        [Pure]
        public MethodDeclarationSyntax AddParameter(TypeSyntax type, string name, Func<ParameterSyntax, ParameterSyntax>? build = null)
        {
            var parameter = Parameter(Identifier(name)).WithType(type);
            if (build != null) parameter = build(parameter);
            return method.AddParameterListParameters(parameter);
        }

        [Pure]
        public MethodDeclarationSyntax AddParameter(TypeSyntax type, IdentifierNameSyntax identifier, Func<ParameterSyntax, ParameterSyntax>? build = null)
        {
            var parameter = Parameter(identifier.Identifier).WithType(type);
            if (build != null) parameter = build(parameter);
            return method.AddParameterListParameters(parameter);
        }

        [Pure]
        public MethodDeclarationSyntax AddBody(Func<BlockSyntax, BlockSyntax> build)
            => method.WithBody(build(Block())).WithSemicolonToken(Token(SyntaxKind.None));

        [Pure]
        public MethodDeclarationSyntax WithoutBody
            => method.WithBody(null).WithExpressionBody(null).WithSemicolonToken(Token(SyntaxKind.SemicolonToken));
    }

    extension(ParameterSyntax parameter)
    {
        [Pure] public ParameterSyntax Ref => parameter.WithModifiers(TokenList(Token(SyntaxKind.RefKeyword)));
        [Pure] public ParameterSyntax Out => parameter.WithModifiers(TokenList(Token(SyntaxKind.OutKeyword)));
        [Pure] public ParameterSyntax In => parameter.WithModifiers(TokenList(Token(SyntaxKind.InKeyword)));
    }

    public static readonly SyntaxAnnotation Phantom = new("comment-phantom");

    extension(BlockSyntax block)
    {
        [Pure]
        public BlockSyntax AddStatement(StatementSyntax statement)
            => block.AddStatements(statement);

        [Pure]
        public BlockSyntax AddExpression(ExpressionSyntax expression)
            => block.AddStatement(ExpressionStatement(expression));

        [Pure]
        public BlockSyntax AddLocal(string name, ExpressionSyntax initializer)
            => block.AddLocal(Types.Var, name, initializer);

        [Pure]
        public BlockSyntax AddLocal(IdentifierNameSyntax identifier, ExpressionSyntax initializer)
            => block.AddLocal(Types.Var, identifier, initializer);

        [Pure]
        public BlockSyntax AddLocal(TypeSyntax type, string name, ExpressionSyntax initializer)
        {
            var declaration = LocalDeclarationStatement(
                VariableDeclaration(type, SingletonSeparatedList(
                    VariableDeclarator(Identifier(name)).WithInitializer(EqualsValueClause(initializer)))));
            return block.AddStatement(declaration);
        }

        [Pure]
        public BlockSyntax AddLocal(TypeSyntax type, IdentifierNameSyntax identifier, ExpressionSyntax initializer)
        {
            var declaration = LocalDeclarationStatement(
                VariableDeclaration(type, SingletonSeparatedList(
                    VariableDeclarator(identifier.Identifier).WithInitializer(EqualsValueClause(initializer)))));
            return block.AddStatement(declaration);
        }

        /// <summary>Adds a blank line after the previous statement. Formatting is normalized later.</summary>
        [Pure]
        public BlockSyntax BlankLine
        {
            get
            {
                if (block.Statements.Count == 0) return block;

                var last = block.Statements.Last();
                return block.ReplaceNode(last, last.WithTrailingTrivia(last.GetTrailingTrivia().Add(Line.HardBlank)));
            }
        }

        [Pure]
        public BlockSyntax AddComment(string comment)
            => block.AddStatement(ExpressionStatement(
                ParenthesizedExpression(MissingToken(SyntaxKind.OpenParenToken),
                    expression:IdentifierName(MissingToken(SyntaxKind.IdentifierToken)),
                    closeParenToken: MissingToken(SyntaxKind.CloseParenToken)
                        .WithLeadingTrivia(Comment(comment), ElasticCarriageReturnLineFeed)),
                    MissingToken(SyntaxKind.SemicolonToken)));

        [Pure]
        public BlockSyntax ReturnValue(ExpressionSyntax expression)
            => block.AddStatement(ReturnStatement(expression));

        [Pure]
        public BlockSyntax Return => block.AddStatement(ReturnStatement());
    }

    extension(ExpressionSyntax expression)
    {
        /// <summary>Invokes this expression as a function: expr(args).</summary>
        [Pure]
        public InvocationExpressionSyntax Invoke(params ExpressionSyntax[] arguments)
            => expression.InvokeWithArguments(arguments.Select(Argument).ToArray());

        [Pure]
        public InvocationExpressionSyntax InvokeWithArguments(params ArgumentSyntax[] arguments)
            => InvocationExpression(expression, ArgumentList(SeparatedList(arguments)));

        /// <summary>Invokes a member: expr.methodName(args).</summary>
        [Pure]
        public InvocationExpressionSyntax Call(string methodName, params ExpressionSyntax[] arguments)
            => expression.CallWithArguments(methodName, arguments.Select(Argument).ToArray());

        [Pure]
        public InvocationExpressionSyntax CallWithArguments(string methodName, params ArgumentSyntax[] arguments)
            => InvocationExpression(
                MemberAccessExpression(SyntaxKind.SimpleMemberAccessExpression, expression, Names.Id(methodName)),
                ArgumentList(SeparatedList(arguments)));
    }

    extension(ExpressionSyntax expression)
    {
        /// <summary>() => expression</summary>
        [Pure]
        public ParenthesizedLambdaExpressionSyntax Lambda()
            => ParenthesizedLambdaExpression(expression);

        /// <summary>(parameter) => expression</summary>
        [Pure]
        public ParenthesizedLambdaExpressionSyntax Lambda(string parameter)
            => ParenthesizedLambdaExpression(
                ParameterList(SingletonSeparatedList(Parameter(Names.Id(parameter).GetFirstToken()))), expression);
    }

    extension(ObjectCreationExpressionSyntax creation)
    {
        /// <summary>new T(args..., arguments)</summary>
        [Pure]
        public ObjectCreationExpressionSyntax Arg(params ExpressionSyntax[] arguments)
            => creation.WithArgumentList((creation.ArgumentList ?? ArgumentList())
                .AddArguments([.. arguments.Select(Argument)]));

        /// <summary>new T(...) { name = value }</summary>
        [Pure]
        public ObjectCreationExpressionSyntax Set(string name, ExpressionSyntax value)
            => creation.WithInitializer(
                (creation.Initializer ?? InitializerExpression(SyntaxKind.ObjectInitializerExpression))
                .AddExpressions(AssignmentExpression(
                    SyntaxKind.SimpleAssignmentExpression, Names.Id(name), value)));
    }
}
