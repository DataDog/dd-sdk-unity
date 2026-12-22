// Unless explicitly stated otherwise all files in this repository are licensed under the Apache License Version 2.0.
// This product includes software developed at Datadog (https://www.datadoghq.com/).
// Copyright 2026-Present Datadog, Inc.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Datadog.Unity.Flags
{
    /// <summary>
    /// Gives one flags client its stored assignments, and stores new ones. Starts to read the stored
    /// entry when it is created. Must be created and used on Unity's main thread.
    /// </summary>
    internal sealed class FlagsClientCache
    {
        // The other Datadog mobile SDKs use the same limit.
        internal static readonly TimeSpan DefaultReadTimeout = TimeSpan.FromMilliseconds(100);

        private readonly FlagsCache _cache;
        private readonly string _clientName;
        private readonly Func<FlagsEvaluationContext, FlagsCacheKey> _createKey;
        private readonly TimeSpan _readTimeout;
        private readonly int _readGeneration;

        // Null after the entry was used or replaced by a fetch.
        private Task<FlagsCacheEntry> _read;
        private bool _hasWaited;

        public FlagsClientCache(
            FlagsCache cache,
            string clientName,
            Func<FlagsEvaluationContext, FlagsCacheKey> createKey,
            TimeSpan? readTimeout = null)
        {
            _cache = cache;
            _clientName = clientName;
            _createKey = createKey;
            _readTimeout = readTimeout ?? DefaultReadTimeout;
            _readGeneration = cache.Generation;
            _read = cache.Read(clientName);
        }

        /// <summary>
        /// Calls <paramref name="onLoaded"/> once on the current synchronization context after the read.
        /// Does nothing when there is no synchronization context.
        /// </summary>
        public void NotifyWhenLoaded(Action onLoaded)
        {
            var mainThread = SynchronizationContext.Current;
            if (mainThread != null)
            {
                _read?.ContinueWith(read => mainThread.Post(state => onLoaded(), null), TaskScheduler.Default);
            }
        }

        /// <summary>
        /// Waits for the read, only once and for a limited time. A slow disk must not block the game.
        /// </summary>
        public void WaitForLoad()
        {
            var read = _read;
            if (read == null || _hasWaited)
            {
                return;
            }

            _hasWaited = true;
            Task.WaitAny(new Task[] { read }, _readTimeout);
        }

        /// <summary>
        /// Returns the stored flags if they are loaded and were fetched by an equal request, or null.
        /// Flags are returned only once, because the client then keeps them in memory.
        /// </summary>
        public Dictionary<string, FlagAssignment> Take(FlagsEvaluationContext context)
        {
            if (_read == null || !_read.IsCompleted)
            {
                return null;
            }

            var entry = _read.Status == TaskStatus.RanToCompletion ? _read.Result : null;
            if (entry == null || _readGeneration != _cache.Generation)
            {
                _read = null;
                return null;
            }

            // Keep an entry of another user, because the app can switch to that user later.
            if (!entry.Key.Equals(_createKey(context)))
            {
                return null;
            }

            _read = null;
            return PrecomputeAssignmentsFetcher.TryParseResponse(entry.Response, out var flags, fromCache: true)
                ? flags
                : null;
        }

        /// <summary>
        /// Stores fetched flags in the background. They replace the stored entry, also for this session.
        /// </summary>
        /// <param name="context">The context of the request.</param>
        /// <param name="requestedAt">When the request started, in Unix milliseconds.</param>
        /// <param name="responseBody">The body of the successful response.</param>
        public void Save(FlagsEvaluationContext context, long requestedAt, string responseBody)
        {
            _read = null;
            _cache.Write(
                _clientName,
                () => FlagsCacheEntry.FromResponse(_createKey(context), requestedAt, responseBody));
        }
    }
}
