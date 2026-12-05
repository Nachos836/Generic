#nullable enable

using NUnit.Framework;
using Unity.Collections;

// ReSharper disable once CheckNamespace
namespace NativeRefCollections.Tests
{
    /// <summary>
    /// The race the tokens exist for: two readers take the same token, and only the first write lands.
    /// </summary>
    public sealed class NativeRefHashMapRaceTests
    {
        [Test]
        public void TwoReadersOfOneEntry_OnlyTheFirstWriteLands()
        {
            using var map = new NativeRefHashMap<int, int>(16, Allocator.Persistent);
            Assert.That(map.TryInsert(1, 100, out var token), Is.True);
            var oldToken = token;

            Assert.That(map.TrySet(1, 101, ref token), Is.True);
            Assert.That(map.TrySet(1, 102, ref oldToken), Is.False);
            Assert.That(map.Read(1, out token), Is.EqualTo(101));
        }

        [Test]
        public void TwoReadersOfDifferentEntries_BothWritesLand()
        {
            using var map = new NativeRefHashMap<int, int>(16, Allocator.Persistent);
            Assert.That(map.TryInsert(1, 100, out var first), Is.True);
            Assert.That(map.TryInsert(2, 200, out var second), Is.True);

            Assert.That(map.TrySet(1, 111, ref first), Is.True);
            Assert.That(map.TrySet(2, 222, ref second), Is.True);
        }

        [Test]
        public void ReadModifyWrite_RetryLoop_ConvergesOnTheLastWriter()
        {
            using var map = new NativeRefHashMap<int, int>(16, Allocator.Persistent);
            Assert.That(map.TryInsert(1, 0, out var token), Is.True);

            for (var round = 1; round <= 50; round++)
            {
                var next = map.Read(1, out token) + 1;
                if (map.TrySet(1, next, ref token))
                {
                    Assert.That(map.Read(1, out token), Is.EqualTo(round));
                }
            }

            Assert.That(map.Read(1, out token), Is.EqualTo(50));
        }
    }
}
