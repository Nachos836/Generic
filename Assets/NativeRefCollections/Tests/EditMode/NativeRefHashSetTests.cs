#nullable enable

using NUnit.Framework;
using Unity.Collections;

// ReSharper disable once CheckNamespace
namespace NativeRefCollections.Tests
{
    /// <summary>The same contract, over the set.</summary>
    public sealed class NativeRefHashSetTests
    {
        private NativeRefHashSet<int> _set;

        [SetUp]
        public void SetUp() => _set = new(4, Allocator.Persistent);

        [TearDown]
        public void TearDown() => _set.Dispose();

        private ulong Insert(int item)
        {
            Assert.That(_set.TryInsert(item, out var token), Is.True);
            return token;
        }

        [Test]
        public void NewSet_IsCreatedAndEmpty()
        {
            Assert.That(_set.IsCreated, Is.True);
            Assert.That(_set.IsEmpty, Is.True);
            Assert.That(_set.Count, Is.EqualTo(0));
        }

        [Test]
        public void TryInsert_NewItem_Succeeds()
        {
            Assert.That(_set.TryInsert(1, out _), Is.True);
            Assert.That(_set.Contains(1), Is.True);
        }

        [Test]
        public void TryInsert_PresentItem_Fails()
        {
            Insert(1);

            Assert.That(_set.TryInsert(1, out _), Is.False);
            Assert.That(_set.Count, Is.EqualTo(1));
        }

        [Test]
        public void TryRead_AbsentItem_FailsAndHandsOutZero()
        {
            Assert.That(_set.TryRead(404, out var token), Is.False);
            Assert.That(token, Is.EqualTo(0UL));
        }

        [Test]
        public void TryRead_PresentItem_HandsOutItsToken()
        {
            var inserted = Insert(1);

            Assert.That(_set.TryRead(1, out var token), Is.True);
            Assert.That(token, Is.EqualTo(inserted));
        }

        [Test]
        public void TryRemove_WithTheGuardingToken_Succeeds()
        {
            var token = Insert(1);

            Assert.That(_set.TryRemove(1, token), Is.True);
            Assert.That(_set.Count, Is.EqualTo(0));
        }

        [Test]
        public void TryRemove_WithAZeroVersion_IsRefused()
        {
            Insert(1);

            // A zero version is what an absent item reports, so it must never detach a present one.
            Assert.That(_set.TryRemove(1, 0UL), Is.False);
            Assert.That(_set.Contains(1), Is.True);
        }

        [Test]
        public void AVersionNumbersOneItem_ItRepeatsOverTheItemsLives()
        {
            var first = Insert(1);
            Assert.That(_set.TryRemove(1, first), Is.True);

            Assert.That(_set.TryInsert(1, out var again), Is.True);
            Assert.That(again, Is.EqualTo(1UL));
        }

        [Test]
        public void Clear_DropsEveryItem()
        {
            Insert(1);
            Insert(2);

            _set.Clear();

            Assert.That(_set.Count, Is.EqualTo(0));
        }

        [Test]
        public void Enumerator_VisitsEveryItemOnce()
        {
            for (var i = 0; i < 20; i++) Insert(i);

            var seen = 0;
            foreach (var entry in _set)
            {
                _ = ref _set.Read(entry.Item, out var version);
                Assert.That(entry.Version, Is.EqualTo(version));
                seen++;
            }

            Assert.That(seen, Is.EqualTo(20));
        }

        [Test]
        public void ReadOnlyEnumerator_VisitsEveryItemWithItsVersion()
        {
            Insert(1);
            Insert(2);

            var seen = 0;
            foreach (var entry in _set.AsReadOnly())
            {
                _ = ref _set.Read(entry.Item, out var version);
                Assert.That(entry.Version, Is.EqualTo(version));
                seen++;
            }

            Assert.That(seen, Is.EqualTo(2));
        }

        [Test]
        public void ReadOnly_View_AnswersContains()
        {
            Insert(1);

            var readOnly = _set.AsReadOnly();

            Assert.That(readOnly.Contains(1), Is.True);
            Assert.That(readOnly.Contains(404), Is.False);
            Assert.That(readOnly.Count, Is.EqualTo(1));
        }
    }
}
