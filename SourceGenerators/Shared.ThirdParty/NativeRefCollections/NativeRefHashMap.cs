using System;
using Unity.Collections;

namespace NativeRefCollections;

/// <remarks>Public, unlike the other stubs: the generated public API returns its <see cref="ReadOnly"/>.</remarks>
public struct NativeRefHashMap<TKey, TValue> : IDisposable
    where TKey : unmanaged, IEquatable<TKey>
    where TValue : unmanaged
{
    internal NativeRefHashMap(int initialCapacity, Allocator allocator) { }

    public readonly ref readonly TValue Read(in TKey key, out ulong version) => throw new NotImplementedException();
    public readonly bool TrySet(in TKey key, in TValue value, ref ulong version) => throw new NotImplementedException();
    public readonly bool TryInsert(in TKey key, in TValue value, out ulong version) => throw new NotImplementedException();
    public readonly bool TryRemove(in TKey key, in ulong version) => throw new NotImplementedException();
    public readonly ReadOnly AsReadOnly() => default;
    public void Dispose() { }

    public readonly struct ReadOnly;
}
