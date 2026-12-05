#nullable enable

using System;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;

using static System.Runtime.CompilerServices.MethodImplOptions;

namespace NativeRefCollections.Runtime.CollectionsBridge
{
    /// <summary>
    /// Self-contained open-addressing (chaining) hash map storage.
    /// Uses only public Unity.Collections APIs — no asmref to Unity.Collections internals.
    /// Includes <b>per-entry</b> <see cref="ulong"/> version tokens for optimistic concurrency.
    /// </summary>
    internal unsafe struct RefHashMapStorage<TKey, TValue>
        where TKey : unmanaged, IEquatable<TKey>
        where TValue : unmanaged
    {
        // -------------------------------------------------------------------
        // Constants
        // -------------------------------------------------------------------

        internal const int MinCapacity = 4;
        internal const int MaxCapacity = 1 << 28; // 268 435 456
        private const int CacheLineSize = 64;

        // -------------------------------------------------------------------
        // Fields — single contiguous allocation layout:
        //   [values:   sizeof(TValue) * Capacity]
        //   [keys:     sizeof(TKey)   * Capacity]
        //   [versions: sizeof(ulong)  * Capacity]   ← per-entry version tokens
        //   [next:     sizeof(int)    * Capacity]
        //   [buckets:  sizeof(int)    * BucketCapacity]
        // -------------------------------------------------------------------

        [NativeDisableUnsafePtrRestriction] private byte* _ptr;
        [NativeDisableUnsafePtrRestriction] private TValue* _valuePtr;

        private TKey*   _keys;
        private ulong*  _versions;
        private int*    _next;
        private int*    _buckets;

        private int _capacity;        // entry slot count (power of 2)
        private int _bucketCapacity;  // bucket count (power of 2, >= capacity)
        private int _count;           // live entries
        private int _allocatedIndex;  // high-water mark for append
        private int _firstFreeIdx;    // head of free list (-1 = empty)
        private int _sizeOfTValue;    // cached sizeof(TValue)
        private AllocatorManager.AllocatorHandle _allocator;

        // -------------------------------------------------------------------
        // Properties
        // -------------------------------------------------------------------

        public readonly bool IsCreated => _ptr != null;
        public readonly bool IsEmpty => !IsCreated || _count == 0;
        public readonly int Count => _count;
        public readonly int Capacity => _capacity;

        public readonly byte* Ptr => _ptr;
        public readonly TKey* Keys => _keys;
        public readonly ulong* Versions => _versions;
        public readonly int* Next => _next;
        public readonly int* Buckets => _buckets;
        public readonly AllocatorManager.AllocatorHandle Allocator => _allocator;

        // -------------------------------------------------------------------
        // Lifecycle
        // -------------------------------------------------------------------

        public void Init(int initialCapacity, AllocatorManager.AllocatorHandle allocator)
        {
            CheckCapacity(initialCapacity);

            _count = 0;
            _allocatedIndex = 0;
            _firstFreeIdx = -1;
            _sizeOfTValue = UnsafeUtility.SizeOf<TValue>();
            _allocator = allocator;

            var cap = CalcCapacityCeilPow2(Math.Max(initialCapacity, MinCapacity));
            _capacity = cap;
            _bucketCapacity = GetBucketSize(cap);

            var totalSize = CalculateDataSize(cap, _bucketCapacity, _sizeOfTValue,
                out var valueOffset, out var keyOffset, out var versionOffset,
                out var nextOffset, out var bucketOffset);

            _ptr = (byte*)AllocatorManager.Allocate(allocator, (int)totalSize, CacheLineSize);
            // Pointers into sub-regions — computed from the base pointer
            _valuePtr = (TValue*)(_ptr + valueOffset);
            _keys = (TKey*)(_ptr + keyOffset);
            _versions = (ulong*)(_ptr + versionOffset);
            _next = (int*)(_ptr + nextOffset);
            _buckets = (int*)(_ptr + bucketOffset);

            Clear();
        }

        public void Dispose()
        {
            if (_ptr == null) return;

            var totalSize = CalculateDataSize(_capacity, _bucketCapacity, _sizeOfTValue,
                out _, out _, out _, out _, out _);
            AllocatorManager.Free(_allocator, _ptr, (int)totalSize, CacheLineSize);
            _ptr = null;
            _valuePtr = null;
            _keys = null;
            _versions = null;
            _next = null;
            _buckets = null;
            _count = 0;
            _bucketCapacity = 0;
        }

        // -------------------------------------------------------------------
        // Per-entry version access
        // -------------------------------------------------------------------

        /// <summary>
        /// Gets the version token for the entry at <paramref name="idx"/>.
        /// </summary>
        public readonly ulong GetVersion(int idx) => _versions[idx];

        /// <summary>
        /// Sets the version token for the entry at <paramref name="idx"/>.
        /// </summary>
        public void SetVersion(int idx, ulong version) => _versions[idx] = version;

        /// <summary>
        /// Increments the version token for the entry at <paramref name="idx"/>.
        /// </summary>
        public void BumpVersion(int idx) => _versions[idx]++;

        // -------------------------------------------------------------------
        // Mutations
        // -------------------------------------------------------------------

        public void Clear()
        {
            UnsafeUtility.MemSet(_buckets, 0xff, (long)_bucketCapacity * sizeof(int));
            UnsafeUtility.MemSet(_next, 0xff, (long)_capacity * sizeof(int));
            UnsafeUtility.MemSet(_versions, 0, (long)_capacity * sizeof(ulong));

            _count = 0;
            _firstFreeIdx = -1;
            _allocatedIndex = 0;
        }

        /// <summary>
        /// Finds the entry index for <paramref name="key"/>, or -1 if not found.
        /// </summary>
        public readonly int Find(in TKey key)
        {
            if (_allocatedIndex <= 0) return -1;

            var bucket = GetBucket(key);
            var entryIdx = _buckets[bucket];

            if ((uint)entryIdx >= (uint)_capacity) return -1;

            var nextPtrs = _next;
            while (!UnsafeUtility.ReadArrayElement<TKey>(_keys, entryIdx).Equals(key))
            {
                entryIdx = nextPtrs[entryIdx];
                if ((uint)entryIdx >= (uint)_capacity) return -1;
            }

            return entryIdx;
        }

        public readonly bool Contains(in TKey key) => Find(key) != -1;

        /// <summary>
        /// Tries to add a new key. Returns the entry index, or -1 if the key already exists.
        /// Automatically resizes when load factor exceeds threshold.
        /// </summary>
        public int TryAdd(in TKey key)
        {
            if (Find(key) != -1) return -1;

            // Need a new slot
            if (_allocatedIndex >= _capacity && _firstFreeIdx < 0)
            {
                if (_capacity == MaxCapacity) return -1;

                var newCap = CalcCapacityCeilPow2(_capacity + Math.Max(MinCapacity, _capacity / 2));
                Resize(newCap);
            }

            int idx;
            if (_firstFreeIdx >= 0)
            {
                idx = _firstFreeIdx;
                _firstFreeIdx = _next[idx];
            }
            else
            {
                idx = _allocatedIndex++;
            }

            CheckIndex(idx);

            UnsafeUtility.WriteArrayElement(_keys, idx, key);
            _versions[idx] = 1; // New entry starts at version 1

            var bucket = GetBucket(key);
            _next[idx] = _buckets[bucket];
            _buckets[bucket] = idx;
            _count++;

            return idx;
        }

        /// <summary>
        /// Tries to remove a key. Returns true if the key was found and removed.
        /// </summary>
        public bool TryRemove(in TKey key)
        {
            if (_capacity == 0) return false;

            var bucket = GetBucket(key);
            var prevEntry = -1;
            var entryIdx = _buckets[bucket];

            while (entryIdx >= 0 && entryIdx < _capacity)
            {
                if (UnsafeUtility.ReadArrayElement<TKey>(_keys, entryIdx).Equals(key))
                {
                    // Unlink from chain
                    if (prevEntry < 0)
                        _buckets[bucket] = _next[entryIdx];
                    else
                        _next[prevEntry] = _next[entryIdx];

                    // Push to free list
                    _next[entryIdx] = _firstFreeIdx;
                    _firstFreeIdx = entryIdx;

                    // Zero out version so stale tokens don't match a reused slot
                    _versions[entryIdx] = 0;

                    _count--;
                    return true;
                }

                prevEntry = entryIdx;
                entryIdx = _next[entryIdx];
            }

            return false;
        }

        // -------------------------------------------------------------------
        // Value access (by index)
        // -------------------------------------------------------------------

        /// <summary>
        /// Returns a mutable <c>ref</c> to the value at <paramref name="idx"/>.
        /// </summary>
        public readonly ref TValue GetRefValue(int idx)
            => ref UnsafeUtility.ArrayElementAsRef<TValue>(_valuePtr, idx);

        /// <summary>
        /// Returns a <c>ref readonly</c> to the value at <paramref name="idx"/>.
        /// </summary>
        public readonly ref readonly TValue GetRefValueReadonly(int idx)
            => ref UnsafeUtility.ArrayElementAsRef<TValue>(_valuePtr, idx);

        /// <summary>
        /// Reads the value at the given entry index.
        /// </summary>
        public readonly TValue GetValueAtIndex(int idx)
            => UnsafeUtility.ReadArrayElement<TValue>(_valuePtr, idx);

        /// <summary>
        /// Writes the value at the given entry index. Does NOT bump the version.
        /// Use <see cref="TryWriteValue"/> for versioned writes.
        /// </summary>
        public readonly void SetValueAtIndex(int idx, in TValue value)
            => UnsafeUtility.WriteArrayElement(_valuePtr, idx, value);

        /// <summary>
        /// Versioned write: writes the value and bumps the entry's version token.
        /// </summary>
        public readonly void SetVersionedValueAtIndex(int idx, in TValue value)
        {
            UnsafeUtility.WriteArrayElement(_valuePtr, idx, value);
            _versions[idx]++;
        }

        /// <summary>
        /// Optimistic concurrency write: writes the value only if the current
        /// entry version matches <paramref name="expectedVersion"/>.
        /// Returns true on success, false if the version was stale (concurrent modification).
        /// </summary>
        public readonly bool TryWriteValue(int idx, ulong expectedVersion, in TValue value)
        {
            if (_versions[idx] != expectedVersion) return false;

            UnsafeUtility.WriteArrayElement(_valuePtr, idx, value);
            _versions[idx]++;
            return true;
        }

        /// <summary>
        /// Returns a mutable <c>ref</c> to the value for <paramref name="key"/>,
        /// or a null ref if the key is not present. Does NOT bump the version.
        /// </summary>
        public readonly ref TValue TryGetRefValue(in TKey key)
        {
            var idx = Find(key);
            if (idx != -1)
                return ref UnsafeUtility.ArrayElementAsRef<TValue>(_valuePtr, idx);

            return ref Unsafe.NullRef<TValue>();
        }

        /// <summary>
        /// Reads the key at the given entry index.
        /// </summary>
        public readonly TKey GetKeyAtIndex(int idx)
            => UnsafeUtility.ReadArrayElement<TKey>(_keys, idx);

        // -------------------------------------------------------------------
        // Optimistic concurrency: TryWrite by key
        // -------------------------------------------------------------------

        /// <summary>
        /// Finds the entry for <paramref name="key"/>, reads its value,
        /// and returns the current version token via <paramref name="version"/>.
        /// Returns false if the key is not found.
        /// </summary>
        public readonly bool TryReadWithVersion(in TKey key, out TValue value, out ulong version)
        {
            var idx = Find(key);
            if (idx != -1)
            {
                value = UnsafeUtility.ReadArrayElement<TValue>(_valuePtr, idx);
                version = _versions[idx];
                return true;
            }

            value = default;
            version = 0;
            return false;
        }

        /// <summary>
        /// Optimistic write by key: writes <paramref name="value"/> only if the
        /// current entry version matches <paramref name="expectedVersion"/>.
        /// Returns true on success, false if the key is missing or version is stale.
        /// </summary>
        public readonly bool TryWriteByKey(in TKey key, ulong expectedVersion, in TValue value)
        {
            var idx = Find(key);
            if (idx == -1) return false;
            if (_versions[idx] != expectedVersion) return false;

            UnsafeUtility.WriteArrayElement(_valuePtr, idx, value);
            _versions[idx]++;
            return true;
        }

        /// <summary>
        /// Adds a new key-value pair with an initial version of 1.
        /// Returns the new version token, or 0 if the key already exists.
        /// </summary>
        public ulong TryAddWithVersion(in TKey key, in TValue value)
        {
            var idx = TryAdd(key);
            if (idx == -1) return 0;

            UnsafeUtility.WriteArrayElement(_valuePtr, idx, value);
            // Version is already 1 from TryAdd
            return 1;
        }

        // -------------------------------------------------------------------
        // Resize and capacity
        // -------------------------------------------------------------------

        public void Resize(int newCapacity)
        {
            CheckCapacity(newCapacity);
            newCapacity = Math.Max(newCapacity, _count);

            var newBucketCapacity = CalcCapacityCeilPow2(GetBucketSize(newCapacity));
            if (_capacity == newCapacity && _bucketCapacity == newBucketCapacity) return;

            ResizeExact(newCapacity, newBucketCapacity);
        }

        public void TrimExcess()
        {
            var cap = CalcCapacityCeilPow2(Math.Max(_count, MinCapacity));
            ResizeExact(cap, CalcCapacityCeilPow2(GetBucketSize(cap)));
        }

        // -------------------------------------------------------------------
        // Enumerator support
        // -------------------------------------------------------------------

        [MethodImpl(AggressiveInlining)]
        public bool MoveNext(ref int bucketIndex, ref int nextIndex, out int index)
        {
            if (nextIndex == -1) return MoveNextSearch(ref bucketIndex, ref nextIndex, out index);

            index = nextIndex;
            nextIndex = _next[nextIndex];
            return true;
        }

        private bool MoveNextSearch(ref int bucketIndex, ref int nextIndex, out int index)
        {
            for (var i = bucketIndex; i < _bucketCapacity; i++)
            {
                var idx = _buckets[i];
                if (idx == -1) continue;

                index = idx;
                bucketIndex = i + 1;
                nextIndex = _next[idx];
                return true;
            }

            index = -1;
            bucketIndex = _bucketCapacity;
            nextIndex = -1;
            return false;
        }

        // -------------------------------------------------------------------
        // Static allocation helpers
        // -------------------------------------------------------------------

        public static RefHashMapStorage<TKey, TValue>* Alloc(int capacity, AllocatorManager.AllocatorHandle allocator)
        {
            var data = (RefHashMapStorage<TKey, TValue>*)AllocatorManager.Allocate(
                allocator,
                sizeof(RefHashMapStorage<TKey, TValue>),
                UnsafeUtility.AlignOf<RefHashMapStorage<TKey, TValue>>(),
                1);
            data->Init(capacity, allocator);
            return data;
        }

        public static void Free(RefHashMapStorage<TKey, TValue>* instance)
        {
            if (instance == null)
                throw new InvalidOperationException("Hash based container has yet to be created or has been destroyed!");

            instance->Dispose();
            AllocatorManager.Free(instance->Allocator, instance,
                sizeof(RefHashMapStorage<TKey, TValue>),
                UnsafeUtility.AlignOf<RefHashMapStorage<TKey, TValue>>(), 1);
        }

        // -------------------------------------------------------------------
        // Private helpers
        // -------------------------------------------------------------------

        private readonly int GetBucket(in TKey key)
            => (int)((uint)key.GetHashCode() & (_bucketCapacity - 1));

        private void ResizeExact(int newCapacity, int newBucketCapacity)
        {
            // Calculate old size for freeing later
            var oldTotalSize = CalculateDataSize(_capacity, _bucketCapacity, _sizeOfTValue,
                out _, out _, out _, out _, out _);

            var oldPtr = _ptr;
            var oldValuePtr = _valuePtr;
            var oldKeys = _keys;
            var oldVersions = _versions;
            var oldNext = _next;
            var oldBuckets = _buckets;
            var oldBucketCapacity = _bucketCapacity;

            // Allocate new memory
            var totalSize = CalculateDataSize(newCapacity, newBucketCapacity, _sizeOfTValue,
                out var valueOffset, out var keyOffset, out var versionOffset, out var nextOffset, out var bucketOffset);

            _ptr = (byte*)AllocatorManager.Allocate(_allocator, (int)totalSize, CacheLineSize);
            _valuePtr = (TValue*)(_ptr + valueOffset);
            _keys = (TKey*)(_ptr + keyOffset);
            _versions = (ulong*)(_ptr + versionOffset);
            _next = (int*)(_ptr + nextOffset);
            _buckets = (int*)(_ptr + bucketOffset);
            _capacity = newCapacity;
            _bucketCapacity = newBucketCapacity;

            // Reset state
            UnsafeUtility.MemSet(_buckets, 0xff, (long)_bucketCapacity * sizeof(int));
            UnsafeUtility.MemSet(_next, 0xff, (long)_capacity * sizeof(int));
            UnsafeUtility.MemSet(_versions, 0, (long)_capacity * sizeof(ulong));
            _count = 0;
            _firstFreeIdx = -1;
            _allocatedIndex = 0;

            // Re-insert all old entries, preserving their version tokens
            for (int i = 0; i < oldBucketCapacity; i++)
            {
                for (int idx = oldBuckets[i]; idx != -1; idx = oldNext[idx])
                {
                    var newIdx = TryAddInternalPreserveVersion(oldKeys[idx], oldVersions[idx]);

                    // Copy value
                    UnsafeUtility.MemCpy(
                        (byte*)_valuePtr + (long)_sizeOfTValue * newIdx,
                        (byte*)oldValuePtr + (long)_sizeOfTValue * idx,
                        _sizeOfTValue);
                }
            }

            // Free old memory
            AllocatorManager.Free(_allocator, oldPtr, (int)oldTotalSize, CacheLineSize);
        }

        /// <summary>
        /// Internal TryAdd used during resize. Preserves the version token from the old entry.
        /// </summary>
        private int TryAddInternalPreserveVersion(in TKey key, ulong version)
        {
            int idx;
            if (_firstFreeIdx >= 0)
            {
                idx = _firstFreeIdx;
                _firstFreeIdx = _next[idx];
            }
            else
            {
                idx = _allocatedIndex++;
            }

            CheckIndex(idx);

            UnsafeUtility.WriteArrayElement(_keys, idx, key);
            _versions[idx] = version; // Preserve the original version token

            var bucket = GetBucket(key);
            _next[idx] = _buckets[bucket];
            _buckets[bucket] = idx;
            _count++;

            return idx;
        }

        private static int CalcCapacityCeilPow2(int capacity)
        {
            if (capacity <= 0) return MinCapacity;

            capacity--;
            capacity |= capacity >> 1;
            capacity |= capacity >> 2;
            capacity |= capacity >> 4;
            capacity |= capacity >> 8;
            capacity |= capacity >> 16;
            capacity++;

            return Math.Max(capacity, MinCapacity);
        }

        private static int GetBucketSize(int capacity) => capacity * 2;

        private static long CalculateDataSize(int capacity, int bucketCapacity, int sizeOfTValue,
            out long valueOffset, out long keyOffset, out long versionOffset,
            out long nextOffset, out long bucketOffset)
        {
            long sizeOfTKey = UnsafeUtility.SizeOf<TKey>();
            const long sizeOfInt = sizeof(int);
            const long sizeOfULong = sizeof(ulong);

            var valuesSize = (long)sizeOfTValue * capacity;
            var keysSize = sizeOfTKey * capacity;
            var versionsSize = sizeOfULong * capacity;
            var nextSize = sizeOfInt * capacity;
            var bucketSize = sizeOfInt * bucketCapacity;

            valueOffset = 0;
            keyOffset = valueOffset + valuesSize;
            versionOffset = keyOffset + keysSize;
            nextOffset = versionOffset + versionsSize;
            bucketOffset = nextOffset + nextSize;

            return valuesSize + keysSize + versionsSize + nextSize + bucketSize;
        }

        [Conditional("ENABLE_UNITY_COLLECTIONS_CHECKS"), Conditional("UNITY_DOTS_DEBUG")]
        private readonly void CheckIndex(int idx)
        {
            if ((uint)idx >= (uint)_capacity)
                throw new InvalidOperationException($"Internal HashMap error. idx {idx}");
        }

        [Conditional("ENABLE_UNITY_COLLECTIONS_CHECKS"), Conditional("UNITY_DOTS_DEBUG")]
        private static void CheckCapacity(int capacity)
        {
            if (capacity > MaxCapacity)
                throw new ArgumentException($"Capacity {capacity} value too large. Maximum capacity is {MaxCapacity}.");
        }
    }
}
