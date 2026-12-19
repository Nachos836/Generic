using System;
using System.Collections.Immutable;
using System.Linq;

namespace Shared.Generator;

internal readonly struct EquatableArray<T> : IEquatable<EquatableArray<T>> where T : IEquatable<T>
{
    public required ImmutableArray<T> Values
    {
        get;
        init => field = value.IsDefault ? [] : value;
    }

    public bool Equals(EquatableArray<T> other) => Values.AsSpan().SequenceEqual(other.Values.AsSpan());

    public override bool Equals(object? obj) => obj is EquatableArray<T> other && Equals(other);

    public override int GetHashCode()
    {
        unchecked
        {
            return Enumerable.Aggregate(Values, 19, (index, current) => index * 31 + current.GetHashCode());
        }
    }

    public static implicit operator EquatableArray<T>(ImmutableArray<T> income) => new() { Values = income };
}
