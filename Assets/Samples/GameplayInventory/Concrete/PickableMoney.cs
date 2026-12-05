using System;
using System.Diagnostics;
using SerializableValueObjects;
using UnityEngine;

namespace Generic.Samples.GameplayInventory.Concrete
{
    public readonly struct Money : IItem
    {
        public decimal Amount { get; init; }
    }

    [Serializable]
    internal sealed class PickableMoney : Item.IPickable<Money>
    {
        [SerializeField] private SerializableDecimal _nominalPrice = 1.0m;

        void Item.IPickable<Money>.Accept(Item.Inventory inventory)
        {
            ref readonly var current = ref inventory.Read<Money>(out var token);
            if (token == 0)
            {
                inventory.TryAdd(new Money { Amount = _nominalPrice }, out token);
                return;
            }

            for (var attempt = 0; attempt < 3; attempt++)
            {
                var updated = new Money { Amount = current.Amount + _nominalPrice };
                if (inventory.TryWrite(in updated, ref token))
                    return;

                current = ref inventory.Read<Money>(out token);
            }

            throw new UnreachableException($"{nameof(Money)} changed under every one of the {3} attempts.");
        }
    }
}
