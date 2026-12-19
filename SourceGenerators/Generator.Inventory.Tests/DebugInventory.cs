using Generator.Inventory.Components;
using NUnit.Framework;

namespace Generator.Inventory.Tests;

public sealed class DebugInventory
{
    [Test]
    public void WriteUnion()
    {
        var model = new InventoryModel
        {
            Identity = "Generic.Samples.GameplayInventory.IItem",
            InterfaceName = "IItem",
            UnionName = "Item",
            NamespaceName = "Generic.Samples.GameplayInventory",
            IsPublic = true,
            InitItems = [
                new ItemTypeModel { TypeName = "Gem", NamespaceName = "Generic.Samples.GameplayInventory.Concrete", FullName = "Generic.Samples.GameplayInventory.Concrete.Gem" },
                new ItemTypeModel { TypeName = "Money", NamespaceName = "Generic.Samples.GameplayInventory.Concrete", FullName = "Generic.Samples.GameplayInventory.Concrete.Money" },
                new ItemTypeModel { TypeName = "Prize", NamespaceName = "Generic.Samples.GameplayInventory.Concrete", FullName = "Generic.Samples.GameplayInventory.Concrete.Prize" }
            ]
        };

        TestContext.WriteLine(ScopedUnion.Emit(model));
        TestContext.WriteLine(ScopedVisitor.Emit(model));
        TestContext.WriteLine(ScopedPickable.Emit(model));
        TestContext.WriteLine(ScopedInventory.Emit(model));
    }

    [Test]
    public void WriteGlobalUnion()
    {
        var model = new InventoryModel
        {
            Identity = "IItem",
            InterfaceName = "IItem",
            UnionName = "Item",
            NamespaceName = "",
            IsPublic = true,
            InitItems = [
                new ItemTypeModel { TypeName = "Gem", NamespaceName = "", FullName = "Gem" }
            ]
        };

        TestContext.WriteLine(ScopedUnion.Emit(model));
        TestContext.WriteLine(ScopedVisitor.Emit(model));
        TestContext.WriteLine(ScopedPickable.Emit(model));
        TestContext.WriteLine(ScopedInventory.Emit(model));
    }
}
