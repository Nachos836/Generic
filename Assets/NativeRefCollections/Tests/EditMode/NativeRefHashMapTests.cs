#nullable enable

using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using NUnit.Framework;
using NativeRefCollections.Runtime;
using Unity.Collections;

namespace NativeRefCollections.Tests
{
    /// <summary>
    /// Tests for the self-contained RefHashMapStorage via NativeRefHashMap public API.
    /// </summary>
    public sealed class NativeRefHashMapTests
    {
        private NativeRefHashMap<int, int> _map;

        [SetUp]
        public void SetUp()
        {
            _map = new NativeRefHashMap<int, int>(initialCapacity: 4, allocator: Allocator.Persistent);
        }

        [TearDown]
        public void TearDown()
        {
            _map.Dispose();
        }

        // -------------------------------------------------------------------
        // Basic operations
        // -------------------------------------------------------------------

        [Test]
        public void NewMap_IsCreated_AndIsEmpty()
        {
            Assert.That(_map.IsCreated, Is.True);
            Assert.That(_map.IsEmpty, Is.True);
            Assert.That(_map.Count, Is.EqualTo(0));
        }

        [Test]
        public void TryAdd_NewKey_ReturnsTrue_AndIncreasesCount()
        {
            var result = _map.TryAdd(1, 100);

            Assert.That(result, Is.True);
            Assert.That(_map.Count, Is.EqualTo(1));
            Assert.That(_map.ContainsKey(1), Is.True);
        }

        [Test]
        public void TryAdd_DuplicateKey_ReturnsFalse()
        {
            _map.TryAdd(1, 100);
            var result = _map.TryAdd(1, 200);

            Assert.That(result, Is.False);
            Assert.That(_map.Count, Is.EqualTo(1));
            Assert.That(_map[1], Is.EqualTo(100)); // Original value preserved
        }

        [Test]
        public void Add_NewKey_AddsSuccessfully()
        {
            _map.Add(1, 100);

            Assert.That(_map.Count, Is.EqualTo(1));
            Assert.That(_map[1], Is.EqualTo(100));
        }

        [Test]
        public void Add_ExistingKey_OverwritesValue()
        {
            _map.Add(1, 100);
            _map.Add(1, 200);

            Assert.That(_map.Count, Is.EqualTo(1));
            Assert.That(_map[1], Is.EqualTo(200));
        }

        [Test]
        public void Remove_ExistingKey_ReturnsTrue()
        {
            _map.Add(1, 100);
            var result = _map.Remove(1);

            Assert.That(result, Is.True);
            Assert.That(_map.Count, Is.EqualTo(0));
            Assert.That(_map.ContainsKey(1), Is.False);
        }

        [Test]
        public void Remove_NonExistingKey_ReturnsFalse()
        {
            var result = _map.Remove(999);

            Assert.That(result, Is.False);
        }

        [Test]
        public void Clear_RemovesAllEntries()
        {
            _map.Add(1, 100);
            _map.Add(2, 200);
            _map.Add(3, 300);

            _map.Clear();

            Assert.That(_map.Count, Is.EqualTo(0));
            Assert.That(_map.IsEmpty, Is.True);
        }

        [Test]
        public void TryGetValue_ExistingKey_ReturnsTrue_AndOutValue()
        {
            _map.Add(42, 100);

            var found = _map.TryGetValue(42, out var value);

            Assert.That(found, Is.True);
            Assert.That(value, Is.EqualTo(100));
        }

        [Test]
        public void TryGetValue_NonExistingKey_ReturnsFalse()
        {
            var found = _map.TryGetValue(999, out var value);

            Assert.That(found, Is.False);
            Assert.That(value, Is.EqualTo(default(int)));
        }

        [Test]
        public void SetValue_ExistingKey_UpdatesValue()
        {
            _map.Add(1, 100);
            _map.SetValue(1, 200);

            Assert.That(_map[1], Is.EqualTo(200));
        }

        [Test]
        public void SetValue_NonExistingKey_AddsNewEntry()
        {
            _map.SetValue(1, 100);

            Assert.That(_map.Count, Is.EqualTo(1));
            Assert.That(_map[1], Is.EqualTo(100));
        }

        // -------------------------------------------------------------------
        // Ref access (zero-copy)
        // -------------------------------------------------------------------

        [Test]
        public void Indexer_ReturnsRef_ModifiableInPlace()
        {
            _map.Add(1, 100);

            // Modify through ref
            ref var value = ref _map[1];
            value = 999;

            Assert.That(_map[1], Is.EqualTo(999));
        }

        [Test]
        public void TryGetRefValue_ExistingKey_ReturnsNonNullRef()
        {
            _map.Add(1, 100);

            ref var value = ref _map.TryGetRefValue(1);

            Assert.That(Unsafe.IsNullRef(ref value), Is.False);
            Assert.That(value, Is.EqualTo(100));
        }

        [Test]
        public void TryGetRefValue_NonExistingKey_ReturnsNullRef()
        {
            ref var value = ref _map.TryGetRefValue(999);

            Assert.That(Unsafe.IsNullRef(ref value), Is.True);
        }

        // -------------------------------------------------------------------
        // Per-entry version tokens (optimistic concurrency)
        // -------------------------------------------------------------------

        [Test]
        public void TryRead_NewEntry_ReturnsVersionOne()
        {
            _map.Add(1, 100);

            var found = _map.TryRead(1, out var value, out var version);

            Assert.That(found, Is.True);
            Assert.That(value, Is.EqualTo(100));
            Assert.That(version, Is.EqualTo(1UL));
        }

        [Test]
        public void TryRead_NonExistingKey_ReturnsFalse()
        {
            var found = _map.TryRead(999, out var value, out var version);

            Assert.That(found, Is.False);
            Assert.That(value, Is.EqualTo(default(int)));
            Assert.That(version, Is.EqualTo(0UL));
        }

        [Test]
        public void TryWrite_MatchingVersion_Succeeds_AndBumpsVersion()
        {
            _map.Add(1, 100);
            _map.TryRead(1, out _, out var version);

            var result = _map.TryWrite(1, version, 200);

            Assert.That(result, Is.True);
            Assert.That(_map[1], Is.EqualTo(200));
            Assert.That(_map.GetVersion(1), Is.EqualTo(version + 1));
        }

        [Test]
        public void TryWrite_StaleVersion_Fails_AndDoesNotModify()
        {
            _map.Add(1, 100);
            _map.TryRead(1, out _, out var version);

            // Someone else writes first (bumps version)
            _map.TryWrite(1, version, 150); // This succeeds, version becomes 2

            // Now our write with the old version should fail
            var result = _map.TryWrite(1, version, 999);

            Assert.That(result, Is.False);
            Assert.That(_map[1], Is.EqualTo(150)); // Unchanged by the stale write
        }

        [Test]
        public void TryWrite_NonExistingKey_Fails()
        {
            var result = _map.TryWrite(999, 1, 100);

            Assert.That(result, Is.False);
        }

        [Test]
        public void PerEntryVersion_IndependentEntries_DoNotInterfere()
        {
            _map.Add(1, 100);
            _map.Add(2, 200);
            _map.Add(3, 300);

            _map.TryRead(1, out _, out var v1);
            _map.TryRead(2, out _, out var v2);
            _map.TryRead(3, out _, out var v3);

            // Write to entry 2 only
            var result = _map.TryWrite(2, v2, 999);

            Assert.That(result, Is.True);
            // Entries 1 and 3 should still have their original versions
            Assert.That(_map.GetVersion(1), Is.EqualTo(v1));
            Assert.That(_map.GetVersion(3), Is.EqualTo(v3));
            // Entry 2 should have bumped
            Assert.That(_map.GetVersion(2), Is.EqualTo(v2 + 1));
        }

        [Test]
        public void PerEntryVersion_WritingToDifferentKeys_AllSucceed()
        {
            _map.Add(1, 100);
            _map.Add(2, 200);

            _map.TryRead(1, out _, out var v1);
            _map.TryRead(2, out _, out var v2);

            // Both writes should succeed since they target different keys
            var r1 = _map.TryWrite(1, v1, 111);
            var r2 = _map.TryWrite(2, v2, 222);

            Assert.That(r1, Is.True);
            Assert.That(r2, Is.True);
            Assert.That(_map[1], Is.EqualTo(111));
            Assert.That(_map[2], Is.EqualTo(222));
        }

        [Test]
        public void TryAddWithVersion_NewKey_ReturnsVersionOne()
        {
            var version = _map.TryAddWithVersion(1, 100);

            Assert.That(version, Is.EqualTo(1UL));
            Assert.That(_map[1], Is.EqualTo(100));
            Assert.That(_map.GetVersion(1), Is.EqualTo(1UL));
        }

        [Test]
        public void TryAddWithVersion_DuplicateKey_ReturnsZero()
        {
            _map.Add(1, 100);

            var version = _map.TryAddWithVersion(1, 200);

            Assert.That(version, Is.EqualTo(0UL));
        }

        [Test]
        public void GetVersion_NonExistingKey_ReturnsZero()
        {
            Assert.That(_map.GetVersion(999), Is.EqualTo(0UL));
        }

        [Test]
        public void Version_IncrementsOnMultipleWrites()
        {
            _map.Add(1, 0);

            for (int i = 1; i <= 10; i++)
            {
                _map.TryRead(1, out _, out var version);
                _map.TryWrite(1, version, i);
            }

            Assert.That(_map.GetVersion(1), Is.EqualTo(11UL)); // 1 initial + 10 writes
        }

        [Test]
        public void Remove_ThenReAdd_ResetsVersion()
        {
            _map.Add(1, 100);
            _map.TryRead(1, out _, out var v1);
            _map.Remove(1);

            // Re-add the same key
            var newVersion = _map.TryAddWithVersion(1, 200);

            // New entry should start at version 1 (old version is gone)
            Assert.That(newVersion, Is.EqualTo(1UL));
            Assert.That(_map.GetVersion(1), Is.EqualTo(1UL));
        }

        // -------------------------------------------------------------------
        // Resize and capacity
        // -------------------------------------------------------------------

        [Test]
        public void Add_ManyEntries_TriggersResize_StillWorks()
        {
            const int count = 1000;
            for (int i = 0; i < count; i++)
            {
                _map.Add(i, i * 10);
            }

            Assert.That(_map.Count, Is.EqualTo(count));
            Assert.That(_map.Capacity, Is.GreaterThanOrEqualTo(count));

            // Verify all entries
            for (int i = 0; i < count; i++)
            {
                Assert.That(_map[i], Is.EqualTo(i * 10));
            }
        }

        [Test]
        public void Resize_PreservesVersionTokens()
        {
            _map.Add(1, 100);
            _map.TryRead(1, out _, out var versionBefore);

            // Force a resize by adding many entries
            for (int i = 2; i <= 100; i++)
            {
                _map.Add(i, i * 10);
            }

            // The version token for key 1 should be preserved after resize
            Assert.That(_map.GetVersion(1), Is.EqualTo(versionBefore));
        }

        [Test]
        public void Capacity_Setter_ResizesMap()
        {
            _map.Capacity = 128;

            Assert.That(_map.Capacity, Is.GreaterThanOrEqualTo(128));
        }

        [Test]
        public void TrimExcess_ReducesCapacity()
        {
            // Add many entries to trigger growth
            for (int i = 0; i < 100; i++)
            {
                _map.Add(i, i);
            }

            var capBefore = _map.Capacity;

            // Remove most entries
            for (int i = 0; i < 90; i++)
            {
                _map.Remove(i);
            }

            _map.TrimExcess();

            Assert.That(_map.Capacity, Is.LessThan(capBefore));
            Assert.That(_map.Count, Is.EqualTo(10));
        }

        // -------------------------------------------------------------------
        // Enumeration
        // -------------------------------------------------------------------

        [Test]
        public void Enumerator_IteratesAllEntries()
        {
            _map.Add(1, 100);
            _map.Add(2, 200);
            _map.Add(3, 300);

            int sum = 0;
            foreach (var entry in _map.AsReadOnly())
            {
                sum += entry.Value;
            }

            Assert.That(sum, Is.EqualTo(600));
        }

        [Test]
        public void ReadOnlyEnumerator_ExposesVersionPerEntry()
        {
            _map.Add(1, 100);
            _map.Add(2, 200);

            _map.TryWrite(1, 1, 111); // Bump version for key 1 to 2

            var readOnly = _map.AsReadOnly();
            foreach (var entry in readOnly)
            {
                if (entry.Key == 1)
                    Assert.That(entry.Version, Is.EqualTo(2UL));
                else if (entry.Key == 2)
                    Assert.That(entry.Version, Is.EqualTo(1UL));
            }
        }

        [Test]
        public void ReadOnly_ProvidesRefAccess()
        {
            _map.Add(1, 100);
            _map.Add(2, 200);

            var readOnly = _map.AsReadOnly();

            Assert.That(readOnly[1], Is.EqualTo(100));
            Assert.That(readOnly[2], Is.EqualTo(200));
            Assert.That(readOnly.ContainsKey(1), Is.True);
            Assert.That(readOnly.ContainsKey(999), Is.False);
        }

        [Test]
        public void ReadOnly_TryRead_ExposesVersion()
        {
            _map.Add(1, 100);

            var readOnly = _map.AsReadOnly();
            var found = readOnly.TryRead(1, out var value, out var version);

            Assert.That(found, Is.True);
            Assert.That(value, Is.EqualTo(100));
            Assert.That(version, Is.EqualTo(1UL));
        }

        // -------------------------------------------------------------------
        // Edge cases
        // -------------------------------------------------------------------

        [Test]
        public void DefaultStruct_IsNotCreated()
        {
            NativeRefHashMap<int, int> defaultMap = default;

            Assert.That(defaultMap.IsCreated, Is.False);
            Assert.That(defaultMap.IsEmpty, Is.True);
            Assert.That(defaultMap.Count, Is.EqualTo(0));
        }

        [Test]
        public void NegativeKey_Works()
        {
            _map.Add(-1, -100);
            _map.Add(-2, -200);

            Assert.That(_map[-1], Is.EqualTo(-100));
            Assert.That(_map[-2], Is.EqualTo(-200));
        }

        [Test]
        public void ZeroKey_Works()
        {
            _map.Add(0, 0);

            Assert.That(_map.ContainsKey(0), Is.True);
            Assert.That(_map[0], Is.EqualTo(0));
        }

        [Test]
        public void LargeCapacity_DoesNotThrow()
        {
            using var map = new NativeRefHashMap<int, int>(1024, Allocator.Persistent);
            map.Add(1, 100);

            Assert.That(map.IsCreated, Is.True);
        }
    }

    /// <summary>
    /// Tests for NativeRefHashSet.
    /// </summary>
    public sealed class NativeRefHashSetTests
    {
        private NativeRefHashSet<int> _set;

        [SetUp]
        public void SetUp()
        {
            _set = new NativeRefHashSet<int>(initialCapacity: 4, allocator: Allocator.Persistent);
        }

        [TearDown]
        public void TearDown()
        {
            _set.Dispose();
        }

        [Test]
        public void NewSet_IsCreated_AndIsEmpty()
        {
            Assert.That(_set.IsCreated, Is.True);
            Assert.That(_set.IsEmpty, Is.True);
            Assert.That(_set.Count, Is.EqualTo(0));
        }

        [Test]
        public void Add_NewItem_ReturnsTrue()
        {
            var result = _set.Add(1);

            Assert.That(result, Is.True);
            Assert.That(_set.Count, Is.EqualTo(1));
            Assert.That(_set.Contains(1), Is.True);
        }

        [Test]
        public void Add_DuplicateItem_ReturnsFalse()
        {
            _set.Add(1);
            var result = _set.Add(1);

            Assert.That(result, Is.False);
            Assert.That(_set.Count, Is.EqualTo(1));
        }

        [Test]
        public void TryAdd_NewItem_ReturnsTrue()
        {
            var result = _set.TryAdd(1);

            Assert.That(result, Is.True);
        }

        [Test]
        public void TryAdd_DuplicateItem_ReturnsFalse()
        {
            _set.TryAdd(1);
            var result = _set.TryAdd(1);

            Assert.That(result, Is.False);
        }

        [Test]
        public void Remove_ExistingItem_ReturnsTrue()
        {
            _set.Add(1);
            var result = _set.Remove(1);

            Assert.That(result, Is.True);
            Assert.That(_set.Count, Is.EqualTo(0));
        }

        [Test]
        public void Remove_NonExistingItem_ReturnsFalse()
        {
            var result = _set.Remove(999);

            Assert.That(result, Is.False);
        }

        [Test]
        public void Clear_RemovesAllItems()
        {
            _set.Add(1);
            _set.Add(2);
            _set.Add(3);

            _set.Clear();

            Assert.That(_set.Count, Is.EqualTo(0));
        }

        [Test]
        public void GetVersion_NewItem_ReturnsOne()
        {
            _set.Add(1);

            Assert.That(_set.GetVersion(1), Is.EqualTo(1UL));
        }

        [Test]
        public void GetVersion_NonExistingItem_ReturnsZero()
        {
            Assert.That(_set.GetVersion(999), Is.EqualTo(0UL));
        }

        [Test]
        public void IsVersionCurrent_MatchingToken_ReturnsTrue()
        {
            _set.Add(1);
            var version = _set.GetVersion(1);

            Assert.That(_set.IsVersionCurrent(1, version), Is.True);
        }

        [Test]
        public void IsVersionCurrent_WrongToken_ReturnsFalse()
        {
            _set.Add(1);

            Assert.That(_set.IsVersionCurrent(1, 999), Is.False);
        }

        [Test]
        public void Enumerator_IteratesAllItems()
        {
            _set.Add(1);
            _set.Add(2);
            _set.Add(3);

            int sum = 0;
            foreach (ref readonly var item in _set.AsReadOnly())
            {
                sum += item;
            }

            Assert.That(sum, Is.EqualTo(6));
        }

        [Test]
        public void ReadOnly_Contains_Works()
        {
            _set.Add(1);
            _set.Add(2);

            var readOnly = _set.AsReadOnly();

            Assert.That(readOnly.Contains(1), Is.True);
            Assert.That(readOnly.Contains(2), Is.True);
            Assert.That(readOnly.Contains(999), Is.False);
        }

        [Test]
        public void ReadOnlyEnumerator_ExposesVersionPerItem()
        {
            _set.Add(1);
            _set.Add(2);

            var readOnly = _set.AsReadOnly();
            var enumerator = readOnly.GetEnumerator();
            while (enumerator.MoveNext())
            {
                // Each newly added item should have version 1
                Assert.That(enumerator.CurrentVersion, Is.EqualTo(1UL));
            }
        }
    }

    /// <summary>
    /// Tests for complex value types in the hash map.
    /// </summary>
    public sealed class NativeRefHashMapComplexValueTypeTests
    {
        private NativeRefHashMap<int, ComplexStruct> _map;

        [SetUp]
        public void SetUp()
        {
            _map = new NativeRefHashMap<int, ComplexStruct>(initialCapacity: 4, allocator: Allocator.Persistent);
        }

        [TearDown]
        public void TearDown()
        {
            _map.Dispose();
        }

        [Test]
        public void ComplexValueType_AddAndRetrieve()
        {
            var value = new ComplexStruct { Id = 42, Data = 3.14, Flag = true };
            _map.Add(1, value);

            var retrieved = _map[1];

            Assert.That(retrieved.Id, Is.EqualTo(42));
            Assert.That(retrieved.Data, Is.EqualTo(3.14));
            Assert.That(retrieved.Flag, Is.EqualTo(true));
        }

        [Test]
        public void ComplexValueType_RefAccess_ModifyInPlace()
        {
            _map.Add(1, new ComplexStruct { Id = 1, Data = 1.0, Flag = false });

            ref var value = ref _map[1];
            value.Id = 999;
            value.Data = 2.718;
            value.Flag = true;

            Assert.That(_map[1].Id, Is.EqualTo(999));
            Assert.That(_map[1].Data, Is.EqualTo(2.718));
            Assert.That(_map[1].Flag, Is.EqualTo(true));
        }

        [Test]
        public void ComplexValueType_VersionedWrite()
        {
            _map.Add(1, new ComplexStruct { Id = 1, Data = 1.0, Flag = false });
            _map.TryRead(1, out _, out var version);

            var newValue = new ComplexStruct { Id = 2, Data = 2.0, Flag = true };
            var result = _map.TryWrite(1, version, newValue);

            Assert.That(result, Is.True);
            Assert.That(_map[1].Id, Is.EqualTo(2));
            Assert.That(_map[1].Data, Is.EqualTo(2.0));
            Assert.That(_map[1].Flag, Is.EqualTo(true));
        }

        [Test]
        public void ComplexValueType_ManyEntries()
        {
            const int count = 500;
            for (int i = 0; i < count; i++)
            {
                _map.Add(i, new ComplexStruct { Id = i, Data = i * 1.5, Flag = i % 2 == 0 });
            }

            Assert.That(_map.Count, Is.EqualTo(count));

            for (int i = 0; i < count; i++)
            {
                Assert.That(_map[i].Id, Is.EqualTo(i));
                Assert.That(_map[i].Data, Is.EqualTo(i * 1.5));
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct ComplexStruct
        {
            public int Id;
            public double Data;
            public bool Flag;
        }
    }

    /// <summary>
    /// Stress tests for the hash map under load.
    /// </summary>
    public sealed class NativeRefHashMapStressTests
    {
        [Test]
        public void AddRemoveCycle_MaintainsConsistency()
        {
            using var map = new NativeRefHashMap<int, int>(initialCapacity: 16, allocator: Allocator.Persistent);

            const int iterations = 1000;
            const int maxKey = 100;

            var random = new Random(42);

            for (int iter = 0; iter < iterations; iter++)
            {
                var key = random.Next(maxKey);

                if (random.Next(2) == 0)
                {
                    map.Add(key, key * 10);
                }
                else
                {
                    map.Remove(key);
                }
            }

            // Verify consistency: count should match actual entries
            int actualCount = 0;
            foreach (var entry in map.AsReadOnly())
            {
                actualCount++;
            }

            Assert.That(map.Count, Is.EqualTo(actualCount));
        }

        [Test]
        public void LargeScale_AddAndVerify()
        {
            using var map = new NativeRefHashMap<int, int>(initialCapacity: 100, allocator: Allocator.Persistent);

            const int count = 10000;
            for (int i = 0; i < count; i++)
            {
                map.Add(i, i * 2);
            }

            Assert.That(map.Count, Is.EqualTo(count));

            for (int i = 0; i < count; i++)
            {
                Assert.That(map[i], Is.EqualTo(i * 2));
            }
        }

        [Test]
        public void OptimisticConcurrency_SimulatedRaceCondition()
        {
            using var map = new NativeRefHashMap<int, int>(initialCapacity: 16, allocator: Allocator.Persistent);

            map.Add(1, 100);

            // Simulate two "threads" reading the same entry
            map.TryRead(1, out var valueA, out var versionA);
            map.TryRead(1, out var valueB, out var versionB);

            Assert.That(versionA, Is.EqualTo(versionB));

            // "Thread A" writes first
            var resultA = map.TryWrite(1, versionA, valueA + 1);
            Assert.That(resultA, Is.True);

            // "Thread B" tries to write with stale version
            var resultB = map.TryWrite(1, versionB, valueB + 2);
            Assert.That(resultB, Is.False); // Should fail — version is stale

            // Value should be from Thread A's write
            Assert.That(map[1], Is.EqualTo(valueA + 1));
        }

        [Test]
        public void OptimisticConcurrency_MultipleEntries_IndependentVersions()
        {
            using var map = new NativeRefHashMap<int, int>(initialCapacity: 16, allocator: Allocator.Persistent);

            map.Add(1, 100);
            map.Add(2, 200);
            map.Add(3, 300);

            map.TryRead(1, out _, out var v1);
            map.TryRead(2, out _, out var v2);
            map.TryRead(3, out _, out var v3);

            // Write to entry 1 and 3 (skip 2)
            Assert.That(map.TryWrite(1, v1, 111), Is.True);
            Assert.That(map.TryWrite(3, v3, 333), Is.True);

            // Entry 2 should still be writable with its original version
            Assert.That(map.TryWrite(2, v2, 222), Is.True);

            // All entries should have correct values
            Assert.That(map[1], Is.EqualTo(111));
            Assert.That(map[2], Is.EqualTo(222));
            Assert.That(map[3], Is.EqualTo(333));
        }
    }
}
