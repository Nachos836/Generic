using System.Collections.Immutable;
using System.Linq;
using Gameplay.Inventory.Attributes;
using Microsoft.CodeAnalysis;
using Shared.Generator;

namespace Generator.Inventory.Components;

internal static class CodeGenerator
{
    public static string AttributeFullName { get; } = typeof(GeneratedInventoryItemAttribute).FullName!;

    private static System.Version Version => Shared.Generator.Version.Current;

    public static void GenerateInventories
    (
        in SourceProductionContext productionContext,
        in ImmutableArray<InventoryModel> models,
        Compilation compilation,
        ParseOptions options,
        SessionMemory memory
    ) {
        memory.Retain(compilation, models.Select(static model => model.Identity));

        foreach (ref readonly var model in models.AsSpan())
        {
            GenerateInventory(productionContext, model, compilation, options, memory);
        }
    }

    private static void GenerateInventory
    (
        in SourceProductionContext productionContext,
        InventoryModel model,
        Compilation compilation,
        ParseOptions options,
        SessionMemory memory
    ) {
        productionContext.CancellationToken.ThrowIfCancellationRequested();

        var (unionText, inventoryText, pickableText, visitorText) = ScopedInventory.Emit(model, Version.ToString());

        var hintPrefix = HintPrefix.Create("Item_", model.Identity);

        var session = new Session { Memory = memory, Owner = model.Identity }
            .Add($"{hintPrefix}.Union.g.cs", unionText)
            .Add($"{hintPrefix}.Inventory.g.cs", inventoryText)
            .Add($"{hintPrefix}.Pickable.g.cs", pickableText)
            .Add($"{hintPrefix}.Visitor.g.cs", visitorText);

        var result = session.Submit(compilation, options, productionContext.CancellationToken);

        foreach (ref readonly var file in result.Files.AsSpan())
        {
            productionContext.AddSource(file.HintName, file.Text);
        }

        if (result.Diagnostic is { } diagnostic)
        {
            productionContext.ReportDiagnostic(diagnostic);
        }
    }
}
