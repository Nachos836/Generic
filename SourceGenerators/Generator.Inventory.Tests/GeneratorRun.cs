using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using NUnit.Framework;

namespace Generator.Inventory.Tests;

internal sealed record GeneratedFile(string HintName, string Text);

internal static class GeneratorRun
{
    public static (IReadOnlyList<GeneratedFile> Files, IReadOnlyList<Diagnostic> Diagnostics) Run
    (
        string source
    ) {
        var compilation = CreateCompilation(source);
        var driver = CreateDriver(new InventoryGenerator())
            .RunGeneratorsAndUpdateCompilation(compilation, out var output, out _);

        var outputErrors = output.GetDiagnostics()
            .Where(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
            .ToArray();

        Assert.That(outputErrors, Is.Empty, string.Join(Environment.NewLine, outputErrors.AsEnumerable()));
        return CollectRun(driver);
    }

    private static GeneratorDriver CreateDriver(IIncrementalGenerator generator)
        => CSharpGeneratorDriver.Create(generator.AsSourceGenerator());

    private static (IReadOnlyList<GeneratedFile> Files, ImmutableArray<Diagnostic> Diagnostics) CollectRun(GeneratorDriver driver)
    {
        var result = driver.GetRunResult().Results.Single();

        var files = result.GeneratedSources
            .Select(static source => new GeneratedFile(source.HintName, source.SourceText.ToString()))
            .ToArray();
        return (files, result.Diagnostics);
    }

    private static CSharpCompilation CreateCompilation(string source)
    {
        var platformAssemblies = (string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!;

        var references = platformAssemblies
            .Split(Path.PathSeparator)
            .Where(static path => !string.Equals(
                Path.GetFileName(path), "System.Runtime.CompilerServices.Unsafe.dll",
                StringComparison.OrdinalIgnoreCase))
            .Concat(
            [
                typeof(InventoryGenerator).Assembly.Location,
                typeof(JetBrains.Annotations.UsedImplicitlyAttribute).Assembly.Location
            ])
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(static path => MetadataReference.CreateFromFile(path));

        return CSharpCompilation.Create(
            assemblyName: "TestAssembly",
            syntaxTrees: [CSharpSyntaxTree.ParseText(source, path: "Source.cs")],
            references: references,
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true));
    }
}
