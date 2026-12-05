#nullable enable

using System;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;

using static System.Runtime.CompilerServices.MethodImplOptions;

namespace NativeRefCollections.Runtime
{
    using CollectionsBridge;

    /// <summary>
    /// A native hash map that provides zero-copy <c>ref</c> access to values
    /// and <b>per-entry</b> <see cref="ulong"/> version tokens for optimistic concurrency.
    /// <para>
    /// Read pattern:
    /// <code>
    /// if (map.TryRead(key, out var value, out var token))
    /// {
    ///     // ... compute new value based on value ...
    ///     if (!map.TryWrite(key, token, newValue))
    ///         // stale — someone else modified this entry
    /// }
    /// </code>
    /// </para>
    /// </summary>
    [NativeContainer]
    [StructLayout(LayoutKind.Sequential)]
    public unsafe struct NativeRefHashMap<TKey, TValue> : IDisposable
        where TKey : unmanaged, IEquatable<TKey>
        where TValue : unmanaged
    {
        private const int MaxCapacity = RefHashMapStorage<TKey, TValue>.MaxCapacity;

        internal RefHashMapStorage<TKey, TValue> Data;

        // -------------------------------------------------------------------
        // Construction
        // -------------------------------------------------------------------

        public NativeRefHashMap(int initialCapacity, AllocatorManager.AllocatorHandle allocator)
        {
            Data = default;
            Data.Init(initialCapacity, allocator);
        }

        // -------------------------------------------------------------------
        // Disposal
        // -------------------------------------------------------------------

        public void Dispose() => Data.Dispose();



        // -------------------------------------------------------------------
        // State
        // -------------------------------------------------------------------

        public readonly bool IsCreated
        {
            [MethodImpl(AggressiveInlining)] get => Data.IsCreated;
        }

        public readonly bool IsEmpty
        {
            [MethodImpl(AggressiveInlining)] get => Data.IsEmpty;
        }

        public readonly int Count
        {
            [MethodImpl(AggressiveInlining)] get => Data.Count;
        }

        public int Capacity
        {
            [MethodImpl(AggressiveInlining)] readonly get => Data.Capacity;
            [MethodImpl(AggressiveInlining)] set => Data.Resize(value);
        }

        // -------------------------------------------------------------------
        // Queries
        // -------------------------------------------------------------------

        [MethodImpl(AggressiveInlining)]
        public readonly bool ContainsKey(in TKey key) => Data.Contains(key);

        [MethodImpl(AggressiveInlining)]
        public readonly bool TryGetValue(in TKey key, out TValue item)
        {
            var idx = Data.Find(key);
            if (idx != -1)
            {
                item = Data.GetValueAtIndex(idx);
                return true;
            }

            item = default;
            return false;
        }

        /// <summary>
        /// Returns a mutable <c>ref</c> to the value for <paramref name="key"/>,
        /// or a null ref if the key is not present.
        /// </summary>
        [MethodImpl(AggressiveInlining)]
        public readonly ref TValue TryGetRefValue(in TKey key) => ref Data.TryGetRefValue(key);

        /// <summary>
        /// Indexer — returns a mutable <c>ref</c> to the value.
        /// Throws if the key is not present (in checked builds).
        /// </summary>
        public readonly ref TValue this[in TKey key]
        {
            [MethodImpl(AggressiveInlining)] get
            {
                ref var result = ref Data.TryGetRefValue(key);
                if (Unsafe.IsNullRef(ref result))
                    ThrowKeyNotPresent(key);

                return ref result;
            }
        }

        // -------------------------------------------------------------------
        // Mutations (no version check — unconditional)
        // -------------------------------------------------------------------

        [MethodImpl(AggressiveInlining)]
        public void Clear() => Data.Clear();

        [MethodImpl(AggressiveInlining)]
        public void TrimExcess() => Data.TrimExcess();

        /// <summary>
        /// Adds a key-value pair. Returns false if the key already exists.
        /// </summary>
        [MethodImpl(AggressiveInlining)]
        public bool TryAdd(in TKey key, in TValue item)
        {
            var idx = Data.TryAdd(key);
            if (idx == -1) return false;

            Data.SetValueAtIndex(idx, item);
            return true;
        }

        /// <summary>
        /// Adds a key-value pair. If the key already exists, overwrites the value.
        /// </summary>
        [MethodImpl(AggressiveInlining)]
        public void Add(in TKey key, in TValue item)
        {
            var idx = Data.TryAdd(key);
            if (idx != -1)
            {
                // New key — value already written by TryAddWithVersion logic,
                // but we need to write it here since TryAdd doesn't write values.
                Data.SetValueAtIndex(idx, item);
                return;
            }

            // Key already exists — overwrite the value
            idx = Data.Find(key);
            if (idx != -1)
            {
                Data.SetVersionedValueAtIndex(idx, item);
                return;
            }

            // Should not reach here, but just in case
            if (Capacity == MaxCapacity)
            {
                ThrowAtMaxCapacity();
                return;
            }

            ThrowKeyAlreadyAdded(key);
        }

        /// <summary>
        /// Removes a key-value pair. Returns true if the key was found.
        /// </summary>
        [MethodImpl(AggressiveInlining)]
        public bool Remove(in TKey key) => Data.TryRemove(key);

        /// <summary>
        /// Sets the value for an existing key, or adds it if not present.
        /// </summary>
        [MethodImpl(AggressiveInlining)]
        public void SetValue(in TKey key, in TValue value)
        {
            var idx = Data.Find(key);
            if (idx == -1)
            {
                TryAdd(key, value);
                return;
            }

            Data.SetValueAtIndex(idx, value);
        }

        // -------------------------------------------------------------------
        // Optimistic concurrency (per-entry version tokens)
        // -------------------------------------------------------------------

        /// <summary>
        /// Reads the value for <paramref name="key"/> and its current version token.
        /// Returns false if the key is not found.
        /// </summary>
        /// <param name="key">The key to look up.</param>
        /// <param name="value">The current value (copied).</param>
        /// <param name="version">The entry's version token at the time of the read.</param>
        [MethodImpl(AggressiveInlining)]
        public readonly bool TryRead(in TKey key, out TValue value, out ulong version)
            => Data.TryReadWithVersion(key, out value, out version);

        /// <summary>
        /// Optimistic write: writes <paramref name="value"/> only if the entry's
        /// version still matches <paramref name="expectedVersion"/>.
        /// Returns true on success, false if the key is missing or the version is stale.
        /// </summary>
        /// <param name="key">The key to write.</param>
        /// <param name="expectedVersion">The version token obtained from a prior <see cref="TryRead"/>.</param>
        /// <param name="value">The new value.</param>
        [MethodImpl(AggressiveInlining)]
        public bool TryWrite(in TKey key, ulong expectedVersion, in TValue value)
            => Data.TryWriteByKey(key, expectedVersion, value);

        /// <summary>
        /// Adds a new key-value pair and returns its initial version token (1),
        /// or 0 if the key already exists.
        /// </summary>
        [MethodImpl(AggressiveInlining)]
        public ulong TryAddWithVersion(in TKey key, in TValue value)
            => Data.TryAddWithVersion(key, value);

        /// <summary>
        /// Gets the current version token for <paramref name="key"/>.
        /// Returns 0 if the key is not found.
        /// </summary>
        [MethodImpl(AggressiveInlining)]
        public readonly ulong GetVersion(in TKey key)
        {
            var idx = Data.Find(key);
            return idx != -1 ? Data.GetVersion(idx) : 0UL;
        }

        // -------------------------------------------------------------------
        // Enumeration
        // -------------------------------------------------------------------

        /// <summary>
        /// Returns an enumerator over the key-value pairs of this hash map.
        /// </summary>
        public Enumerator GetEnumerator()
        {
            fixed (RefHashMapStorage<TKey, TValue>* data = &Data)
            {
                return new Enumerator
                {
                    EnumeratorHelper = new EnumeratorHelper(data)
                };
            }
        }

        /// <summary>
        /// An enumerator over the key-value pairs of a container.
        /// </summary>
        [NativeContainer]
        [NativeContainerIsReadOnly]
        public struct Enumerator
        {
            [NativeDisableUnsafePtrRestriction]
            internal EnumeratorHelper EnumeratorHelper;

            [MethodImpl(AggressiveInlining)]
            public bool MoveNext() => EnumeratorHelper.MoveNext();

            public void Reset() => EnumeratorHelper.Reset();

            public readonly KVPair<TKey, TValue> Current
            {
                [MethodImpl(AggressiveInlining)] get => EnumeratorHelper.GetCurrent();
            }
        }

        /// <summary>
        /// Internal enumerator helper that walks the storage directly.
        /// </summary>
        internal struct EnumeratorHelper
        {
            [NativeDisableUnsafePtrRestriction]
            private readonly RefHashMapStorage<TKey, TValue>* _data;

            private int _index;
            private int _bucketIndex;
            private int _nextIndex;

            public EnumeratorHelper(RefHashMapStorage<TKey, TValue>* data)
            {
                _data = data;
                _index = -1;
                _bucketIndex = 0;
                _nextIndex = -1;
            }

            [MethodImpl(AggressiveInlining)]
            public bool MoveNext() => _data->MoveNext(ref _bucketIndex, ref _nextIndex, out _index);

            public void Reset()
            {
                _index = -1;
                _bucketIndex = 0;
                _nextIndex = -1;
            }

            [MethodImpl(AggressiveInlining)]
            public readonly KVPair<TKey, TValue> GetCurrent()
                => new(data: _data, index: _index, key: _index != -1 ? _data->GetKeyAtIndex(_index) : default);
        }

        // -------------------------------------------------------------------
        // ReadOnly view
        // -------------------------------------------------------------------

        public ReadOnly AsReadOnly()
        {
            fixed (RefHashMapStorage<TKey, TValue>* data = &Data)
            {
                return new ReadOnly(data);
            }
        }

        [NativeContainer]
        [NativeContainerIsReadOnly]
        public readonly struct ReadOnly
        {
            [NativeDisableUnsafePtrRestriction]
            private readonly RefHashMapStorage<TKey, TValue>* _data;

            internal ReadOnly(RefHashMapStorage<TKey, TValue>* data)
            {
                _data = data;
            }

            public bool IsCreated => _data->IsCreated;
            public bool IsEmpty => _data->IsEmpty;
            public int Count => _data->Count;
            public int Capacity => _data->Capacity;

            [MethodImpl(AggressiveInlining)]
            public bool ContainsKey(in TKey key) => _data->Contains(key);

            [MethodImpl(AggressiveInlining)]
            public bool TryGetValue(in TKey key, out TValue item)
            {
                var idx = _data->Find(key);
                if (idx != -1)
                {
                    item = _data->GetValueAtIndex(idx);
                    return true;
                }

                item = default;
                return false;
            }

            /// <summary>
            /// Reads the value and its version token. Read-only view cannot write.
            /// </summary>
            [MethodImpl(AggressiveInlining)]
            public readonly bool TryRead(in TKey key, out TValue value, out ulong version)
                => _data->TryReadWithVersion(key, out value, out version);

            [MethodImpl(AggressiveInlining)]
            public readonly ulong GetVersion(in TKey key)
            {
                var idx = _data->Find(key);
                return idx != -1 ? _data->GetVersion(idx) : 0UL;
            }

            public ref readonly TValue this[in TKey key]
            {
                [MethodImpl(AggressiveInlining)] get
                {
                    ref var result = ref _data->TryGetRefValue(key);
                    if (Unsafe.IsNullRef(ref result))
                        ThrowKeyNotPresent(key);

                    return ref result;
                }
            }

            public ReadOnlyEnumerator GetEnumerator() => new(_data);
        }

        [NativeContainer]
        [NativeContainerIsReadOnly]
        public ref struct ReadOnlyEnumerator
        {
            private readonly RefHashMapStorage<TKey, TValue>* _data;
            private int _index;
            private int _bucketIndex;
            private int _nextIndex;

            internal ReadOnlyEnumerator(RefHashMapStorage<TKey, TValue>* data)
            {
                _data = data;
                _index = -1;
                _bucketIndex = 0;
                _nextIndex = -1;
            }

            [MethodImpl(AggressiveInlining)]
            public bool MoveNext() => _data->MoveNext(ref _bucketIndex, ref _nextIndex, out _index);

            public void Reset()
            {
                _index = -1;
                _bucketIndex = 0;
                _nextIndex = -1;
            }

            /// <summary>
            /// The current entry as a read-only snapshot with Key, Value and Version.
            /// </summary>
            public readonly ReadOnlyEntry Current => new()
            {
                Data = _data,
                Index = _index
            };

            public readonly TKey CurrentKey
            {
                [MethodImpl(AggressiveInlining)] get => _index != -1 ? _data->GetKeyAtIndex(_index) : default;
            }

            public readonly ref readonly TValue CurrentValue
            {
                [MethodImpl(AggressiveInlining)] get => ref UnsafeUtility.ArrayElementAsRef<TValue>(_data->Ptr, _index);
            }

            public readonly ulong CurrentVersion
            {
                [MethodImpl(AggressiveInlining)] get => _index != -1 ? _data->GetVersion(_index) : 0UL;
            }
        }

        /// <summary>
        /// A read-only snapshot of a single entry, returned by <see cref="ReadOnlyEnumerator.Current"/>.
        /// </summary>
        public struct ReadOnlyEntry
        {
            [NativeDisableUnsafePtrRestriction]
            internal RefHashMapStorage<TKey, TValue>* Data;
            internal int Index;

            /// <summary>The key.</summary>
            public readonly TKey Key
            {
                [MethodImpl(AggressiveInlining)] get => Index != -1 ? Data->GetKeyAtIndex(Index) : default;
            }

            /// <summary>A <c>ref readonly</c> to the value — no copy.</summary>
            public readonly ref readonly TValue Value
            {
                [MethodImpl(AggressiveInlining)] get => ref UnsafeUtility.ArrayElementAsRef<TValue>(Data->Ptr, Index);
            }

            /// <summary>The per-entry version token.</summary>
            public readonly ulong Version
            {
                [MethodImpl(AggressiveInlining)] get => Index != -1 ? Data->GetVersion(Index) : 0UL;
            }
        }

        // -------------------------------------------------------------------
        // Error helpers
        // -------------------------------------------------------------------

        [Conditional("ENABLE_UNITY_COLLECTIONS_CHECKS"), Conditional("UNITY_DOTS_DEBUG")]
        private static void ThrowKeyNotPresent(in TKey key)
        {
            throw new ArgumentException($"Key: {key} is not present.");
        }

        [Conditional("ENABLE_UNITY_COLLECTIONS_CHECKS"), Conditional("UNITY_DOTS_DEBUG")]
        private static void ThrowKeyAlreadyAdded(in TKey key)
        {
            throw new ArgumentException($"An item with the same key has already been added: {key}");
        }

        [Conditional("ENABLE_UNITY_COLLECTIONS_CHECKS"), Conditional("UNITY_DOTS_DEBUG")]
        private readonly void ThrowAtMaxCapacity()
        {
            throw new InvalidOperationException(
                $"Capacity is insufficient, and resize would fail (Capacity {Capacity} / {MaxCapacity}, Count {Count})!");
        }
    }

    /// <summary>
    /// A key-value pair returned by the enumerator.
    /// Provides <c>ref</c> access to the value without copying.
    /// </summary>
    public unsafe struct KVPair<TKey, TValue>
        where TKey : unmanaged, IEquatable<TKey>
        where TValue : unmanaged
    {
        [NativeDisableUnsafePtrRestriction]
        private readonly RefHashMapStorage<TKey, TValue>* _data;
        private readonly int _index;

        internal KVPair(TKey key, RefHashMapStorage<TKey, TValue>* data, int index)
        {
            Key = key;
            _data = data;
            _index = index;
        }

        /// <summary>The key.</summary>
        public readonly TKey Key { get; }

        /// <summary>A <c>ref</c> to the value — no copy.</summary>
        public ref TValue Value
        {
            [MethodImpl(AggressiveInlining)] get
            {
                if (_index == -1 || _data == null) return ref Unsafe.NullRef<TValue>();

                return ref _data->GetRefValue(_index);
            }
        }

        /// <summary>The per-entry version token.</summary>
        public readonly ulong Version
        {
            [MethodImpl(AggressiveInlining)] get
            {
                if (_index == -1 || _data == null) return 0UL;

                return _data->GetVersion(_index);
            }
        }

        /// <summary>An invalid (null) pair.</summary>
        public static KVPair<TKey, TValue> Null => default;
    }
}
