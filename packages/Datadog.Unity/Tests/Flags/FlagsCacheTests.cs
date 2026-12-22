// Unless explicitly stated otherwise all files in this repository are licensed under the Apache License Version 2.0.
// This product includes software developed at Datadog (https://www.datadoghq.com/).
// Copyright 2026-Present Datadog, Inc.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;

namespace Datadog.Unity.Flags.Tests
{
    public class FlagsCacheTests
    {
        private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

        private MemoryStore _store;
        private FlagsCache _cache;

        [SetUp]
        public void SetUp()
        {
            _store = new MemoryStore();
            _cache = new FlagsCache(_store);
        }

        [TearDown]
        public void TearDown()
        {
            _store.AllowReads.Set();
            _store.AllowWrites.Set();
        }

        [Test]
        public void OperationsRunInOrder()
        {
            _store.AllowWrites.Reset();
            _cache.Write("a", () => Entry("1"));
            _cache.Write("a", () => Entry("2"));
            var read = _cache.Read("a");

            _store.AllowWrites.Set();

            Assert.IsTrue(read.Wait(Timeout));
            Assert.AreEqual(Entry("2").Response, read.Result.Response);
        }

        [Test]
        public void ClearCancelsWaitingWrites()
        {
            _store.AllowReads.Reset();
            _cache.Read("a");
            _cache.Write("a", () => Entry("1"));

            _cache.Clear();
            _store.AllowReads.Set();

            Assert.IsTrue(_cache.Flush(Timeout));
            Assert.IsEmpty(_store.Entries);
        }

        [Test]
        public void ClearDeletesAWriteThatIsInProgress()
        {
            _store.AllowWrites.Reset();
            _cache.Write("a", () => Entry("1"));
            Assert.IsTrue(_store.WriteStarted.Wait(Timeout));

            var clear = Task.Run(() => _cache.Clear());
            Assert.IsFalse(clear.Wait(TimeSpan.FromMilliseconds(100)), "Clear must wait for the write");
            _store.AllowWrites.Set();

            Assert.IsTrue(clear.Wait(Timeout));
            Assert.IsTrue(_cache.Flush(Timeout));
            Assert.IsEmpty(_store.Entries);
        }

        [Test]
        public void WriteAfterClearIsKept()
        {
            _cache.Clear();
            _cache.Write("a", () => Entry("1"));

            Assert.IsTrue(_cache.Flush(Timeout));
            Assert.AreEqual(1, _store.Entries.Count);
        }

        [Test]
        public void FailedOperationDoesNotStopLaterOnes()
        {
            _cache.Write("a", () => throw new InvalidOperationException());
            _cache.Write("a", () => null);
            _cache.Write("b", () => Entry("1"));

            Assert.IsTrue(_cache.Flush(Timeout));
            CollectionAssert.AreEqual(new[] { "b" }, _store.Entries.Keys);
        }

        [Test]
        public void FlushStopsWaitingAfterTheTimeout()
        {
            _store.AllowWrites.Reset();
            _cache.Write("a", () => Entry("1"));

            Assert.IsFalse(_cache.Flush(TimeSpan.FromMilliseconds(20)));
        }

        private static FlagsCacheEntry Entry(string value) => FlagsCacheEntry.FromResponse(
            new FlagsCacheKey("scope", "context", null),
            5,
            "{\"data\":{\"attributes\":{\"flags\":{\"a\":{\"variationValue\":\"" + value + "\"}}}}}");

        // Keeps entries in memory. The events let a test hold an operation.
        internal sealed class MemoryStore : IFlagsCacheStore
        {
            public readonly ConcurrentDictionary<string, FlagsCacheEntry> Entries = new();
            public readonly ManualResetEventSlim AllowReads = new(true);
            public readonly ManualResetEventSlim AllowWrites = new(true);
            public readonly ManualResetEventSlim WriteStarted = new(false);

            public FlagsCacheEntry Read(string clientName)
            {
                AllowReads.Wait(Timeout);
                return Entries.GetValueOrDefault(clientName);
            }

            public bool Write(string clientName, FlagsCacheEntry entry)
            {
                WriteStarted.Set();
                AllowWrites.Wait(Timeout);
                Entries[clientName] = entry;
                return true;
            }

            public void DeleteAll() => Entries.Clear();
        }
    }
}
