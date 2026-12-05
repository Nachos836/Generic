using System;
using System.Diagnostics;
using SerializableValueObjects;
using UnityEngine;

namespace Generic.Samples.GameplayInventory.Concrete
{
    public readonly struct Gem : IItem
    {
        public decimal Amount { get; init; }
    }

    [Serializable]
    internal sealed class PickableGem : Item.IPickable<Gem>
    {
        [SerializeField] private SerializableDecimal _amount = 1.0m;

        void Item.IPickable<Gem>.Accept(Item.Inventory inventory)
        {
            ref readonly var current = ref inventory.Read<Gem>(out var token);
            if (token == 0)
            {
                inventory.TryAdd(new Gem { Amount = _amount }, out token);
                return;
            }

            for (var attempt = 0; attempt < 3; attempt++)
            {
                var updated = new Gem { Amount = current.Amount + _amount };
                if (inventory.TryWrite(in updated, ref token))
                    return;

                current = ref inventory.Read<Gem>(out token);
            }

            throw new UnreachableException($"{nameof(Gem)} changed under every one of the {3} attempts.");
        }
    }
}
