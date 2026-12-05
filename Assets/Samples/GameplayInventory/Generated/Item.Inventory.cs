#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics.Contracts;
using System.Runtime.CompilerServices;
using NativeRefCollections;
using Unity.Burst;
using Unity.Collections;

// ReSharper disable once CheckNamespace
namespace Generic.Samples.GameplayInventory
{
    partial struct Item
    {
        [BurstCompile]
        [CompilerGenerated]
        public sealed partial class Inventory : IDisposable
        {
            private NativeRefHashMap<Item.TypeId, Item> _map;

            /// <summary>
            /// Event that indicates that some Item is changed, or Items amount changed
            /// </summary>
            public event Action? ItemsChanged;

            public Inventory()
            {
                _map = new (initialCapacity: Item.TypeIdCount, Allocator.Domain);
            }

            public Inventory(IEnumerable<Item> items) : this()
            {
                foreach (var item in items)
                {
                    var type = Item.GetType(in item);
                    _map.TryInsert(type, item, out _);
                }
            }

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public NativeRefHashMap<Item.TypeId, Item>.ReadOnly ProvideItems()
            {
                return _map.AsReadOnly();
            }

            /// <summary>
            /// Inserts <paramref name="item"/> under its own type, reporting whether the slot was free.
            /// </summary>
            public bool TryAdd<TItem>(in TItem item, out ulong token) where TItem : unmanaged, IItem
            {
                var id = Item.Type<TItem>.Id;
                if (_map.TryInsert(in id, item.ToUnion(), out token) is false) return false;

                ItemsChanged?.Invoke();
                return true;
            }

            /// <summary>
            /// Detaches the item of <typeparamref name="TItem"/>, reporting whether it was there.
            /// </summary>
            public bool TryRemove<TItem>(in ulong token) where TItem : unmanaged, IItem
            {
                var id = Item.Type<TItem>.Id;
                if (_map.TryRemove(in id, in token) is false) return false;

                ItemsChanged?.Invoke();
                return true;
            }

            /// <summary>
            /// Replaces the item of <typeparamref name="TItem"/> when nothing touched it since
            /// <see cref="ReadToken{TItem}"/> handed the token out.
            /// </summary>
            /// <returns><c>false</c> when the item is absent or someone rewrote it first.</returns>
            public bool TryWrite<TItem>(in TItem item, ref ulong token) where TItem : unmanaged, IItem
            {
                var id = Item.Type<TItem>.Id;
                var modified = item.ToUnion();
                if (_map.TrySet(in id, in modified, ref token) is false) return false;

                ItemsChanged?.Invoke();
                return true;
            }

            /// <summary>
            /// Reads the item of <typeparamref name="TItem"/> as a view, refusing a token that no longer
            /// guards it. Assign to a plain <typeparamref name="TItem"/> to take a copy instead.
            /// </summary>
            [Pure]
            public ref readonly TItem Read<TItem>(out ulong token) where TItem : unmanaged, IItem
            {
                ref readonly var union = ref _map.Read(in Item.Type<TItem>.Id, out token);
                unsafe
                {
                    fixed (void* address = &union) if (address == null)
                        return ref Unsafe.NullRef<TItem>();
                }

                return ref union.Cast<TItem>();
            }

            public void Dispose()
            {
                _map.Dispose();
                _map = default!;
            }
        }
    }
}
