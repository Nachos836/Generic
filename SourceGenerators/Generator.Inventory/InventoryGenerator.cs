using System.Collections.Generic;
using Microsoft.CodeAnalysis;
using Generator.Inventory.Components;
using Shared.Generator;

namespace Generator.Inventory;

[Generator(LanguageNames.CSharp)]
public sealed class InventoryGenerator : IIncrementalGenerator
{
    private readonly SessionMemory _memory = new();

    void IIncrementalGenerator.Initialize(IncrementalGeneratorInitializationContext context)
    {
        var analyzedInventories = context.SyntaxProvider.ForAttributeWithMetadataName(
                fullyQualifiedMetadataName: CodeGenerator.AttributeFullName,
                predicate: static (node, _) => node is Microsoft.CodeAnalysis.CSharp.Syntax.InterfaceDeclarationSyntax,
                transform: static (attributeContext, cancellationToken) =>
                    InventoryAnalysis.Analyze(in attributeContext, cancellationToken))
            .WithTrackingName("AnalyzeInventories");

        var diagnostics = analyzedInventories
            .Where(static result => result.Diagnostic is not null)
            .Select(static (result, _) => result.Diagnostic!);

        context.RegisterSourceOutput(diagnostics, static (productionContext, diagnostic) =>
            productionContext.ReportDiagnostic(diagnostic));

        var validInventories = analyzedInventories
            .Where(static result => result.Model is not null)
            .Select(static (result, _) => result.Model!)
            .WithComparer(EqualityComparer<InventoryModel>.Default)
            .WithTrackingName("InventoryModels");

        var sessions = validInventories.Collect()
            .Combine(context.CompilationProvider)
            .Combine(context.ParseOptionsProvider);

        context.RegisterSourceOutput(sessions, (productionContext, input) =>
            CodeGenerator.GenerateInventories(
                productionContext: in productionContext,
                models: in input.Left.Left,
                compilation: input.Left.Right,
                options: input.Right,
                memory: _memory));
    }
}
