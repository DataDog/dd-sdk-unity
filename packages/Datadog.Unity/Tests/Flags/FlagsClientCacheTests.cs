// Unless explicitly stated otherwise all files in this repository are licensed under the Apache License Version 2.0.
// This product includes software developed at Datadog (https://www.datadoghq.com/).
// Copyright 2026-Present Datadog, Inc.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using NUnit.Framework;

namespace Datadog.Unity.Flags.Tests
{
    public class FlagsClientCacheTests
    {
        private const string FlagKey = "owner";
        private const string DefaultValue = "default";
        private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

        private FlagsCacheTests.MemoryStore _store;
        private MainThread _mainThread;
        private SynchronizationContext _previousContext;
        private FlagsCache _cache;
        private FlagsClientContextSwitchTests.DeferredFetcher _fetcher;
        private List<ExposureEvent> _exposures;
        private FlagsClient _client;

        [SetUp]
        public void SetUp()
        {
            _previousContext = SynchronizationContext.Current;
            _mainThread = new MainThread();
            SynchronizationContext.SetSynchronizationContext(_mainThread);
            _store = new FlagsCacheTests.MemoryStore();
            Restart();
        }

        [TearDown]
        public void TearDown()
        {
            _store.AllowReads.Set();
            _client.Dispose();
            SynchronizationContext.SetSynchronizationContext(_previousContext);
        }

        // ─── After a restart ─────────────────────────────────────────────────────────

        [Test]
        public void StoredFlagsAreUsableWhileTheFetchRuns()
        {
            FetchAndRestart("user-a");
            string valueInSubscriber = null;
            _client.StateChanged += (_, change) =>
                valueInSubscriber = change.New == FlagsClientState.Reconciling ? Evaluate() : null;

            _client.SetEvaluationContext(User("user-a"));

            Assert.AreEqual(FlagsClientState.Reconciling, _client.State);
            Assert.AreEqual("user-a", valueInSubscriber);
            var details = _client.GetStringDetails(FlagKey, DefaultValue);
            Assert.AreEqual("user-a", details.Value);
            Assert.AreEqual("CACHED", details.Reason);
            Assert.AreEqual("on", details.Variant);
            Assert.IsNull(details.Error);
        }

        [Test]
        public void StoredFlagsStayUsableAfterAFailedFetch()
        {
            FetchAndRestart("user-a");
            var results = new List<bool>();
            _client.SetEvaluationContext(User("user-a"), results.Add);

            _fetcher.Fail(0);

            Assert.AreEqual(FlagsClientState.Stale, _client.State);
            Assert.AreEqual("user-a", Evaluate());
            CollectionAssert.AreEqual(new[] { false }, results);
        }

        [Test]
        public void SuccessfulFetchReplacesStoredFlags()
        {
            FetchAndRestart("user-a");
            _client.SetEvaluationContext(User("user-a"));

            _fetcher.Succeed(0);

            Assert.AreEqual(FlagsClientState.Ready, _client.State);
            Assert.AreEqual("STATIC", _client.GetStringDetails(FlagKey, DefaultValue).Reason);
        }

        [Test]
        public void EmptyStoredConfigurationIsUsable()
        {
            _store.Entries["default"] = FlagsCacheEntry.FromResponse(
                Key(User("user-a")), 5, "{\"data\":{\"attributes\":{\"flags\":{}}}}");
            Restart();
            _client.SetEvaluationContext(User("user-a"));

            _fetcher.Fail(0);

            Assert.AreEqual(FlagsClientState.Stale, _client.State);
        }

        [Test]
        public void StoredFlagsAreExposedForTheirUser()
        {
            FetchAndRestart("user-a");
            _client.SetEvaluationContext(User("user-a"));

            Evaluate();

            Assert.AreEqual("user-a", _exposures.Single().Subject.Id);
        }

        [Test]
        public void StoredEntryHasTheTimeWhenTheRequestStarted()
        {
            var before = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            _client.SetEvaluationContext(User("user-a"));
            var after = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            Thread.Sleep(20);

            _fetcher.Succeed(0);
            Flush();

            Assert.That(_store.Entries["default"].FetchedAt, Is.InRange(before, after));
        }

        // ─── A different request ─────────────────────────────────────────────────────

        [Test]
        [TestCase("user-b", 1)]
        [TestCase("user-a", 2)]
        public void StoredFlagsOfAnotherContextAreNotUsed(string user, int level)
        {
            FetchAndRestart("user-a");

            _client.SetEvaluationContext(User(user, level));
            Assert.AreEqual(DefaultValue, Evaluate());
            _fetcher.Fail(0);

            Assert.AreEqual(FlagsClientState.Error, _client.State);
            Assert.AreEqual(DefaultValue, Evaluate());
            Assert.IsEmpty(_exposures);
        }

        [Test]
        public void StoredFlagsOfAnotherConfigurationAreNotUsed()
        {
            FetchAndRestart("user-a", nextEnv: "staging");

            _client.SetEvaluationContext(User("user-a"));

            Assert.AreEqual(DefaultValue, Evaluate());
        }

        [Test]
        public void StoredFlagsAreUsedWhenTheirUserReturns()
        {
            FetchAndRestart("user-a");
            _client.SetEvaluationContext(User("user-b"));
            _fetcher.Fail(0);

            _client.SetEvaluationContext(User("user-a"));

            Assert.AreEqual("user-a", Evaluate());
            _client.SetEvaluationContext(User("user-b"));
            Assert.AreEqual(DefaultValue, Evaluate());
        }

        [Test]
        public void FetchForAnotherUserReplacesTheStoredFlags()
        {
            FetchAndRestart("user-a");
            _client.SetEvaluationContext(User("user-b"));
            _fetcher.Succeed(0);

            _client.SetEvaluationContext(User("user-a"));
            Assert.AreEqual(DefaultValue, Evaluate());

            Restart();
            _client.SetEvaluationContext(User("user-b"));
            Assert.AreEqual("user-b", Evaluate());
        }

        [Test]
        public void StoredFlagsStayInUseWhenOnlyAttributesChange()
        {
            FetchAndRestart("user-a");
            _client.SetEvaluationContext(User("user-a"));

            _client.SetEvaluationContext(User("user-a", level: 2));
            _fetcher.Fail(1);

            Assert.AreEqual(FlagsClientState.Stale, _client.State);
            Assert.AreEqual("user-a", Evaluate());
        }

        // ─── What is stored ──────────────────────────────────────────────────────────

        [Test]
        public void FailedFetchKeepsTheStoredFlags()
        {
            FetchAndRestart("user-a");
            _client.SetEvaluationContext(User("user-b"));
            _fetcher.Fail(0);

            Restart();
            _client.SetEvaluationContext(User("user-a"));

            Assert.AreEqual("user-a", Evaluate());
        }

        [Test]
        public void ReplacedRequestIsNotStored()
        {
            _client.SetEvaluationContext(User("user-a"));
            _client.SetEvaluationContext(User("user-b"));
            _fetcher.Succeed(0);
            Flush();

            Assert.IsEmpty(_store.Entries);
        }

        [Test]
        public void ResultAfterDisposeIsNotStored()
        {
            _client.SetEvaluationContext(User("user-a"));
            _client.Dispose();
            _fetcher.Succeed(0);
            Flush();

            Assert.IsEmpty(_store.Entries);
        }

        // ─── Slow read ───────────────────────────────────────────────────────────────

        [Test]
        public void SlowReadFillsFlagsWhileTheFetchRuns()
        {
            StartSlowRead();
            _client.SetEvaluationContext(User("user-a"));
            Assert.AreEqual(DefaultValue, Evaluate());

            FinishSlowRead();

            Assert.AreEqual("user-a", Evaluate());
            Assert.AreEqual(FlagsClientState.Reconciling, _client.State);
        }

        [Test]
        public void SlowReadAfterAFailedFetchChangesErrorToStale()
        {
            StartSlowRead();
            _client.SetEvaluationContext(User("user-a"));
            _fetcher.Fail(0);
            Assert.AreEqual(FlagsClientState.Error, _client.State);

            FinishSlowRead();

            Assert.AreEqual(FlagsClientState.Stale, _client.State);
            Assert.AreEqual("user-a", Evaluate());
        }

        [Test]
        public void ReadThatEndsBeforeTheFetchFailsIsUsedWithoutANotification()
        {
            StartSlowRead();
            _client.SetEvaluationContext(User("user-a"));
            _store.AllowReads.Set();
            Flush();

            _fetcher.Fail(0);

            Assert.AreEqual(FlagsClientState.Stale, _client.State);
        }

        [Test]
        public void SlowReadDoesNotReplaceFetchedFlags()
        {
            StartSlowRead();
            _client.SetEvaluationContext(User("user-a"));
            _fetcher.Succeed(0);

            FinishSlowRead();

            Assert.AreEqual("STATIC", _client.GetStringDetails(FlagKey, DefaultValue).Reason);
            Assert.AreEqual(FlagsClientState.Ready, _client.State);
        }

        [Test]
        public void SlowReadForAnotherUserIsNotUsed()
        {
            StartSlowRead();
            _client.SetEvaluationContext(User("user-b"));
            _fetcher.Fail(0);

            FinishSlowRead();

            Assert.AreEqual(FlagsClientState.Error, _client.State);
            Assert.AreEqual(DefaultValue, Evaluate());
        }

        [Test]
        public void SlowReadAfterDisposeIsIgnored()
        {
            StartSlowRead();
            _client.SetEvaluationContext(User("user-a"));
            _client.Dispose();

            FinishSlowRead();

            Assert.AreEqual(DefaultValue, Evaluate());
        }

        [Test]
        public void StoredFlagsAreNotUsedBeforeAContextIsSet()
        {
            FetchAndRestart("user-a");

            _mainThread.RunNext(Timeout);

            Assert.AreEqual(FlagsClientState.NotReady, _client.State);
            Assert.AreEqual(DefaultValue, Evaluate());
        }

        // ─── Clear ───────────────────────────────────────────────────────────────────

        [Test]
        public void ClearDropsFlagsThatAreLoadedButNotInUse()
        {
            FetchAndRestart("user-a");
            Flush();

            _cache.Clear();
            _client.SetEvaluationContext(User("user-a"));

            Assert.AreEqual(DefaultValue, Evaluate());
        }

        [Test]
        public void ClearKeepsFlagsThatAreInUse()
        {
            FetchAndRestart("user-a");
            _client.SetEvaluationContext(User("user-a"));

            _cache.Clear();

            Assert.AreEqual("user-a", Evaluate());
            Assert.IsEmpty(_store.Entries);
        }

        // ─── Evaluation events ───────────────────────────────────────────────────────

        [Test]
        public void EvaluationEventOfAStoredDefaultIsTheSameAsForAFetchedDefault()
        {
            const string Body = "{\"data\":{\"attributes\":{\"flags\":{\"a\":{\"variationType\":\"string\"," +
                "\"variationValue\":\"x\",\"doLog\":false,\"variationKey\":\"on\",\"reason\":\"DEFAULT\"}}}}}";
            var events = new List<FlagEvaluationEvent>();
            using var aggregator = new EvaluationAggregator(events.AddRange);
            Assert.IsTrue(PrecomputeAssignmentsFetcher.TryParseResponse(Body, out var flags, fromCache: true));

            aggregator.RecordEvaluation("a", flags["a"], User("user-a"), null);
            aggregator.Flush();

            Assert.AreEqual(true, events.Single().RuntimeDefaultUsed);
        }

        // ─── Helpers ─────────────────────────────────────────────────────────────────

        private static FlagsEvaluationContext User(string targetingKey, int level = 1) =>
            new FlagsEvaluationContext(targetingKey, new Dictionary<string, object> { { "level", level } });

        private static FlagsCacheKey Key(FlagsEvaluationContext context, string env = "prod") =>
            FlagsCacheKey.Create(DatadogSite.Us1, env, "token", null, null, context);

        private string Evaluate() => _client.GetStringValue(FlagKey, DefaultValue);

        private void Flush() => Assert.IsTrue(_cache.Flush(Timeout));

        // Makes a new client that shares only the store with the previous one.
        private void Restart(string env = "prod", TimeSpan? readTimeout = null)
        {
            _client?.Dispose();
            if (_cache != null)
            {
                Flush();
            }

            _mainThread.Discard();
            _cache = new FlagsCache(_store);
            _fetcher = new FlagsClientContextSwitchTests.DeferredFetcher();
            _exposures = new List<ExposureEvent>();
            _client = new FlagsClient(
                repository: new FlagsRepository(),
                exposureTracker: new ExposureTracker(),
                evaluationAggregator: null,
                fetcher: _fetcher,
                logger: null,
                trackExposures: true,
                trackEvaluations: false,
                onExposure: _exposures.Add,
                cache: new FlagsClientCache(_cache, "default", c => Key(c, env), readTimeout ?? Timeout));
        }

        private void FetchAndRestart(string user, string nextEnv = "prod", TimeSpan? readTimeout = null)
        {
            _client.SetEvaluationContext(User(user));
            _fetcher.Succeed(0);
            Restart(nextEnv, readTimeout);
        }

        private void StartSlowRead()
        {
            _client.SetEvaluationContext(User("user-a"));
            _fetcher.Succeed(0);
            Flush();
            _store.AllowReads.Reset();
            Restart(readTimeout: TimeSpan.FromMilliseconds(1));
        }

        private void FinishSlowRead()
        {
            _store.AllowReads.Set();
            _mainThread.RunNext(Timeout);
        }

        // Runs posted work only when the test asks for it, as Unity does once each frame.
        private sealed class MainThread : SynchronizationContext
        {
            private BlockingCollection<Action> _work = new();

            public override void Post(SendOrPostCallback callback, object state) => _work.Add(() => callback(state));

            public void RunNext(TimeSpan timeout)
            {
                Assert.IsTrue(_work.TryTake(out var action, timeout), "Nothing was posted to the main thread");
                action();
            }

            public void Discard()
            {
                while (_work.TryTake(out _))
                {
                }
            }
        }
    }
}
