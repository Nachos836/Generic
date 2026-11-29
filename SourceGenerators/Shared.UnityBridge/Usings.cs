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

        public static class Editor
        {
            private const string Value = $"{nameof(Unity)}{nameof(Editor)}";
            public static UsingDirectiveSyntax Namespace { get; } = UsingDirective(ParseName(text: Value));
        }
    }
}
