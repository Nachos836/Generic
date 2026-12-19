using System.Diagnostics.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace Shared.Usings;

[SuppressMessage("ReSharper", "MemberHidesStaticFromOuterClass")]
[SuppressMessage("ReSharper", "MemberCanBePrivate.Global")]
internal static partial class Using
{
    public static class NativeRefCollections
    {
        private const string Value = "NativeRefCollections";
        public static UsingDirectiveSyntax Namespace { get; } = UsingDirective(ParseName(text: Value));
    }
}
