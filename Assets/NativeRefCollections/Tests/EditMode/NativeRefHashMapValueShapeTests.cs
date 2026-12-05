#nullable enable

using System.Runtime.InteropServices;
using NUnit.Framework;
using Unity.Collections;

// ReSharper disable once CheckNamespace
namespace NativeRefCollections.Tests
{
    /// <summary>The contract holds for values that are not trivially copyable.</summary>
    public sealed class NativeRefHashMapValueShapeTests
    {
        private NativeRefHashMap<int, Shape> _map;

        [SetUp]
        public void SetUp() => _map = new(4, Allocator.Domain);

        [TearDown]
        public void TearDown() => _map.Dispose();

        [Test]
        public void WideValue_RoundTrips()
        {
            var shape = new Shape { Id = 42, Weight = 3.14, Flag = true };
            Assert.That(_map.TryInsert(1, shape, out _), Is.True);

            Assert.That(_map.Read(1, out _).Id, Is.EqualTo(42));
            Assert.That(_map.Read(1, out _).Weight, Is.EqualTo(3.14));
            Assert.That(_map.Read(1, out _).Flag, Is.True);
        }

        [Test]
        public void WideValue_TokenGuardsTheWholeShape()
        {
            Assert.That(_map.TryInsert(1, new Shape { Id = 1, Weight = 1, Flag = false }, out var token), Is.True);
            var oldToken = token;
            Assert.That(_map.TrySet(1, new Shape { Id = 2, Weight = 2, Flag = true }, ref token), Is.True);

            Assert.That(_map.TrySet(1, new Shape { Id = 3, Weight = 3, Flag = false }, ref oldToken), Is.False);
            Assert.That(_map.Read(1, out token).Id, Is.EqualTo(2));
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Shape
        {
            public int Id;
            public double Weight;
            public bool Flag;
        }
    }
}
