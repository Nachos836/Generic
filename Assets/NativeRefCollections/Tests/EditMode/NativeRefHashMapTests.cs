#nullable enable

using System.Collections.Generic;
using NUnit.Framework;
using Unity.Collections;

// ReSharper disable once CheckNamespace
namespace NativeRefCollections.Tests
{
    /// <summary>
    /// The contract of <see cref="NativeRefHashMap{TKey, TValue}"/>: a read hands a token out,
    /// every write demands one back, and a stale token is refused rather than applied.
    /// </summary>
    public sealed class NativeRefHashMapTests
    {
        private NativeRefHashMap<FixedString32Bytes, int> _map;

        [SetUp]
        public void SetUp() => _map = new(4, Allocator.Domain);

        [TearDown]
        public void TearDown() => _map.Dispose();

        [Test]
        public void NewMap_IsCreatedAndEmpty()
        {
            Assert.That(_map.IsCreated, Is.True);
            Assert.That(_map.IsEmpty, Is.True);
            Assert.That(_map.Count, Is.EqualTo(0));
        }

        [Test]
        public void DefaultMap_IsNotCreated()
        {
            NativeRefHashMap<int, int> map = default;

            Assert.That(map.IsCreated, Is.False);
            Assert.That(map.IsEmpty, Is.True);
            Assert.That(map.Count, Is.EqualTo(0));
        }

        [Test]
        public void TryInsert_NewKey_SucceedsAndCounts()
        {
            Assert.That(_map.TryInsert("new", 100, out _), Is.True);

            Assert.That(_map.Count, Is.EqualTo(1));
            Assert.That(_map.ContainsKey("new"), Is.True);
        }

        [Test]
        public void TryInsert_TakenKey_FailsAndKeepsTheFirstValue()
        {
            Assert.That(_map.TryInsert("taken", 100, out _), Is.True);

            Assert.That(_map.TryInsert("taken", 200, out _), Is.False);
            Assert.That(_map.Read("taken", out _), Is.EqualTo(100));
            Assert.That(_map.Count, Is.EqualTo(1));
        }

        [Test]
        public void InsertedKey_HandsOutANonZeroToken()
        {
            Assert.That(_map.TryInsert("new", 100, out var token), Is.True);
            Assert.That(token, Is.Not.EqualTo(0UL));
        }

        [Test]
        public void TokenOf_AbsentKey_IsZero()
        {
            _ = ref _map.Read("absent", out var token);

            Assert.That(token, Is.EqualTo(0UL));
        }

        [Test]
        public void Read_WithItsOwnToken_YieldsTheValue()
        {
            Assert.That(_map.TryInsert("new", 42, out _), Is.True);
            Assert.That(_map.Read("new", out _), Is.EqualTo(42));
        }

        [Test]
        public void IsCurrent_AfterTheEntryWasRewritten_ReportsTheOldTokenStale()
        {
            Assert.That(_map.TryInsert("new", 42, out var token), Is.True);
            var oldToken = token;

            Assert.That(_map.TrySet("new", 43, ref token), Is.True);
            Assert.That(_map.TrySet("new", 44, ref oldToken), Is.False);
        }

        [Test]
        public void TrySet_AbsentKey_Fails()
        {
            var token = default(ulong);
            Assert.That(_map.TrySet("absent", 1, ref token), Is.False);
        }

        [Test]
        public void TryRemove_WithTheGuardingToken_Succeeds()
        {
            Assert.That(_map.TryInsert("key", 100, out var token), Is.True);
            Assert.That(_map.Count, Is.EqualTo(1));

            Assert.That(_map.TryRemove("key", in token), Is.True);
            Assert.That(_map.Count, Is.EqualTo(0));
            Assert.That(_map.ContainsKey("key"), Is.False);
        }

        [Test]
        public void TryRemove_AfterSomeoneElseRewrote_IsRefused()
        {
            Assert.That(_map.TryInsert("key", 100, out var token), Is.True);
            var oldToken = token;
            Assert.That(_map.TrySet("key", 200, ref token), Is.True);

            Assert.That(_map.TryRemove("key", in oldToken), Is.False);
            Assert.That(_map.TryRemove("key", in token), Is.True);
        }

        [Test]
        public void TryRemove_AbsentKey_Fails()
        {
            Assert.That(_map.TryRemove("absent", 1), Is.False);
        }

        [Test]
        public void Tokens_ArePerEntry_RewritingOneLeavesTheOthersAlone()
        {
            Assert.That(_map.TryInsert("first", 100, out var first), Is.True);
            Assert.That(_map.TryInsert("second", 100, out var second), Is.True);
            Assert.That(_map.TryInsert("third", 100, out var third), Is.True);

            Assert.That(_map.TrySet("second", 222, ref second), Is.True);
            Assert.That(_map.TrySet("first", 111, ref first), Is.True);
            Assert.That(_map.TrySet("third", 333, ref third), Is.True);
        }

        [Test]
        public void TrySet_DifferentKeys_EachRefusesOnlyItsOwnStaleToken()
        {
            Assert.That(_map.TryInsert("first", 100, out var first), Is.True);
            var oldFirst = first;
            Assert.That(_map.TryInsert("second", 200, out var second), Is.True);

            Assert.That(_map.TrySet("first", 111, ref first), Is.True);
            Assert.That(_map.TrySet("first", 112, ref oldFirst), Is.False);
            Assert.That(_map.TrySet("second", 222, ref second), Is.True);
        }

        [Test]
        public void Token_AdvancesOnEverySuccessfulWrite()
        {
            Assert.That(_map.TryInsert("first", default, out var token), Is.True);

            for (var i = 0; i < 3; i++)
            {
                Assert.That(_map.TrySet("first", i, ref token), Is.True);
            }

            Assert.That(token, Is.EqualTo(4UL));
        }

        [Test]
        public void AVersionNumbersOneEntry_ItRepeatsAcrossEntriesAndOverTheirLives()
        {
            Assert.That(_map.TryInsert("first", default, out var first), Is.True);
            Assert.That(_map.TryInsert("second", default, out var second), Is.True);
            Assert.That(second, Is.EqualTo(first));

            Assert.That(_map.TryRemove("first", in first), Is.True);
            Assert.That(_map.TryInsert("first", 200, out var again), Is.True);
            Assert.That(again, Is.EqualTo(1UL));
        }

        [Test]
        public void AfterClear_EveryEntryStartsOver()
        {
            Assert.That(_map.TryInsert("first", default, out _), Is.True);
            _map.Clear();

            Assert.That(_map.TryInsert("first", 200, out var reinserted), Is.True);
            Assert.That(reinserted, Is.EqualTo(1UL));
        }

        [Test]
        public void Token_SurvivesARehashUnchanged()
        {
            Assert.That(_map.TryInsert("1", default, out var token), Is.True);

            for (var i = 2; i <= 512; i++)
            {
                Assert.That(_map.TryInsert($"{i}", default, out _), Is.True);
            }

            Assert.That(_map.TrySet("1", 111, ref token), Is.True);
        }

        [Test]
        public void IsCurrent_AfterAWriteReportsTheNewToken()
        {
            Assert.That(_map.TryInsert("1", default, out var token), Is.True);
            var oldToken = token;
            Assert.That(_map.TrySet("1", 200, ref token), Is.True);

            Assert.Greater(token, oldToken);
        }

        [Test]
        public void Insert_PastTheInitialCapacity_GrowsAndKeepsEveryEntry()
        {
            const int count = 4096;
            Dictionary<string, ulong> entries = new();

            for (var i = 0; i < count; i++)
            {
                Assert.That(_map.TryInsert($"{i}", i * 10, out var token), Is.True);
                entries.Add($"{i}", token);
            }

            Assert.That(_map.Count, Is.EqualTo(count));
            Assert.That(entries.Count, Is.EqualTo(count));

            var index = 0;
            foreach (var entry in entries)
            {
                Assert.That(_map.Read(entry.Key, out var token), Is.EqualTo(index * 10));
                Assert.That(entry.Value, Is.EqualTo(token));
                ++index;
            }
        }

        [Test]
        public void Capacity_RaisedBeyondTheCurrentOne_GrowsTheMap()
        {
            _map.Capacity = 512;

            Assert.That(_map.Capacity, Is.GreaterThanOrEqualTo(512));
        }

        [Test]
        public void TrimExcess_AfterRemovingMost_KeepsTheSurvivors()
        {
            Dictionary<string, ulong> entries = new();
            for (var i = 0; i < 100; i++)
            {
                Assert.That(_map.TryInsert($"{i}", i, out var token), Is.True);
                entries.Add($"{i}", token);
            }

            for (var i = 0; i < 90; i++)
            {
                var token = entries[$"{i}"];
                Assert.That(_map.TryRemove($"{i}", in token), Is.True);
            }

            _map.TrimExcess();

            Assert.That(_map.Count, Is.EqualTo(10));

            for (var i = 90; i < 100; i++)
            {
                Assert.That(_map.Read($"{i}", out var token), Is.EqualTo(i));
                Assert.That(token, Is.EqualTo(entries[$"{i}"]));
            }
        }

        [Test]
        public void Clear_DropsEveryEntry()
        {
            Assert.That(_map.TryInsert("1", default, out _), Is.True);
            Assert.That(_map.TryInsert("2", default, out _), Is.True);

            _map.Clear();

            Assert.That(_map.Count, Is.EqualTo(0));
            Assert.That(_map.IsEmpty, Is.True);
        }

        [Test]
        public void Enumerator_VisitsEveryEntryOnce()
        {
            for (var i = 0; i < 20; i++)
            {
                Assert.That(_map.TryInsert($"{i}", i, out _), Is.True);
            }

            var seen = 0;
            foreach (var entry in _map)
            {
                Assert.That(entry.Value.ToString(), Is.EqualTo(entry.Key));
                seen++;
            }

            Assert.That(seen, Is.EqualTo(20));
        }

        [Test]
        public void ReadOnlyEnumerator_VisitsEveryEntryWithItsVersion()
        {
            Assert.That(_map.TryInsert("1", default, out _), Is.True);
            Assert.That(_map.TryInsert("2", default, out _), Is.True);

            var seen = 0;
            foreach (var entry in _map.AsReadOnly())
            {
                Assert.That(entry.Version, Is.EqualTo(1));
                seen++;
            }

            Assert.That(seen, Is.EqualTo(2));
        }
    }
}
