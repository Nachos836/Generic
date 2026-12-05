#nullable enable

using System;
using System.Runtime.CompilerServices;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;

using static System.Runtime.CompilerServices.MethodImplOptions;

namespace NativeRefCollections.Runtime
{
    using CollectionsBridge;

    /// <summary>
    /// A native hash set that provides zero-copy <c>ref</c> access to items
    /// and <b>per-entry</b> <see cref="ulong"/> version tokens for optimistic concurrency.
    /// </summary>
    [NativeContainer]
    public unsafe struct NativeRefHashSet<T> : IDisposable
        where T : unmanaged, IEquatable<T>
    {
        private RefHashMapStorage<T, byte> _storage;

        public NativeRefHashSet(int initialCapacity, AllocatorManager.AllocatorHandle allocator)
        {
            _storage = default;
            _storage.Init(initialCapacity, allocator);
        }

        // -------------------------------------------------------------------
        // State
        // -------------------------------------------------------------------

        public readonly bool IsCreated => _storage.IsCreated;
        public readonly bool IsEmpty => _storage.IsEmpty;
        public readonly int Count => _storage.Count;
        public readonly int Capacity => _storage.Capacity;

        // -------------------------------------------------------------------
        // Mutations
        // -------------------------------------------------------------------

        [MethodImpl(AggressiveInlining)]
        public bool Add(T item)
        {
            var idx = _storage.TryAdd(item);
            if (idx != -1)
            {
                _storage.SetValueAtIndex(idx, 0);
                return true;
            }

            return false;
        }

        [MethodImpl(AggressiveInlining)]
        public bool TryAdd(T item) => _storage.TryAdd(item) != -1;

        [MethodImpl(AggressiveInlining)]
        public bool Remove(T item) => _storage.TryRemove(item);

        [MethodImpl(AggressiveInlining)]
        public readonly bool Contains(T item) => _storage.Contains(item);

        [MethodImpl(AggressiveInlining)]
        public void Clear() => _storage.Clear();

        [MethodImpl(AggressiveInlining)]
        public void TrimExcess() => _storage.TrimExcess();

        // -------------------------------------------------------------------
        // Disposal
        // -------------------------------------------------------------------

        public void Dispose() => _storage.Dispose();

        // -------------------------------------------------------------------
        // Per-entry version tokens
        // -------------------------------------------------------------------

        /// <summary>
        /// Gets the version token for <paramref name="item"/>.
        /// Returns 0 if the item is not found.
        /// </summary>
        [MethodImpl(AggressiveInlining)]
        public readonly ulong GetVersion(T item)
        {
            var idx = _storage.Find(item);
            return idx != -1 ? _storage.GetVersion(idx) : 0UL;
        }

        /// <summary>
        /// Checks if the item's version still matches the given token.
        /// </summary>
        [MethodImpl(AggressiveInlining)]
        public readonly bool IsVersionCurrent(T item, ulong expectedVersion)
        {
            var idx = _storage.Find(item);
            return idx != -1 && _storage.GetVersion(idx) == expectedVersion;
        }

        // -------------------------------------------------------------------
        // Enumeration
        // -------------------------------------------------------------------

        public Enumerator GetEnumerator()
        {
            fixed (RefHashMapStorage<T, byte>* storage = &_storage)
            {
                return new Enumerator
                {
                    EnumeratorHelper = new EnumeratorHelper(storage)
                };
            }
        }

        [MethodImpl(AggressiveInlining)]
        public ReadOnly AsReadOnly()
        {
            fixed (RefHashMapStorage<T, byte>* storage = &_storage)
            {
                return new ReadOnly(storage);
            }
        }

        // -------------------------------------------------------------------
        // Enumerator types
        // -------------------------------------------------------------------

        [NativeContainer]
        [NativeContainerIsReadOnly]
        public ref struct Enumerator
        {
            internal EnumeratorHelper EnumeratorHelper;

            [MethodImpl(AggressiveInlining)]
            public bool MoveNext() => EnumeratorHelper.MoveNext();

            [MethodImpl(AggressiveInlining)]
            public void Reset() => EnumeratorHelper.Reset();

            public readonly ref T Current
            {
                [MethodImpl(AggressiveInlining)] get => ref EnumeratorHelper.GetCurrent();
            }
        }

        internal struct EnumeratorHelper
        {
            [NativeDisableUnsafePtrRestriction]
            private readonly RefHashMapStorage<T, byte>* _data;

            private int _index;
            private int _bucketIndex;
            private int _nextIndex;

            public EnumeratorHelper(RefHashMapStorage<T, byte>* data)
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
            public readonly ref T GetCurrent()
                => ref _index != -1
                    ? ref UnsafeUtility.ArrayElementAsRef<T>(_data->Keys, _index)
                    : ref Unsafe.NullRef<T>();
        }

        [NativeContainer]
        [NativeContainerIsReadOnly]
        public readonly struct ReadOnly
        {
            [NativeDisableUnsafePtrRestriction]
            private readonly RefHashMapStorage<T, byte>* _data;

            internal ReadOnly(RefHashMapStorage<T, byte>* data)
            {
                _data = data;
            }

            public bool IsCreated => _data->IsCreated;
            public bool IsEmpty => _data->IsEmpty;
            public int Count => _data->Count;

            [MethodImpl(AggressiveInlining)]
            public bool Contains(in T item) => _data->Contains(item);

            [MethodImpl(AggressiveInlining)]
            public readonly ulong GetVersion(T item)
            {
                var idx = _data->Find(item);
                return idx != -1 ? _data->GetVersion(idx) : 0UL;
            }

            public ReadOnlyEnumerator GetEnumerator() => new(_data);
        }

        [NativeContainer]
        [NativeContainerIsReadOnly]
        public ref struct ReadOnlyEnumerator
        {
            private readonly RefHashMapStorage<T, byte>* _data;
            private int _index;
            private int _bucketIndex;
            private int _nextIndex;

            internal ReadOnlyEnumerator(RefHashMapStorage<T, byte>* data)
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
            /// The current item (zero-copy ref).
            /// </summary>
            public readonly ref readonly T Current
            {
                [MethodImpl(AggressiveInlining)] get => ref UnsafeUtility.ArrayElementAsRef<T>(_data->Keys, _index);
            }

            /// <summary>
            /// The per-entry version token for the current item.
            /// </summary>
            public readonly ulong CurrentVersion
            {
                [MethodImpl(AggressiveInlining)] get => _index != -1 ? _data->GetVersion(_index) : 0UL;
            }
        }
    }
}
