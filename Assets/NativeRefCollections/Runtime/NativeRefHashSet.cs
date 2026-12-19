#nullable enable

using System;
using System.Runtime.CompilerServices;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;

using static System.Runtime.CompilerServices.MethodImplOptions;

// ReSharper disable once CheckNamespace
namespace NativeRefCollections
{
    using CollectionsBridge;

    /// <summary>
    /// A native hash set giving <c>ref</c> access to its items, where every item is guarded by a
    /// version token: a read hands the token out, and every mutation demands it back.
    /// </summary>
    /// <remarks>
    /// <code>
    /// ref readonly var item = ref set.Read(value, out var version);
    /// if (version == 0) set.TryInsert(value, out _);
    /// else if (set.TryRemove(value, version) is false) return false;
    /// </code>
    /// A zero version is how an absent item announces itself, so one lookup answers both questions.
    /// <para>
    /// The set owns its table in its own allocation and is reached through a pointer to it, so the
    /// set outlives the stack it was built on. Hand one back with <see cref="Dispose"/>.
    /// </para>
    /// </remarks>
    [NativeContainer]
    public unsafe struct NativeRefHashSet<T> : IDisposable where T : unmanaged, IEquatable<T>
    {
        [NativeDisableUnsafePtrRestriction] private Storage<T, byte>* _table;

        public NativeRefHashSet(int initialCapacity, AllocatorManager.AllocatorHandle allocator)
            => _table = Storage<T, byte>.Alloc(initialCapacity, allocator);

        /// <summary>Rents a set over its own allocation, for the times the caller holds the pointer.</summary>
        internal static NativeRefHashSet<T>* Alloc(int initialCapacity, AllocatorManager.AllocatorHandle allocator)
        {
            var set = (NativeRefHashSet<T>*)AllocatorManager.Allocate
            (
                handle: allocator,
                itemSizeInBytes: sizeof(NativeRefHashSet<T>),
                alignmentInBytes: UnsafeUtility.AlignOf<NativeRefHashSet<T>>()
            );

            set->_table = Storage<T, byte>.Alloc(initialCapacity, allocator);
            return set;
        }

        /// <summary>Returns a rented set, releasing the table it holds.</summary>
        internal static void Free(NativeRefHashSet<T>* set)
        {
            if (set == null)
                throw new InvalidOperationException("The set has yet to be created or has been freed!");

            var allocator = set->_table->Allocator;
            Storage<T, byte>.Free(set->_table);
            set->_table = null;

            AllocatorManager.Free
            (
                handle: allocator,
                pointer: set,
                itemSizeInBytes: sizeof(NativeRefHashSet<T>),
                alignmentInBytes: UnsafeUtility.AlignOf<NativeRefHashSet<T>>()
            );
        }

        public void Dispose()
        {
            if (_table == null) return;

            Storage<T, byte>.Free(_table);
            _table = null;
        }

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

        // -----------------------------------------------------------------------
        // Reads — each one hands the token out, so it cannot be dropped
        // -----------------------------------------------------------------------

        /// <summary>Whether <paramref name="item"/> is present. A read reports the same through a zero version.</summary>
        [MethodImpl(AggressiveInlining)]
        public readonly bool Contains(in T item) => IsCreated && _table->Contains(in item);

        /// <summary>
        /// Reads the version guarding <paramref name="item"/>, reporting it through <paramref name="version"/>.
        /// </summary>
        /// <returns><c>false</c> when the item is absent, which also reports a zero version.</returns>
        [MethodImpl(AggressiveInlining)]
        public readonly bool TryRead(in T item, out ulong version)
        {
            version = 0UL;
            if (IsCreated is false) return false;

            _ = ref _table->ReadKey(in item, out version);
            return version != 0;
        }

        /// <summary>
        /// Reads the item as a view, reporting its version through <paramref name="version"/>.
        /// A zero version means the item is absent and the ref is null.
        /// </summary>
        [MethodImpl(AggressiveInlining)]
        public readonly ref readonly T Read(in T item, out ulong version)
        {
            if (IsCreated is false)
            {
                version = 0UL;
                return ref Unsafe.NullRef<T>();
            }

            return ref _table->ReadKey(in item, out version);
        }

        /// <summary>
        /// Inserts <paramref name="item"/> under version 1, reporting that version through
        /// <paramref name="version"/>.
        /// </summary>
        /// <returns><c>false</c> when the item is already present.</returns>
        [MethodImpl(AggressiveInlining)]
        public readonly bool TryInsert(in T item, out ulong version)
        {
            version = 0UL;
            return IsCreated && _table->Insert(in item, value: 0, out version);
        }

        /// <summary>Detaches <paramref name="item"/> when <paramref name="version"/> still matches it.</summary>
        /// <returns><c>false</c> when the item is absent or its version went stale.</returns>
        [MethodImpl(AggressiveInlining)]
        public readonly bool TryRemove(in T item, in ulong version)
            => IsCreated && _table->Detach(in item, in version);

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

        /// <summary>Walks the items, each carrying the version guarding it.</summary>
        public readonly Enumerator GetEnumerator() => new(_table);

        [MethodImpl(AggressiveInlining)]
        public readonly ReadOnly AsReadOnly() => new(_table);

        /// <summary>The walking state of an enumeration over a table held in its own allocation.</summary>
        internal struct Walk
        {
            [NativeDisableUnsafePtrRestriction]
            internal readonly Storage<T, byte>* Table;

            private int _bucket;
            private int _pending;

            internal Walk(Storage<T, byte>* table)
            {
                Table = table;
                _bucket = 0;
                _pending = Storage<T, byte>.Absent;
            }

            internal void Reset()
            {
                _bucket = 0;
                _pending = Storage<T, byte>.Absent;
            }

            [MethodImpl(AggressiveInlining)]
            internal bool Advance(out int link) => Table->Advance(ref _bucket, ref _pending, out link);
        }

        /// <summary>An item of the set, together with the version guarding it.</summary>
        public readonly struct Entry
        {
            private readonly Walk _walk;
            private readonly int _link;

            internal Entry(Walk walk, int link)
            {
                _walk = walk;
                _link = link;
            }

            public ref readonly T Item
            {
                [MethodImpl(AggressiveInlining)] get => ref _walk.Table->KeyRef(_link);
            }

            public ulong Version
            {
                [MethodImpl(AggressiveInlining)] get => _walk.Table->VersionAt(_link);
            }
        }

        /// <summary>An enumerator over the items of the set.</summary>
        [NativeContainer]
        public struct Enumerator
        {
            private Walk _walk;
            private int _link;

            internal Enumerator(Storage<T, byte>* table)
                : this(new Walk(table))
            {
            }

            private Enumerator(Walk walk)
            {
                _walk = walk;
                _link = Storage<T, byte>.Absent;
            }

            [MethodImpl(AggressiveInlining)]
            public bool MoveNext() => _walk.Advance(out _link);

            public void Reset() => _walk.Reset();

            public readonly Entry Current
            {
                [MethodImpl(AggressiveInlining)] get => new(_walk, _link);
            }
        }

        /// <summary>A read-only view over the set, exposing its items with the versions guarding them.</summary>
        [NativeContainer]
        [NativeContainerIsReadOnly]
        public readonly struct ReadOnly
        {
            private readonly Walk _walk;

            internal ReadOnly(Storage<T, byte>* table) => _walk = new Walk(table);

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

            /// <summary>Whether <paramref name="item"/> is present. A read reports the same through a zero version.</summary>
            [MethodImpl(AggressiveInlining)]
            public bool Contains(in T item) => _walk.Table->Contains(in item);

            /// <summary>
            /// Reads the version guarding <paramref name="item"/>, reporting it through
            /// <paramref name="version"/>. A zero version means the item is absent and the ref is null.
            /// </summary>
            [MethodImpl(AggressiveInlining)]
            public ref readonly T Read(in T item, out ulong version)
                => ref _walk.Table->ReadKey(in item, out version);

            public ReadOnlyEnumerator GetEnumerator() => new(_walk.Table);
        }

        /// <summary>An enumerator over the read-only items of the set.</summary>
        [NativeContainer]
        [NativeContainerIsReadOnly]
        public ref struct ReadOnlyEnumerator
        {
            private Walk _walk;
            private int _link;

            internal ReadOnlyEnumerator(Storage<T, byte>* table)
                : this(new Walk(table))
            {
            }

            private ReadOnlyEnumerator(Walk walk)
            {
                _walk = walk;
                _link = Storage<T, byte>.Absent;
            }

            [MethodImpl(AggressiveInlining)]
            public bool MoveNext() => _walk.Advance(out _link);

            public void Reset() => _walk.Reset();

            public readonly ReadOnlyEntry Current
            {
                [MethodImpl(AggressiveInlining)] get => new(_walk, _link);
            }
        }

        /// <summary>A read-only item, together with the version guarding it.</summary>
        public readonly struct ReadOnlyEntry
        {
            private readonly Walk _walk;
            private readonly int _link;

            internal ReadOnlyEntry(Walk walk, int link)
            {
                _walk = walk;
                _link = link;
            }

            public ref readonly T Item
            {
                [MethodImpl(AggressiveInlining)] get => ref _walk.Table->KeyRef(_link);
            }

            public ulong Version
            {
                [MethodImpl(AggressiveInlining)] get => _walk.Table->VersionAt(_link);
            }
        }
    }
}
