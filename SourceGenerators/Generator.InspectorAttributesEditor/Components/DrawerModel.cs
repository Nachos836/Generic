using System.Collections.Immutable;
using Shared.Generator;

namespace Generator.InspectorAttributesEditor.Components;

internal sealed record ButtonModel
{
    public required string Name { get; init; }
    public required string Label { get; init; }
}

internal sealed record DrawerModel
{
    public required string Identity { get; init; }
    public required string NamespaceName { get; init; }
    public required string OwnerName { get; init; }
    public required bool RequiresCustomUI { get; init; }
    public EquatableArray<ButtonModel> Buttons { get; private init; }
    public required ImmutableArray<ButtonModel> InitButtons { init => Buttons = value; }
}
