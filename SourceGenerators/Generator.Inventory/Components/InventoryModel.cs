using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Shared.Generator;

namespace Generator.Inventory.Components;

internal sealed record ItemTypeModel
{
    public required string TypeName { get; init; }
    public required string NamespaceName { get; init; }
    public required string FullName { get; init; }
    public string? AliasName { get; init; }

    public string Name => AliasName ?? TypeName;
}

internal sealed record InventoryModel
{
    public required string Identity { get; init; }
    public required string InterfaceName { get; init; }
    public required string UnionName { get; init; }
    public required string NamespaceName { get; init; }
    public required bool IsPublic { get; init; }
    public required ImmutableArray<ItemTypeModel> InitItems { init => Items = value; }
    public EquatableArray<ItemTypeModel> Items { get; private init; }

    /// <summary>Aliases for the items whose name alone does not reach them from the inventory's namespace.</summary>
    public IEnumerable<(string Name, string FullName)> Aliases => Items.Values
        .Where(item => item.FullName != Qualify(NamespaceName, item.Name))
        .Select(static item => (item.Name, item.FullName));

    public static string Qualify(string namespaceName, string name)
        => namespaceName.Length == 0 ? name : namespaceName + "." + name;
}
