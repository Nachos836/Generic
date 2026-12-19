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
        [Pure] public TMember Sealed => member.WithModifier(SyntaxKind.SealedKeyword);
        [Pure] public TMember Partial => member.WithModifier(SyntaxKind.PartialKeyword);
        [Pure] public TMember Override => member.WithModifier(SyntaxKind.OverrideKeyword);
        [Pure] public TMember Static => member.WithModifier(SyntaxKind.StaticKeyword);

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

        [Pure]
        public NamespaceDeclarationSyntax AddStruct(string name, Func<StructDeclarationSyntax, StructDeclarationSyntax> build)
            => @namespace.AddMembers(build(StructDeclaration(name)));

        [Pure]
        public NamespaceDeclarationSyntax AddInterface(string name, Func<InterfaceDeclarationSyntax, InterfaceDeclarationSyntax> build)
            => @namespace.AddMembers(build(InterfaceDeclaration(name)));

        [Pure]
        public NamespaceDeclarationSyntax AddUsingAlias(string name, string fullName)
            => @namespace.AddUsings(UsingDirective(
                NameEquals(IdentifierName(name)),
                ParseName("global::" + fullName)));
    }

    extension(StructDeclarationSyntax @struct)
    {
        [Pure] public StructDeclarationSyntax Readonly => @struct.WithModifiers(
            @struct.Modifiers.Add(Token(SyntaxKind.ReadOnlyKeyword)));

        [Pure]
        public StructDeclarationSyntax AddInterface(string name, Func<InterfaceDeclarationSyntax, InterfaceDeclarationSyntax> build)
            => @struct.AddMembers(build(InterfaceDeclaration(name)));
    }

    extension(ClassDeclarationSyntax @class)
    {
        [Pure] public ClassDeclarationSyntax Readonly => @class.WithModifiers(
            @class.Modifiers.Add(Token(SyntaxKind.ReadOnlyKeyword)));
    }

    internal static class Constraints
    {
        [Pure]
        public static TypeConstraintSyntax Unmanaged =>
            TypeConstraint(IdentifierName("unmanaged"));

        [Pure]
        public static TypeConstraintSyntax Type(string name) => TypeConstraint(ParseTypeName(name));
    }

    extension(InterfaceDeclarationSyntax @interface)
    {
        [Pure]
        public InterfaceDeclarationSyntax AddMethod(TypeSyntax returnType, string name,
            Func<MethodDeclarationSyntax, MethodDeclarationSyntax>? build = null)
        {
            var method = MethodDeclaration(returnType, Identifier(name))
                .WithoutBody;
            return @interface.AddMembers(build is null ? method : build(method));
        }

        [Pure]
        public InterfaceDeclarationSyntax BlankLine
        {
            get
            {
                if (@interface.Members.Count == 0) return @interface;

                var last = @interface.Members.Last();
                return @interface.ReplaceNode(last, last.WithTrailingTrivia(last.GetTrailingTrivia().Add(Line.Blank)));
            }
        }

        [Pure]
        public InterfaceDeclarationSyntax Generic(params string[] typeArguments)
            => @interface.WithTypeParameterList(TypeParameterList(SeparatedList(
                typeArguments.Select(argument => TypeParameter(Identifier(argument))))));

        [Pure]
        public InterfaceDeclarationSyntax GenericWithVariance(string typeArgument, SyntaxKind varianceKind)
            => @interface.WithTypeParameterList(TypeParameterList(
                SingletonSeparatedList(TypeParameter(Identifier(typeArgument))
                    .WithVarianceKeyword(Token(varianceKind)))));

        [Pure]
        public InterfaceDeclarationSyntax GenericWithConstraints(string typeArgument, SyntaxKind varianceKind, params string[] constraints)
        {
            var constraintClauses = constraints.Length == 0
                ? default(SyntaxList<TypeParameterConstraintClauseSyntax>)
                : SyntaxFactory.SingletonList(
                    TypeParameterConstraintClause(IdentifierName(typeArgument),
                        SeparatedList(constraints.Select(c => c == "unmanaged"
                            ? (TypeParameterConstraintSyntax)Constraints.Unmanaged
                            : Constraints.Type(c)))));

            return @interface.GenericWithVariance(typeArgument, varianceKind)
                .WithConstraintClauses(constraintClauses);
        }
    }

    extension(ParameterSyntax parameter)
    {
        [Pure] public ParameterSyntax Ref => parameter.WithModifiers(TokenList(Token(SyntaxKind.RefKeyword)));
        [Pure] public ParameterSyntax Out => parameter.WithModifiers(TokenList(Token(SyntaxKind.OutKeyword)));
        [Pure] public ParameterSyntax In => parameter.WithModifiers(TokenList(Token(SyntaxKind.InKeyword)));
    }

    extension(MethodDeclarationSyntax method)
    {
        [Pure]
        public MethodDeclarationSyntax ExplicitInterface(string interfaceName)
            => method.WithExplicitInterfaceSpecifier(ExplicitInterfaceSpecifier(ParseName(interfaceName)));

        [Pure]
        public MethodDeclarationSyntax WithExpressionBodyAndSemicolon(ExpressionSyntax expression)
            => method.WithBody(null).WithExpressionBody(ArrowExpressionClause(expression))
                .WithSemicolonToken(Token(SyntaxKind.SemicolonToken));

        [Pure] public MethodDeclarationSyntax Unsafe => method.WithModifiers(
            method.Modifiers.Add(Token(SyntaxKind.UnsafeKeyword)));

        [Pure] public MethodDeclarationSyntax New
        {
            get
            {
                if (method.Modifiers.Any(static token => token.IsKind(SyntaxKind.NewKeyword))) return method;

                var insertionIndex = method.Modifiers.TakeWhile(static token => AccessModifiers.Contains(token.Kind()))
                    .Count();
                return method.WithModifiers(method.Modifiers.Insert(insertionIndex, Token(SyntaxKind.NewKeyword)));
            }
        }

        [Pure] public MethodDeclarationSyntax Readonly => method.WithModifiers(
            method.Modifiers.Add(Token(SyntaxKind.ReadOnlyKeyword)));

        [Pure]
        public MethodDeclarationSyntax RefReadonly(TypeSyntax type)
            => method.WithReturnType(RefType(Token(SyntaxKind.RefKeyword), Token(SyntaxKind.ReadOnlyKeyword), type));

        [Pure]
        public MethodDeclarationSyntax Generic(params string[] typeArguments)
            => method.WithTypeParameterList(TypeParameterList(SeparatedList(typeArguments.Select(
                argument => TypeParameter(Identifier(argument))))));

        [Pure]
        public MethodDeclarationSyntax Where(string interfaceName)
            => method.AddConstraintClauses(TypeParameterConstraintClause(IdentifierName("TItem"),
                SeparatedList<TypeParameterConstraintSyntax>([
                    Constraints.Unmanaged,
                    Constraints.Type(interfaceName)
                ]))
                .WithLeadingTrivia(Line.JoinIfFits));

        [Pure]
        public MethodDeclarationSyntax WhereResult()
            => method.AddConstraintClauses(TypeParameterConstraintClause(IdentifierName("TResult"),
                SeparatedList<TypeParameterConstraintSyntax>([
                    Constraints.Unmanaged,
                    Constraints.Type("IItem")
                ])));

        [Pure]
        public MethodDeclarationSyntax With(ExpressionSyntax expression)
            => method.WithBody(null).WithExpressionBody(ArrowExpressionClause(expression))
                .WithSemicolonToken(Token(SyntaxKind.SemicolonToken));
    }

    extension(ClassDeclarationSyntax @class)
    {
        [Pure]
        public ClassDeclarationSyntax WhereItem(string interfaceName)
            => @class.AddConstraintClauses(TypeParameterConstraintClause(IdentifierName("TItem"),
                SeparatedList<TypeParameterConstraintSyntax>([
                    Constraints.Unmanaged,
                    Constraints.Type(interfaceName)
                ]))
                .WithLeadingTrivia(Line.JoinIfFits));
    }

    extension(CompilationUnitSyntax compilation)
    {
        [Pure]
        public CompilationUnitSyntax AddUsingStatic(string name)
            => compilation.AddUsings(UsingDirective(
                Token(SyntaxKind.None), Token(SyntaxKind.UsingKeyword), Token(SyntaxKind.StaticKeyword),
                null, ParseName(name), Token(SyntaxKind.SemicolonToken)));
    }

    extension(BlockSyntax block)
    {
        [Pure]
        public BlockSyntax AddRefLocal(string name, ExpressionSyntax value)
            => block.AddStatement(LocalDeclarationStatement(
                TokenList(Token(SyntaxKind.RefKeyword)),
                VariableDeclaration(Types.Var,
                    SingletonSeparatedList(VariableDeclarator(Identifier(name))
                        .WithInitializer(EqualsValueClause(value))))));

        /// <summary>ref readonly var name = ref value;</summary>
        [Pure]
        public BlockSyntax AddRefReadonlyLocal(string name, ExpressionSyntax value)
            => block.AddLocal(RefType(Token(SyntaxKind.RefKeyword), Token(SyntaxKind.ReadOnlyKeyword), Types.Var), name, value.Ref);

        [Pure]
        public BlockSyntax AddPointerLocal(string typeName, string name, ExpressionSyntax value)
            => block.AddStatement(LocalDeclarationStatement(
                VariableDeclaration(ParseTypeName(typeName + "*"),
                    SingletonSeparatedList(VariableDeclarator(Identifier(name))
                        .WithInitializer(EqualsValueClause(value))))));
    }

    extension(ExpressionSyntax expression)
    {
        [Pure] public RefExpressionSyntax Ref => RefExpression(expression);
    }

    extension(NamespaceDeclarationSyntax @namespace)
    {
        [Pure]
        public NamespaceDeclarationSyntax AddUsingAliases(IEnumerable<(string Name, string FullName)> aliases)
            => @namespace.AddUsings([
                .. aliases.Where(static alias => alias.Name != alias.FullName)
                    .Select(static alias => UsingDirective(
                        NameEquals(IdentifierName(alias.Name)),
                        ParseName("global::" + alias.FullName)))
            ]);
    }

    extension(ClassDeclarationSyntax @class)
    {
        [Pure]
        public ClassDeclarationSyntax Generic(params string[] typeArguments)
            => @class.WithTypeParameterList(TypeParameterList(SeparatedList(
                typeArguments.Select(argument => TypeParameter(Identifier(argument))))));

        [Pure]
        public ClassDeclarationSyntax AddField(TypeSyntax type, string name,
            Func<FieldDeclarationSyntax, FieldDeclarationSyntax>? build = null)
        {
            var field = FieldDeclaration(VariableDeclaration(type,
                SingletonSeparatedList(VariableDeclarator(Identifier(name)))));
            return @class.AddMembers(build is null ? field : build(field));
        }

        [Pure]
        public ClassDeclarationSyntax AddEvent(TypeSyntax type, string name,
            Func<EventFieldDeclarationSyntax, EventFieldDeclarationSyntax>? build = null)
        {
            var @event = EventFieldDeclaration(VariableDeclaration(type,
                SingletonSeparatedList(VariableDeclarator(Identifier(name)))));
            return @class.AddMembers(build is null ? @event : build(@event));
        }

        [Pure]
        public ClassDeclarationSyntax AddConstructor(string name,
            Func<ConstructorDeclarationSyntax, ConstructorDeclarationSyntax> build)
            => @class.AddMembers(build(ConstructorDeclaration(name)));

        [Pure]
        public ClassDeclarationSyntax AddClass(string name, Func<ClassDeclarationSyntax, ClassDeclarationSyntax> build)
            => @class.AddMembers(build(ClassDeclaration(name)));

        [Pure]
        public ClassDeclarationSyntax AddMethod(TypeSyntax returnType, string name,
            Func<MethodDeclarationSyntax, MethodDeclarationSyntax> build)
            => @class.AddMembers(build(MethodDeclaration(returnType, Identifier(name))));

        [Pure]
        public ClassDeclarationSyntax BlankLine
        {
            get
            {
                if (@class.Members.Count == 0) return @class;

                var last = @class.Members.Last();
                return @class.ReplaceNode(last, last.WithTrailingTrivia(last.GetTrailingTrivia().Add(Line.Blank)));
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

    extension(BlockSyntax block)
    {
        [Pure]
        public BlockSyntax If
        (
            ExpressionSyntax condition,
            StatementSyntax statement,
            Func<IfStatementSyntax, IfStatementSyntax>? modify = null
        ) {
            var ifStatement = IfStatement(condition, statement);
            if (modify != null)
                ifStatement = modify(ifStatement);

            return block.AddStatement(ifStatement);
        }

        /// <summary>if (condition) return value;</summary>
        [Pure]
        public BlockSyntax ReturnIf(ExpressionSyntax condition, ExpressionSyntax value)
            => block.If(condition, ReturnStatement(value).WithLeadingTrivia(Line.Join));

        /// <summary>foreach (var name in source) { ... }</summary>
        [Pure]
        public BlockSyntax ForEach(string name, ExpressionSyntax source, Func<BlockSyntax, BlockSyntax> build)
            => block.AddStatement(ForEachStatement(Types.Var, Identifier(name), source, build(Block())));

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
                return block.ReplaceNode(last, last.WithTrailingTrivia(last.GetTrailingTrivia().Add(Line.Blank)));
            }
        }

        [Pure]
        public BlockSyntax AddAssignment(ExpressionSyntax left, ExpressionSyntax right)
            => block.AddExpression(AssignmentExpression(SyntaxKind.SimpleAssignmentExpression, left, right));

        [Pure]
        public BlockSyntax AddDefault(ExpressionSyntax left)
            => block.AddAssignment(left, LiteralExpression(SyntaxKind.DefaultLiteralExpression));

        [Pure]
        public BlockSyntax AddDefault(ExpressionSyntax left, TypeSyntax type)
            => block.AddAssignment(left, DefaultExpression(type));

        [Pure]
        public BlockSyntax AddTypeCheck(string itemName, ExpressionSyntax returnValue)
            => block.ReturnIf(BinaryExpression(SyntaxKind.EqualsExpression,
                TypeOfExpression(Types.Named("TItem")), TypeOfExpression(Types.Named(itemName))), returnValue);

        [Pure]
        public BlockSyntax AddComment(string comment)
            => block.AddStatement(ExpressionStatement(
                ParenthesizedExpression(MissingToken(SyntaxKind.OpenParenToken),
                    expression:IdentifierName(MissingToken(SyntaxKind.IdentifierToken)),
                    closeParenToken: MissingToken(SyntaxKind.CloseParenToken)
                        .WithLeadingTrivia(Comment(comment), Line.Break)),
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

        /// <summary>Invokes a member unless this expression is null: expr?.methodName(args).</summary>
        [Pure]
        public ConditionalAccessExpressionSyntax CallConditional(string methodName, params ExpressionSyntax[] arguments)
            => ConditionalAccessExpression(expression, InvocationExpression(
                MemberBindingExpression(Names.Id(methodName)),
                ArgumentList(SeparatedList(arguments.Select(Argument)))));
    }

    extension(ExpressionSyntax expression)
    {
        /// <summary>expr is false</summary>
        [Pure]
        public BinaryExpressionSyntax IsFalse => BinaryExpression(
            SyntaxKind.IsExpression, expression, false.ToLiteralExpression());

        /// <summary>expr.name</summary>
        [Pure]
        public MemberAccessExpressionSyntax Member(string name)
            => MemberAccessExpression(SyntaxKind.SimpleMemberAccessExpression, expression, Names.Id(name));

        [Pure]
        public CastExpressionSyntax Cast(string name)
            => CastExpression(Types.Named(name), expression);

        /// <summary>expr switch { ... }</summary>
        [Pure]
        public SwitchExpressionSyntax Switch(params SwitchExpressionArmSyntax[] arms)
            => SwitchExpression(expression, SeparatedList(arms));

        /// <summary>switch (expr) { ... }</summary>
        [Pure]
        public SwitchStatementSyntax SwitchStatement(params SwitchSectionSyntax[] sections)
            => SyntaxFactory.SwitchStatement(expression, List(sections));

        /// <summary>expr{T...}(args...)</summary>
        [Pure]
        public InvocationExpressionSyntax CallGeneric(string[] typeArguments,
            params ArgumentSyntax[] arguments)
        {
            ExpressionSyntax method = expression is MemberAccessExpressionSyntax member
                ? member.WithName(GenericName(member.Name.Identifier)
                    .WithTypeArgumentList(TypeArgumentList(SeparatedList(
                        typeArguments.Select(Types.Named)))))
                : GenericName(((IdentifierNameSyntax)expression).Identifier)
                    .WithTypeArgumentList(TypeArgumentList(SeparatedList(
                        typeArguments.Select(Types.Named))));
            return InvocationExpression(method, ArgumentList(SeparatedList(arguments)));
        }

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

    extension(StructDeclarationSyntax @struct)
    {
        [Pure]
        public StructDeclarationSyntax BlankLine
        {
            get
            {
                if (@struct.Members.Count == 0) return @struct;

                var last = @struct.Members.Last();
                return @struct.ReplaceNode(last, last.WithTrailingTrivia(last.GetTrailingTrivia().Add(Line.Blank)));
            }
        }

        [Pure]
        public StructDeclarationSyntax AddField
        (
            TypeSyntax type,
            string name,
            Func<FieldDeclarationSyntax, FieldDeclarationSyntax>? build = null
        ) {
            var field = FieldDeclaration(VariableDeclaration(type,
                SingletonSeparatedList(VariableDeclarator(Identifier(name)))));
            return @struct.AddMembers(build is null ? field : build(field));
        }

        [Pure]
        public StructDeclarationSyntax AddConstant
        (
            TypeSyntax type,
            string name,
            ExpressionSyntax value,
            Func<FieldDeclarationSyntax, FieldDeclarationSyntax>? build = null
        ) {
            var declarator = VariableDeclarator(Identifier(name))
                .WithInitializer(EqualsValueClause(value));

            var field = FieldDeclaration(VariableDeclaration(type, SingletonSeparatedList(declarator)));

            if (build is not null)
                field = build(field);

            return @struct.AddMembers(field.AddModifiers(Token(SyntaxKind.ConstKeyword)));
        }

        [Pure]
        public StructDeclarationSyntax AddConstant
        (
            TypeSyntax type,
            string name,
            object? literalValue,
            Func<FieldDeclarationSyntax, FieldDeclarationSyntax>? build = null
        ) {
            var expression = literalValue.ToLiteralExpression();
            return @struct.AddConstant(type, name, expression, build);
        }

        [Pure]
        public StructDeclarationSyntax AddField(FieldDeclarationSyntax field)
            => @struct.AddMembers(field);

        [Pure]
        public StructDeclarationSyntax AddConstructor(string name,
            Func<ConstructorDeclarationSyntax, ConstructorDeclarationSyntax> build)
            => @struct.AddMembers(build(ConstructorDeclaration(name)));

        [Pure]
        public StructDeclarationSyntax AddProperty(PropertyDeclarationSyntax property)
            => @struct.AddMembers(property);

        [Pure]
        public StructDeclarationSyntax AddMethod(TypeSyntax returnType, string name,
            Func<MethodDeclarationSyntax, MethodDeclarationSyntax> build)
            => @struct.AddMembers(build(MethodDeclaration(returnType, Identifier(name))));

        [Pure]
        public StructDeclarationSyntax AddMethod(MethodDeclarationSyntax method)
            => @struct.AddMembers(method);

        [Pure]
        public StructDeclarationSyntax AddClass(string name,
            Func<ClassDeclarationSyntax, ClassDeclarationSyntax> build)
            => @struct.AddMembers(build(ClassDeclaration(name)));

        [Pure]
        public StructDeclarationSyntax AddClass(ClassDeclarationSyntax @class)
            => @struct.AddMembers(@class);

        [Pure]
        public StructDeclarationSyntax AddEnum(string name,
            Func<EnumDeclarationSyntax, EnumDeclarationSyntax> build)
            => @struct.AddMembers(build(EnumDeclaration(name)));

        [Pure]
        public StructDeclarationSyntax AddStruct(string name,
            Func<StructDeclarationSyntax, StructDeclarationSyntax> build)
            => @struct.AddMembers(build(StructDeclaration(name)));

        [Pure]
        public StructDeclarationSyntax AddStruct(StructDeclarationSyntax @new)
            => @struct.AddMembers(@new);
    }

    extension(FieldDeclarationSyntax @field)
    {
        [Pure]
        public FieldDeclarationSyntax Readonly => @field.WithModifiers(
            @field.Modifiers.Add(Token(SyntaxKind.ReadOnlyKeyword)));

        [Pure]
        public FieldDeclarationSyntax AddAttribute(AttributeSyntax attribute)
            => @field.AddAttributeLists(AttributeList(SingletonSeparatedList(attribute)));

        [Pure]
        public FieldDeclarationSyntax WithInitializer(ExpressionSyntax value)
            => @field.WithDeclaration(@field.Declaration.WithVariables(
                @field.Declaration.Variables.Replace(
                    @field.Declaration.Variables[0],
                    @field.Declaration.Variables[0].WithInitializer(EqualsValueClause(value)))));

        [Pure]
        public FieldDeclarationSyntax WithComment(string comment)
            => field.WithLeadingTrivia(Comment(comment), Line.Break);
    }

    extension(ConstructorDeclarationSyntax constructor)
    {
        [Pure]
        public ConstructorDeclarationSyntax AddParameter(TypeSyntax type, string name, Func<ParameterSyntax, ParameterSyntax>? build = null)
        {
            var parameter = Parameter(Identifier(name)).WithType(type);
            if (build != null) parameter = build(parameter);
            return constructor.AddParameterListParameters(parameter);
        }

        [Pure]
        public ConstructorDeclarationSyntax AddBody(Func<BlockSyntax, BlockSyntax> build)
            => constructor.WithBody(build(Block())).WithExpressionBody(null).WithSemicolonToken(Token(SyntaxKind.None));

        /// <summary>Chains to another constructor of the type: Name(...) : this(args)</summary>
        [Pure]
        public ConstructorDeclarationSyntax ChainThis(params ExpressionSyntax[] arguments)
            => constructor.WithInitializer(ConstructorInitializer(SyntaxKind.ThisConstructorInitializer,
                ArgumentList(SeparatedList(arguments.Select(Argument)))));
    }

    extension<TMethodDeclarationSyntax>(TMethodDeclarationSyntax method) where TMethodDeclarationSyntax : BaseMethodDeclarationSyntax
    {
        [Pure]
        public TMethodDeclarationSyntax WithExpressionBody(ExpressionSyntax expression)
            => (TMethodDeclarationSyntax) method.WithBody(null)
                .WithExpressionBody(ArrowExpressionClause(expression))
                .WithSemicolonToken(Token(SyntaxKind.SemicolonToken));
    }

    extension(PropertyDeclarationSyntax property)
    {
        [Pure]
        public PropertyDeclarationSyntax WithType(TypeSyntax type)
            => property.WithType(type);

        [Pure]
        public PropertyDeclarationSyntax AddAccessor(AccessorDeclarationSyntax accessor)
            => property.AddAccessorListAccessors(accessor);
    }

    extension(AssignmentExpressionSyntax assignment)
    {
        [Pure]
        public AssignmentExpressionSyntax WithLeft(ExpressionSyntax left)
            => assignment.WithLeft(left);

        [Pure]
        public AssignmentExpressionSyntax WithRight(ExpressionSyntax right)
            => assignment.WithRight(right);
    }

    extension(InvocationExpressionSyntax invocation)
    {
        [Pure]
        public InvocationExpressionSyntax WithExpression(ExpressionSyntax expression)
            => invocation.WithExpression(expression);
    }

    extension(MemberAccessExpressionSyntax memberAccess)
    {
        [Pure]
        public MemberAccessExpressionSyntax WithExpression(ExpressionSyntax expression)
            => memberAccess.WithExpression(expression);

        [Pure]
        public MemberAccessExpressionSyntax Name(string name)
            => memberAccess.WithName(IdentifierName(name));
    }

    extension(TypeSyntax type)
    {
        [Pure]
        public GenericNameSyntax AsGeneric(params TypeSyntax[] typeArguments)
            => GenericName(((IdentifierNameSyntax)type).Identifier)
                .WithTypeArgumentList(TypeArgumentList(SeparatedList(typeArguments)));
    }

    extension(object? value)
    {
        [Pure]
        public ExpressionSyntax ToLiteralExpression() => value switch
        {
            null => LiteralExpression(SyntaxKind.NullLiteralExpression),
            bool b => LiteralExpression(b ? SyntaxKind.TrueLiteralExpression : SyntaxKind.FalseLiteralExpression),
            string s => LiteralExpression(SyntaxKind.StringLiteralExpression, Literal(s)),
            char c => LiteralExpression(SyntaxKind.CharacterLiteralExpression, Literal(c)),
            int i => LiteralExpression(SyntaxKind.NumericLiteralExpression, Literal(i)),
            uint ui => LiteralExpression(SyntaxKind.NumericLiteralExpression, Literal(ui)),
            long l => LiteralExpression(SyntaxKind.NumericLiteralExpression, Literal(l)),
            ulong ul => LiteralExpression(SyntaxKind.NumericLiteralExpression, Literal(ul)),
            float f => LiteralExpression(SyntaxKind.NumericLiteralExpression, Literal(f)),
            double d => LiteralExpression(SyntaxKind.NumericLiteralExpression, Literal(d)),
            decimal m => LiteralExpression(SyntaxKind.NumericLiteralExpression, Literal(m)),
            byte or sbyte or short or ushort => LiteralExpression(SyntaxKind.NumericLiteralExpression, Literal(Convert.ToInt32(value))),
            _ => throw new ArgumentException($"Unsupported literal type: {value.GetType()}", nameof(value))
        };
    }
}
