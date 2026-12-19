using System.Diagnostics.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace Shared.Usings;

[SuppressMessage("ReSharper", "MemberHidesStaticFromOuterClass")]
[SuppressMessage("ReSharper", "MemberCanBePrivate.Global")]
internal static partial class Using
{
    public static class System
    {
        private const string Value = $"{nameof(System)}";
        public static UsingDirectiveSyntax Namespace { get; } = UsingDirective(ParseName(text: Value));

        public static class Collections
        {
            private const string Value = $"{System.Value}.{nameof(Collections)}";
            public static UsingDirectiveSyntax Namespace { get; } = UsingDirective(ParseName(text: Value));

            public static class Generic
            {
                private const string Value = $"{Collections.Value}.{nameof(Generic)}";
                public static UsingDirectiveSyntax Namespace { get; } = UsingDirective(ParseName(text: Value));
            }
        }

        public static class Runtime
        {
            private const string Value = $"{System.Value}.{nameof(Runtime)}";
            public static UsingDirectiveSyntax Namespace { get; } = UsingDirective(ParseName(text: Value));

            public static class CompilerServices
            {
                private const string Value = $"{Runtime.Value}.{nameof(CompilerServices)}";
                public static UsingDirectiveSyntax Namespace { get; } = UsingDirective(ParseName(text: Value));
            }

            public static class InteropServices
            {
                private const string Value = $"{Runtime.Value}.{nameof(InteropServices)}";
                public static UsingDirectiveSyntax Namespace { get; } = UsingDirective(ParseName(text: Value));
            }
        }

        public static class CodeDom
        {
            private const string Value = $"{System.Value}.{nameof(CodeDom)}";
            public static UsingDirectiveSyntax Namespace { get; } = UsingDirective(ParseName(text: Value));

            public static class Compiler
            {
                private const string Value = $"{CodeDom.Value}.{nameof(Compiler)}";
                public static UsingDirectiveSyntax Namespace { get; } = UsingDirective(ParseName(text: Value));
            }
        }

        public static class Diagnostics
        {
            private const string Value = $"{System.Value}.{nameof(Diagnostics)}";
            public static UsingDirectiveSyntax Namespace { get; } = UsingDirective(ParseName(text: Value));

            public static class CodeAnalysis
            {
                private const string Value = $"{Diagnostics.Value}.{nameof(CodeAnalysis)}";
                public static UsingDirectiveSyntax Namespace { get; } = UsingDirective(ParseName(text: Value));
            }

            public static class Contracts
            {
                private const string Value = $"{Diagnostics.Value}.{nameof(Contracts)}";
                public static UsingDirectiveSyntax Namespace { get; } = UsingDirective(ParseName(text: Value));
            }
        }
    }
}
