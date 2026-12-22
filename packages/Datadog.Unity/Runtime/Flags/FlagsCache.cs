// Unless explicitly stated otherwise all files in this repository are licensed under the Apache License Version 2.0.
// This product includes software developed at Datadog (https://www.datadoghq.com/).
// Copyright 2026-Present Datadog, Inc.

using System;
using System.Threading.Tasks;

namespace Datadog.Unity.Flags
{
    /// <summary>
    /// Runs the store operations of all flags clients in order on a background thread.
    /// </summary>
    internal sealed class FlagsCache
    {
        private readonly IFlagsCacheStore _store;
        private readonly object _queueLock = new();

        // Held while the store changes, so that a write that started before Clear cannot finish after it.
        private readonly object _changeLock = new();
        private Task _lastOperation = Task.CompletedTask;
        private volatile int _generation;

        public FlagsCache(IFlagsCacheStore store)
        {
            _store = store;
        }

        /// <summary>
        /// Increases on each <see cref="Clear"/>. Data from an older generation must not be used.
        /// </summary>
        public int Generation => _generation;

        public Task<FlagsCacheEntry> Read(string clientName) => Enqueue(() => _store.Read(clientName));

        /// <summary>
        /// Queues a write. <paramref name="createEntry"/> runs on the background thread, and returns
        /// null when there is nothing to write.
        /// </summary>
        public void Write(string clientName, Func<FlagsCacheEntry> createEntry)
        {
            var generation = _generation;
            Enqueue(() =>
            {
                var entry = createEntry();
                lock (_changeLock)
                {
                    return entry != null && generation == _generation && _store.Write(clientName, entry);
                }
            });
        }

        /// <summary>
        /// Deletes all entries before it returns, and cancels waiting writes.
        /// </summary>
        public void Clear()
        {
            lock (_changeLock)
            {
                _generation++;
                _store.DeleteAll();
            }
        }

        /// <summary>
        /// Waits for the queued operations. Returns false on timeout.
        /// </summary>
        public bool Flush(TimeSpan timeout)
        {
            Task last;
            lock (_queueLock)
            {
                last = _lastOperation;
            }

            return Task.WaitAny(new[] { last }, timeout) == 0;
        }

        private Task<T> Enqueue<T>(Func<T> operation)
        {
            lock (_queueLock)
            {
                var task = _lastOperation.ContinueWith(
                    _ => operation(),
                    default,
                    TaskContinuationOptions.None,
                    TaskScheduler.Default);
                _lastOperation = task;
                return task;
            }
        }
    }
}
