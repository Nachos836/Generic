using Microsoft.CodeAnalysis;

namespace Generator.Inventory.Components;

internal static class Diagnostics
{
    internal static DiagnosticDescriptor NoItemsDescriptor { get; } = new
    (
        id: "UIGEN010",
        title: "No inventory items found",
        messageFormat: "Interface '{0}' has no implemented item types; no inventory code will be generated.",
        category: "Usage",
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true
    );

    internal static DiagnosticDescriptor InvalidItemDescriptor { get; } = new
    (
        id: "UIGEN011",
        title: "Invalid inventory item",
        messageFormat: "Item '{0}' cannot be used in inventory: {1}",
        category: "Usage",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    internal static DiagnosticDescriptor InvalidInterfaceDescriptor { get; } = new
    (
        id: "UIGEN012",
        title: "Invalid inventory interface",
        messageFormat: "Cannot generate inventory for '{0}': {1}",
        category: "Usage",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );
}
