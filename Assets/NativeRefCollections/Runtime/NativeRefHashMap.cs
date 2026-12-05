#nullable enable

using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;

using static System.Runtime.CompilerServices.MethodImplOptions;

// ReSharper disable once CheckNamespace
namespace NativeRefCollections
{
    using CollectionsBridge;

    /// <summary>
    /// A native hash map giving <c>ref</c> access to its values, where every entry carries its own
    /// version: a read hands the version out, and every mutation demands it back. A version that
    /// stopped matching means the entry moved on, so the caller's view of it is stale.
    /// </summary>
    /// <remarks>
    /// <code>
    /// ref readonly var value = ref map.Read(key, out var version);
    /// if (version == 0) map.TryInsert(key, fallback, out _);
    /// else if (map.TrySet(key, next, ref version) is false) return false;
    /// </code>
    /// A zero version is how an absent entry announces itself, so one lookup answers both questions
    /// without a second search to ask whether the key is there.
    /// </remarks>
    [NativeContainer]
    [StructLayout(LayoutKind.Sequential)]
    public unsafe struct NativeRefHashMap<TKey, TValue> : IDisposable
        where TKey : unmanaged, IEquatable<TKey>
        where TValue : unmanaged
    {
        [NativeDisableUnsafePtrRestriction] private Storage<TKey, TValue>* _table;

        public NativeRefHashMap(int initialCapacity, AllocatorManager.AllocatorHandle allocator)
            => _table = Storage<TKey, TValue>.Alloc(initialCapacity, allocator);

        /// <summary>Rents a map over its own allocation, for the times the caller holds the pointer.</summary>
        internal static NativeRefHashMap<TKey, TValue>* Alloc(int initialCapacity, AllocatorManager.AllocatorHandle allocator)
        {
            var map = (NativeRefHashMap<TKey, TValue>*)AllocatorManager.Allocate(
                allocator,
                sizeof(NativeRefHashMap<TKey, TValue>),
                UnsafeUtility.AlignOf<NativeRefHashMap<TKey, TValue>>());

            map->_table = Storage<TKey, TValue>.Alloc(initialCapacity, allocator);
            return map;
        }

        /// <summary>Returns a rented map, releasing the table it holds.</summary>
        internal static void Free(NativeRefHashMap<TKey, TValue>* map)
        {
            if (map == null)
                throw new InvalidOperationException("The map has yet to be created or has been freed!");

            var allocator = map->_table->Allocator;
            Storage<TKey, TValue>.Free(map->_table);
            map->_table = null;

            AllocatorManager.Free(allocator, map,
                sizeof(NativeRefHashMap<TKey, TValue>), UnsafeUtility.AlignOf<NativeRefHashMap<TKey, TValue>>());
        }

        public void Dispose()
        {
            if (_table == null) return;

            Storage<TKey, TValue>.Free(_table);
            _table = null;
        }

        // -----------------------------------------------------------------------
        // State
        // -----------------------------------------------------------------------

        public readonly bool IsCreated
        {
            [MethodImpl(AggressiveInlining)] get => _table != null;
        }

        public readonly bool IsEmpty
        {
            [MethodImpl(AggressiveInlining)] get => IsCreated is false || _table->IsEmpty;
        }

        public readonly int Count
        {
            [MethodImpl(AggressiveInlining)] get => IsCreated ? _table->Count : 0;
        }

        public readonly int Capacity
        {
            [MethodImpl(AggressiveInlining)] get => IsCreated ? _table->Capacity : 0;
            [MethodImpl(AggressiveInlining)] set
            {
                if (IsCreated) _table->EnsureCapacity(value);
            }
        }

        /// <summary>Whether <paramref name="key"/> is present. A read reports the same through a zero version.</summary>
        [MethodImpl(AggressiveInlining)]
        public readonly bool ContainsKey(in TKey key) => IsCreated && _table->Contains(in key);

        /// <summary>
        /// Reads the value of <paramref name="key"/> as a view, reporting its version through
        /// <paramref name="version"/>. A zero version means the key is absent and the ref is null.
        /// Assign the result to a plain <typeparamref name="TValue"/> to take a copy instead.
        /// </summary>
        [MethodImpl(AggressiveInlining)]
        public readonly ref readonly TValue Read(in TKey key, out ulong version)
        {
            if (IsCreated is false)
            {
                version = 0UL;
                return ref Unsafe.NullRef<TValue>();
            }

            return ref _table->Read(in key, out version);
        }

        /// <summary>
        /// Replaces the value of <paramref name="key"/> when <paramref name="version"/> still matches
        /// the entry, then reports the new version through the same parameter.
        /// </summary>
        /// <returns><c>false</c> when the key is absent or its version went stale.</returns>
        [MethodImpl(AggressiveInlining)]
        public readonly bool TrySet(in TKey key, in TValue value, ref ulong version)
            => IsCreated && _table->Replace(in key, in value, ref version);

        /// <summary>
        /// Inserts <paramref name="key"/> under version 1, reporting that version through
        /// <paramref name="version"/>.
        /// </summary>
        /// <returns><c>false</c> when the key is already taken.</returns>
        [MethodImpl(AggressiveInlining)]
        public readonly bool TryInsert(in TKey key, in TValue value, out ulong version)
        {
            version = 0UL;
            return IsCreated && _table->Insert(in key, in value, out version);
        }

        /// <summary>Detaches <paramref name="key"/> when <paramref name="version"/> still matches it.</summary>
        /// <returns><c>false</c> when the key is absent or its version went stale.</returns>
        [MethodImpl(AggressiveInlining)]
        public readonly bool TryRemove(in TKey key, in ulong version)
            => IsCreated && _table->Detach(in key, in version);

        [MethodImpl(AggressiveInlining)]
        public readonly void Clear()
        {
            if (IsCreated) _table->Clear();
        }

        [MethodImpl(AggressiveInlining)]
        public readonly void TrimExcess()
        {
            if (IsCreated) _table->TrimExcess();
        }

        // -----------------------------------------------------------------------
        // Enumeration
        // -----------------------------------------------------------------------

        /// <summary>Walks the entries, each carrying the version guarding it.</summary>
        public readonly Enumerator GetEnumerator() => new(_table);

        [MethodImpl(AggressiveInlining)]
        public readonly ReadOnly AsReadOnly() => new(_table);

        /// <summary>The walking state of an enumeration over a table held in its own allocation.</summary>
        internal struct Walk
        {
            [NativeDisableUnsafePtrRestriction]
            internal readonly Storage<TKey, TValue>* Table;

            private int _bucket;
            private int _pending;

            internal Walk(Storage<TKey, TValue>* table)
            {
                Table = table;
                _bucket = 0;
                _pending = Storage<TKey, TValue>.Absent;
            }

            internal void Reset()
            {
                _bucket = 0;
                _pending = Storage<TKey, TValue>.Absent;
            }

            [MethodImpl(AggressiveInlining)]
            internal bool Advance(out int link) => Table->Advance(ref _bucket, ref _pending, out link);
        }

        /// <summary>An entry of the map: its key, a <c>ref</c> to its value, and the version guarding both.</summary>
        public readonly struct Entry
        {
            private readonly Walk _walk;
            private readonly int _link;

            internal Entry(Walk walk, int link)
            {
                _walk = walk;
                _link = link;
            }

            public TKey Key
            {
                [MethodImpl(AggressiveInlining)] get => _walk.Table->KeyOf(_link);
            }

            public ref readonly TValue Value
            {
                [MethodImpl(AggressiveInlining)] get => ref _walk.Table->ValueAt(_link);
            }

            public ulong Version
            {
                [MethodImpl(AggressiveInlining)] get => _walk.Table->VersionAt(_link);
            }
        }

        /// <summary>An enumerator over the entries of the map.</summary>
        [NativeContainer]
        public struct Enumerator
        {
            private Walk _walk;
            private int _link;

            internal Enumerator(Storage<TKey, TValue>* table)
                : this(new Walk(table))
            {
            }

            private Enumerator(Walk walk)
            {
                _walk = walk;
                _link = Storage<TKey, TValue>.Absent;
            }

            [MethodImpl(AggressiveInlining)]
            public bool MoveNext() => _walk.Advance(out _link);

            public void Reset() => _walk.Reset();

            public readonly Entry Current
            {
                [MethodImpl(AggressiveInlining)] get => new(_walk, _link);
            }
        }

        /// <summary>A read-only view over the map, exposing its entries with the versions guarding them.</summary>
        [NativeContainer]
        [NativeContainerIsReadOnly]
        public readonly struct ReadOnly
        {
            private readonly Walk _walk;

            internal ReadOnly(Storage<TKey, TValue>* table) => _walk = new Walk(table);

            public bool IsCreated
            {
                [MethodImpl(AggressiveInlining)] get => _walk.Table->IsCreated;
            }

            public bool IsEmpty
            {
                [MethodImpl(AggressiveInlining)] get => _walk.Table->IsEmpty;
            }

            public int Count
            {
                [MethodImpl(AggressiveInlining)] get => _walk.Table->Count;
            }

            public int Capacity
            {
                [MethodImpl(AggressiveInlining)] get => _walk.Table->Capacity;
            }

            /// <summary>Whether <paramref name="key"/> is present. A read reports the same through a zero version.</summary>
            [MethodImpl(AggressiveInlining)]
            public readonly bool ContainsKey(in TKey key) => _walk.Table->Contains(in key);

            /// <summary>
            /// Reads the value of <paramref name="key"/> as a view, reporting its version through
            /// <paramref name="version"/>. A zero version means the key is absent and the ref is null.
            /// </summary>
            [MethodImpl(AggressiveInlining)]
            public ref readonly TValue Read(in TKey key, out ulong version)
                => ref _walk.Table->Read(in key, out version);

            public ReadOnlyEnumerator GetEnumerator() => new(_walk.Table);
        }

        /// <summary>An enumerator over the read-only entries of the map.</summary>
        [NativeContainer]
        [NativeContainerIsReadOnly]
        public ref struct ReadOnlyEnumerator
        {
            private Walk _walk;
            private int _link;

            internal ReadOnlyEnumerator(Storage<TKey, TValue>* table)
                : this(new Walk(table))
            {
            }

            private ReadOnlyEnumerator(Walk walk)
            {
                _walk = walk;
                _link = Storage<TKey, TValue>.Absent;
            }

            [MethodImpl(AggressiveInlining)]
            public bool MoveNext() => _walk.Advance(out _link);

            public void Reset() => _walk.Reset();

            public readonly ReadOnlyEntry Current
            {
                [MethodImpl(AggressiveInlining)] get => new(_walk, _link);
            }
        }

        /// <summary>A read-only entry: its key, a <c>ref</c> to its value, and the version guarding both.</summary>
        public readonly struct ReadOnlyEntry
        {
            private readonly Walk _walk;
            private readonly int _link;

            internal ReadOnlyEntry(Walk walk, int link)
            {
                _walk = walk;
                _link = link;
            }

            public TKey Key
            {
                [MethodImpl(AggressiveInlining)] get => _walk.Table->KeyOf(_link);
            }

            public ref readonly TValue Value
            {
                [MethodImpl(AggressiveInlining)] get => ref _walk.Table->ValueAt(_link);
            }

            public ulong Version
            {
                [MethodImpl(AggressiveInlining)] get => _walk.Table->VersionAt(_link);
            }
        }
    }
}
