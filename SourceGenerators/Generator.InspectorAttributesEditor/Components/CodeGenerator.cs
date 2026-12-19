using System.Collections.Immutable;
using System.Linq;
using InspectorAttributes;
using Microsoft.CodeAnalysis;
using Shared.Generator;

namespace Generator.InspectorAttributesEditor.Components;

internal static class CodeGenerator
{
    public static string ButtonAttributeFullName { get; } = typeof(ButtonAttribute).FullName!;

    private static System.Version Version => Shared.Generator.Version.Current;

    public static void GenerateDrawers
    (
        in SourceProductionContext productionContext,
        in ImmutableArray<DrawerModel> models,
        Compilation compilation,
        ParseOptions options,
        SessionMemory memory
    ) {
        memory.Retain(compilation, models.Select(static model => model.Identity));

        foreach (ref readonly var model in models.AsSpan())
        {
            GenerateDrawer(productionContext, model, compilation, options, memory);
        }
    }

    private static void GenerateDrawer
    (
        in SourceProductionContext productionContext,
        DrawerModel model,
        Compilation compilation,
        ParseOptions options,
        SessionMemory memory
    ) {
        productionContext.CancellationToken.ThrowIfCancellationRequested();

        var (ownerText, buttonsText) = ScopedDrawer.Emit(model, Version.ToString());

        var hintPrefix = HintPrefix.Create(baseName: "InspectorButtons_", model.Identity);

        var result = new Session { Memory = memory, Owner = model.Identity }
            .Add($"{hintPrefix}.g.cs", ownerText)
            .Add($"{hintPrefix}.buttons.g.cs", buttonsText)
            .Submit(compilation, options, productionContext.CancellationToken);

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
