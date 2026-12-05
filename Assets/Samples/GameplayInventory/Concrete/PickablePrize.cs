using System;
using Unity.Collections;
using UnityEngine;

namespace Generic.Samples.GameplayInventory.Concrete
{
    public readonly struct Prize : IItem
    {
        public int Place { get; init; }
        public FixedString32Bytes Reason { get; init; }
    }

    [Serializable]
    internal sealed class PickablePrize : Item.IPickable<Prize>
    {
        [SerializeField] private int _place = 1;
        [SerializeField] private string _reason = "You are the best!";

        void Item.IPickable<Prize>.Accept(Item.Inventory inventory)
        {
            _ = ref inventory.Read<Prize>(out var token);
            if (token == 0)
            {
                inventory.TryAdd(new Prize
                {
                    Place = _place,
                    Reason = _reason
                }, out _);
            }
        }
    }
}
