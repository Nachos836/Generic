using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;

namespace Generator.Inventory.Components;

internal sealed class InventoryAnalysis
{
    public required InventoryModel? Model { get; init; }
    public required Diagnostic? Diagnostic { get; init; }

    public static InventoryAnalysis Analyze(in GeneratorAttributeSyntaxContext context, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var location = context.TargetNode.GetLocation();

        if (context.TargetSymbol is not INamedTypeSymbol { TypeKind: TypeKind.Interface } inventoryInterface)
            return InvalidInterface(context.TargetSymbol.Name, "expected an interface.");

        if (context.Attributes.Length != 1)
            return InvalidInterface(inventoryInterface.Name, "exactly one GeneratedInventoryItemAttribute is required.");

        if (inventoryInterface.IsGenericType
        || inventoryInterface.ContainingType is not null
        || inventoryInterface.IsFileLocal)
            return InvalidInterface(inventoryInterface.Name, "expected a non-generic, non-file-local top-level interface.");

        if (inventoryInterface.Name.Length < 2 || inventoryInterface.Name[0] != 'I')
            return InvalidInterface(inventoryInterface.Name, "the interface name must start with 'I' and contain a name after it.");

        var compilation = context.SemanticModel.Compilation;
        var candidates = FindImplementors(compilation, inventoryInterface)
            .OrderBy(static item => item.FullName, StringComparer.Ordinal)
            .ToArray();

        if (candidates.Length == 0) return new InventoryAnalysis
        {
            Model = null,
            Diagnostic = Diagnostic.Create(
                Diagnostics.NoItemsDescriptor,
                location,
                inventoryInterface.Name)
        };

        foreach (var candidate in candidates)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (candidate.Reason is { } reason) return new InventoryAnalysis
            {
                Model = null,
                Diagnostic = Diagnostic.Create
                (
                    descriptor: Diagnostics.InvalidItemDescriptor,
                    location: candidate.Symbol.Locations.FirstOrDefault() ?? location,
                    messageArgs: [candidate.FullName, reason]
                )
            };
        }

        var unionName = inventoryInterface.Name.Substring(1);
        var namespaceName = GetNamespaceName(inventoryInterface.ContainingNamespace);
        var items = AssignAliases(candidates.Select(static candidate => new ItemTypeModel
        {
            TypeName = candidate.Symbol.Name,
            NamespaceName = GetNamespaceName(candidate.Symbol.ContainingNamespace),
            FullName = candidate.FullName
        }).ToImmutableArray(), namespaceName,
            FindDeclaredNames(compilation, inventoryInterface.ContainingNamespace, unionName));

        var identity = InventoryModel.Qualify(namespaceName, inventoryInterface.MetadataName);

        return new InventoryAnalysis
        {
            Model = new InventoryModel
            {
                Identity = identity,
                InterfaceName = inventoryInterface.Name,
                UnionName = unionName,
                NamespaceName = namespaceName,
                IsPublic = inventoryInterface.DeclaredAccessibility == Accessibility.Public,
                InitItems = items
            },
            Diagnostic = null
        };

        InventoryAnalysis InvalidInterface(string name, string reason) => new()
        {
            Model = null,
            Diagnostic = Diagnostic.Create
            (
                descriptor: Diagnostics.InvalidInterfaceDescriptor,
                location: location,
                messageArgs: [name, reason]
            )
        };
    }

    /// <summary>
    /// Gives each item a name of its own. An item declared next to the inventory keeps its type name;
    /// an alias never repeats a name its namespace already declares, since C# rejects that as CS0576.
    /// </summary>
    private static ImmutableArray<ItemTypeModel> AssignAliases
    (
        ImmutableArray<ItemTypeModel> items,
        string namespaceName,
        ImmutableHashSet<string> declaredNames
    ) {
        var orderedItems = items.OrderBy(static item => item.NamespaceName.Length == 0 ? 0 : 1)
            .ThenBy(static item => item.FullName, StringComparer.Ordinal)
            .ToImmutableArray();

        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var aliases = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var item in orderedItems.OrderBy(item => IsDeclaredNearby(item) ? 0 : 1))
        {
            var alias = item.TypeName;
            var available = IsDeclaredNearby(item) || declaredNames.Contains(alias) is false;

            for (var i = 1; available is false || used.Add(alias) is false; i++)
            {
                alias = item.TypeName + i;
                available = declaredNames.Contains(alias) is false;
            }

            aliases[item.FullName] = alias;
        }

        return [.. orderedItems.Select(item => item with { AliasName = aliases[item.FullName] })];

        bool IsDeclaredNearby(ItemTypeModel item)
            => item.FullName == InventoryModel.Qualify(namespaceName, item.TypeName);
    }

    private static ImmutableHashSet<string> FindDeclaredNames(Compilation compilation, INamespaceSymbol @namespace, string unionName)
    {
        var members = compilation.GetCompilationNamespace(@namespace)?.GetMembers() ?? [];

        return members.Where(member => member is INamespaceSymbol
                || compilation.IsSymbolAccessibleWithin(member, compilation.Assembly))
            .Select(static member => member.Name)
            .Concat([unionName, unionName + "Extensions"])
            .ToImmutableHashSet(StringComparer.Ordinal);
    }

    private static IEnumerable<Candidate> FindImplementors(Compilation compilation, INamedTypeSymbol inventoryInterface)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var assembly in GetAssemblies(compilation))
        {
            foreach (var type in GetTypes(assembly.GlobalNamespace))
            {
                if (SymbolEqualityComparer.Default.Equals(type, inventoryInterface)
                || type.IsImplicitlyDeclared)
                    continue;

                if (!type.AllInterfaces.Any(item => SymbolEqualityComparer.Default.Equals(item, inventoryInterface)))
                    continue;

                if (IsGenerated(type))
                    continue;

                var fullName = GetFullName(type);
                var key = assembly.Identity.Name + "|" + assembly.Identity.Version + "|" + fullName;
                if (!seen.Add(key))
                    continue;

                yield return new Candidate(type, fullName, GetInvalidReason(compilation, type, inventoryInterface));
            }
        }
    }

    private static IEnumerable<IAssemblySymbol> GetAssemblies(Compilation compilation)
    {
        yield return compilation.Assembly;

        foreach (var reference in compilation.References)
        {
            if (compilation.GetAssemblyOrModuleSymbol(reference) is IAssemblySymbol assembly)
                yield return assembly;
        }
    }

    private static IEnumerable<INamedTypeSymbol> GetTypes(INamespaceSymbol namespaceSymbol)
    {
        return namespaceSymbol.GetMembers()
            .Aggregate(Enumerable.Empty<INamedTypeSymbol>(), static (current, member) => member switch
            {
                INamespaceSymbol childNamespace => current.Concat(GetTypes(childNamespace)),
                INamedTypeSymbol type => current.Concat(GetTypes(type)),
                _ => current
            });
    }

    private static IEnumerable<INamedTypeSymbol> GetTypes(INamedTypeSymbol type)
        => type.GetTypeMembers()
            .SelectMany(GetTypes)
            .Prepend(type);

    private static bool IsGenerated(INamedTypeSymbol type)
    {
        if (type.GetAttributes().Any(static attribute => attribute.AttributeClass?.Name == "CompilerGeneratedAttribute"))
            return true;

        return type.DeclaringSyntaxReferences
            .Any(static reference => reference.SyntaxTree.FilePath.EndsWith(".g.cs", StringComparison.OrdinalIgnoreCase));
    }

    private static string? GetInvalidReason
    (
        Compilation compilation,
        INamedTypeSymbol type,
        ISymbol inventoryInterface
    ) {
        if (!compilation.IsSymbolAccessibleWithin(type, inventoryInterface))
            return "the type is not accessible from the generated code.";
        if (type.TypeKind != TypeKind.Struct || type.IsAbstract) return "expected a concrete unmanaged struct.";
        if (type.IsGenericType || type.IsUnboundGenericType || type.ContainingType?.IsGenericType == true)
            return "open generic types are not supported.";
        if (type.IsRefLikeType) return "ref structs are not supported.";
        if (!type.IsUnmanagedType) return "the struct must be unmanaged.";

        return null;
    }

    private static string GetNamespaceName(INamespaceSymbol? symbol)
    {
        if (symbol is null || symbol.IsGlobalNamespace) return string.Empty;

        var segments = new Stack<string>();
        for (var current = symbol; current is not null && !current.IsGlobalNamespace; current = current.ContainingNamespace)
        {
            segments.Push(current.Name);
        }
        return string.Join(".", segments);
    }

    private static string GetFullName(INamedTypeSymbol symbol)
    {
        var segments = new Stack<string>();
        segments.Push(symbol.Name);

        for (var current = symbol.ContainingType; current is not null; current = current.ContainingType)
        {
            segments.Push(current.Name);
        }

        var namespaceName = GetNamespaceName(symbol.ContainingNamespace);
        if (namespaceName.Length != 0) segments.Push(namespaceName);
        return string.Join(".", segments);
    }

    private sealed record Candidate(INamedTypeSymbol Symbol, string FullName, string? Reason);
}
