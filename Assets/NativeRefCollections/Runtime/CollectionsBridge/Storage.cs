#nullable enable

using System;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;

using static System.Runtime.CompilerServices.MethodImplOptions;

// ReSharper disable once CheckNamespace
namespace NativeRefCollections.CollectionsBridge
{
    /// <summary>
    /// A chaining hash table living in its own allocation, where every entry carries its own version.
    /// A version starts at 1 on insert and rises by one with every write that lands, so a version
    /// handed out earlier stops matching the moment anything else touches that entry.
    /// <para>
    /// The table owns its own storage and is reached through a pointer, so it outlives the stack it
    /// was created on. Rent one with <see cref="Alloc"/> and give it back with <see cref="Free"/>.
    /// </para>
    /// </summary>
    internal unsafe struct Storage<TKey, TValue> : IDisposable
        where TKey : unmanaged, IEquatable<TKey>
        where TValue : unmanaged
    {
        internal const int Absent = -1;

        private const int MinCapacity = 8;
        private const int MaxCapacity = 1 << 28;
        private const int CacheLineSize = 64;

        // One block holds, in order: values, keys, versions, links, buckets.
        [NativeDisableUnsafePtrRestriction] private byte* _block;

        private int _bucketCount;
        private int _count;
        private int _capacity;
        private int _highWater;
        private int _firstFree;

        private long _keyOffset;
        private long _versionOffset;
        private long _linkOffset;
        private long _bucketOffset;

        internal readonly bool IsCreated => _block != null;
        internal readonly bool IsEmpty => Count == 0;
        internal readonly int Count => _count;
        internal readonly int Capacity => _capacity;

        internal AllocatorManager.AllocatorHandle Allocator { get; private set; }

        // -----------------------------------------------------------------------
        // Lifetime
        // -----------------------------------------------------------------------

        /// <summary>Rents a table over its own allocation and initializes it.</summary>
        internal static Storage<TKey, TValue>* Alloc(int initialCapacity, AllocatorManager.AllocatorHandle allocator)
        {
            var table = (Storage<TKey, TValue>*)AllocatorManager.Allocate(
                allocator,
                sizeof(Storage<TKey, TValue>),
                UnsafeUtility.AlignOf<Storage<TKey, TValue>>());

            table->Init(initialCapacity, allocator);
            return table;
        }

        /// <summary>Returns a rented table, releasing the storage it holds.</summary>
        internal static void Free(Storage<TKey, TValue>* table)
        {
            if (table == null)
                throw new InvalidOperationException("The table has yet to be created or has been freed!");

            table->Dispose();
            AllocatorManager.Free(table->Allocator, table,
                sizeof(Storage<TKey, TValue>), UnsafeUtility.AlignOf<Storage<TKey, TValue>>());
        }

        private void Init(int initialCapacity, AllocatorManager.AllocatorHandle allocator)
        {
            CheckCapacity(initialCapacity);

            _capacity = CeilPow2(Math.Max(initialCapacity, MinCapacity));
            _bucketCount = Capacity * 2;
            _count = 0;
            _highWater = 0;
            _firstFree = Absent;
            Allocator = allocator;

            _block = (byte*)AllocatorManager.Allocate(allocator, BlockSize(Capacity, _bucketCount), CacheLineSize);
            Layout();
            Reset();
        }

        public void Dispose()
        {
            if (_block == null) return;

            AllocatorManager.Free(Allocator, _block, BlockSize(Capacity, _bucketCount), CacheLineSize);
            _block = null;
        }

        // -----------------------------------------------------------------------
        // Lookup
        // -----------------------------------------------------------------------

        internal readonly bool Contains(in TKey key) => LinkOf(key) != Absent;

        /// <summary>Walks the chain of <paramref name="key"/> to its entry, or <see cref="Absent"/> when absent.</summary>
        private readonly int LinkOf(in TKey key)
        {
            if (_highWater == 0) return Absent;

            var link = Buckets[BucketOf(key)];
            if ((uint)link >= (uint)Capacity) return Absent;

            while (!KeyOf(link).Equals(key))
            {
                link = Links[link];
                if ((uint)link >= (uint)Capacity) return Absent;
            }

            return link;
        }

        internal readonly TKey KeyOf(int link) => UnsafeUtility.ReadArrayElement<TKey>(Keys, link);

        internal readonly ref readonly TKey KeyRef(int link) => ref UnsafeUtility.ArrayElementAsRef<TKey>(Keys, link);

        internal readonly ulong VersionAt(int link) => Versions[link];

        internal readonly ref readonly TValue ValueAt(int link) => ref UnsafeUtility.ArrayElementAsRef<TValue>(Values, link);

        /// <summary>
        /// Reads the value of <paramref name="key"/> as a view, reporting its version through
        /// <paramref name="version"/>. A zero version means the key is absent and the ref is null.
        /// </summary>
        internal readonly ref readonly TValue Read(in TKey key, out ulong version)
        {
            var link = LinkOf(key);
            if (link == Absent)
            {
                version = 0UL;
                return ref Unsafe.NullRef<TValue>();
            }

            version = Versions[link];
            return ref ValueAt(link);
        }

        /// <summary>
        /// The same over the key region, where the set keeps the item as the key itself.
        /// </summary>
        internal readonly ref readonly TKey ReadKey(in TKey key, out ulong version)
        {
            var link = LinkOf(key);
            if (link == Absent)
            {
                version = 0UL;
                return ref Unsafe.NullRef<TKey>();
            }

            version = Versions[link];
            return ref KeyRef(link);
        }

        // -----------------------------------------------------------------------
        // Writes — each takes a version read earlier and reports whether it still holds
        // -----------------------------------------------------------------------

        /// <summary>
        /// Inserts a fresh entry under version 1, reporting that version through <paramref name="version"/>
        /// and returning <c>false</c> when the key is already taken.
        /// </summary>
        internal bool Insert(in TKey key, in TValue value, out ulong version)
        {
            version = 0UL;
            if (LinkOf(key) != Absent) return false;

            var link = Reserve();
            if (link == Absent) return false;

            UnsafeUtility.WriteArrayElement(Keys, link, key);
            UnsafeUtility.WriteArrayElement(Values, link, value);
            Versions[link] = version = 1UL;

            var bucket = BucketOf(key);
            Links[link] = Buckets[bucket];
            Buckets[bucket] = link;
            _count++;

            return true;
        }

        /// <summary>
        /// Replaces the value of an existing entry when <paramref name="version"/> still matches it,
        /// then reports the new version through the same parameter.
        /// </summary>
        internal readonly bool Replace(in TKey key, in TValue value, ref ulong version)
        {
            var link = LinkOf(key);
            if (link == Absent || Versions[link] != version) return false;

            UnsafeUtility.WriteArrayElement(Values, link, value);
            Versions[link] = version += 1;
            return true;
        }

        /// <summary>Detaches an existing entry, refusing a version that no longer matches it.</summary>
        internal bool Detach(in TKey key, in ulong version)
        {
            var bucket = BucketOf(key);
            var previous = Absent;

            for (var link = Buckets[bucket]; (uint)link < (uint)Capacity; link = Links[link])
            {
                if (KeyOf(link).Equals(key) is false)
                {
                    previous = link;
                    continue;
                }

                if (Versions[link] != version) return false;

                if (previous == Absent) Buckets[bucket] = Links[link];
                else Links[previous] = Links[link];

                Links[link] = _firstFree;
                Versions[link] = 0UL;
                _firstFree = link;
                _count--;
                return true;
            }

            return false;
        }

        public void Clear() => Reset();

        public void TrimExcess() => Rehash(CeilPow2(Math.Max(_count, MinCapacity)));

        public void EnsureCapacity(int capacity)
        {
            CheckCapacity(capacity);

            var needed = Math.Max(capacity, _count);
            if (CeilPow2(needed) <= Capacity) return;

            Rehash(CeilPow2(needed));
        }

        /// <summary>Advances over the live entries, bucket by bucket.</summary>
        [MethodImpl(AggressiveInlining)]
        internal readonly bool Advance(ref int bucket, ref int pending, out int link)
        {
            if (pending != Absent)
            {
                link = pending;
                pending = Links[pending];
                return true;
            }

            for (; bucket < _bucketCount; bucket++)
            {
                var candidate = Buckets[bucket];
                if (candidate == Absent) continue;

                link = candidate;
                bucket++;
                pending = Links[candidate];
                return true;
            }

            link = Absent;
            pending = Absent;
            return false;
        }

        // -----------------------------------------------------------------------
        // Growth
        // -----------------------------------------------------------------------

        /// <summary>Takes a recycled slot or appends one, growing the table when it runs dry.</summary>
        private int Reserve()
        {
            if (_firstFree != Absent) return Recycle();
            if (_highWater < Capacity) return _highWater++;
            if (Capacity == MaxCapacity) return Absent;

            Rehash(CeilPow2(Capacity + Math.Max(MinCapacity, Capacity / 2)));
            return _firstFree != Absent ? Recycle() : _highWater++;
        }

        private int Recycle()
        {
            var recycled = _firstFree;
            _firstFree = Links[recycled];
            return recycled;
        }

        private void Reset()
        {
            UnsafeUtility.MemSet(Buckets, 0xff, (long)_bucketCount * sizeof(int));
            UnsafeUtility.MemSet(Links, 0xff, (long)Capacity * sizeof(int));
            UnsafeUtility.MemSet(Versions, 0, (long)Capacity * sizeof(ulong));

            _count = 0;
            _highWater = 0;
            _firstFree = Absent;
        }

        private void Rehash(int capacity)
        {
            CheckCapacity(capacity);

            var sizeOfValue = UnsafeUtility.SizeOf<TValue>();
            var bucketCount = CeilPow2(capacity * 2);

            var previous = _block;
            var previousCapacity = Capacity;
            var previousBucketCount = _bucketCount;
            var previousKeys = (TKey*)(previous + _keyOffset);
            var previousVersions = (ulong*)(previous + _versionOffset);
            var previousLinks = (int*)(previous + _linkOffset);
            var previousBuckets = (int*)(previous + _bucketOffset);

            _capacity = capacity;
            _bucketCount = bucketCount;

            _block = (byte*)AllocatorManager.Allocate(Allocator, BlockSize(capacity, bucketCount), CacheLineSize);
            Layout();
            Reset();

            for (var bucket = 0; bucket < previousBucketCount; bucket++)
            {
                for (var link = previousBuckets[bucket]; link != Absent; link = previousLinks[link])
                {
                    var slot = _firstFree != Absent ? Recycle() : _highWater++;

                    UnsafeUtility.WriteArrayElement(Keys, slot, previousKeys[link]);
                    UnsafeUtility.MemCpy(Values + (long)slot * sizeOfValue,
                        previous + (long)link * sizeOfValue, sizeOfValue);

                    // The version travels with the entry: a caller holding it keeps a valid one.
                    Versions[slot] = previousVersions[link];

                    var target = BucketOf(previousKeys[link]);
                    Links[slot] = Buckets[target];
                    Buckets[target] = slot;
                    _count++;
                }
            }

            AllocatorManager.Free(Allocator, previous, BlockSize(previousCapacity, previousBucketCount), CacheLineSize);
        }

        /// <summary>Places each region at its offset inside the current block.</summary>
        private void Layout()
        {
            var sizeOfKey = UnsafeUtility.SizeOf<TKey>();
            var sizeOfValue = UnsafeUtility.SizeOf<TValue>();

            _keyOffset = (long)sizeOfValue * Capacity;
            _versionOffset = _keyOffset + (long)sizeOfKey * Capacity;
            _linkOffset = _versionOffset + (long)sizeof(ulong) * Capacity;
            _bucketOffset = _linkOffset + (long)sizeof(int) * Capacity;
        }

        // -----------------------------------------------------------------------
        // Block regions
        // -----------------------------------------------------------------------

        private readonly byte* Values => _block;
        private readonly TKey* Keys => (TKey*)(_block + _keyOffset);
        private readonly ulong* Versions => (ulong*)(_block + _versionOffset);
        private readonly int* Links => (int*)(_block + _linkOffset);
        private readonly int* Buckets => (int*)(_block + _bucketOffset);

        private readonly int BucketOf(in TKey key) => (int)((uint)key.GetHashCode() & (_bucketCount - 1));

        private static int BlockSize(int capacity, int bucketCount)
        {
            var size = (long)UnsafeUtility.SizeOf<TValue>() * capacity
                     + (long)UnsafeUtility.SizeOf<TKey>() * capacity
                     + (long)sizeof(ulong) * capacity
                     + (long)sizeof(int) * capacity
                     + (long)sizeof(int) * bucketCount;

            return size > int.MaxValue
                ? throw new ArgumentOutOfRangeException(nameof(capacity), $"A block of {size} bytes does not fit the allocator.")
                : (int)size;
        }

        private static int CeilPow2(int value)
        {
            if (value <= 1) return MinCapacity;

            value--;
            value |= value >> 1;
            value |= value >> 2;
            value |= value >> 4;
            value |= value >> 8;
            value |= value >> 16;
            value++;

            return Math.Max(value, MinCapacity);
        }

        [Conditional("ENABLE_UNITY_COLLECTIONS_CHECKS"), Conditional("UNITY_DOTS_DEBUG")]
        private static void CheckCapacity(int capacity)
        {
            if (capacity > MaxCapacity)
                throw new ArgumentException($"Capacity {capacity} value too large. Maximum capacity is {MaxCapacity}.");
        }
    }
}
