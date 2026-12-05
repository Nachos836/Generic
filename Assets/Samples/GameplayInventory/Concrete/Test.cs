using JetBrains.Annotations;

namespace Generic.Samples.GameplayInventory.Concrete
{
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    internal static class Test
    {
        private static void Try()
        {
            using var inventory = new Item.Inventory();

            inventory.TryAdd(new Money { Amount = 1 }, out var token);

            var held = inventory.Read<Money>(out token);

            if (inventory.TryWrite(new Money { Amount = held.Amount + 42 }, ref token) is false) return;
        }
    }
}
