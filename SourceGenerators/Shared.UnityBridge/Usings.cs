using System.Diagnostics.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace Shared.Usings;

[SuppressMessage("ReSharper", "MemberHidesStaticFromOuterClass")]
[SuppressMessage("ReSharper", "MemberCanBePrivate.Global")]
internal static partial class Using
{
    public static class Unity
    {
        public static class Engine
        {
            private const string Value = $"{nameof(Unity)}{nameof(Engine)}";
            public static UsingDirectiveSyntax Namespace { get; } = UsingDirective(ParseName(text: Value));

            public static class UIElements
            {
                private const string Value = $"{Engine.Value}.{nameof(UIElements)}";
                public static UsingDirectiveSyntax Namespace { get; } = UsingDirective(ParseName(text: Value));
            }
        }

        public static class Burst
        {
            private const string Value = $"{nameof(Unity)}.{nameof(Burst)}";
            public static UsingDirectiveSyntax Namespace { get; } = UsingDirective(ParseName(text: Value));
        }

        public static class Collections
        {
            private const string Value = $"{nameof(Unity)}.{nameof(Collections)}";
            public static UsingDirectiveSyntax Namespace { get; } = UsingDirective(ParseName(text: Value));

            public static class LowLevel
            {
                private const string Value = $"{Collections.Value}.{nameof(LowLevel)}";
                public static UsingDirectiveSyntax Namespace { get; } = UsingDirective(ParseName(text: Value));

                public static class Unsafe
                {
                    private const string Value = $"{LowLevel.Value}.{nameof(Unsafe)}";
                    public static UsingDirectiveSyntax Namespace { get; } = UsingDirective(ParseName(text: Value));
                }
            }
        }
    }

    public static class UnityEditor
    {
        private const string Value = $"{nameof(UnityEditor)}";
        public static UsingDirectiveSyntax Namespace { get; } = UsingDirective(ParseName(text: Value));
    }
}
