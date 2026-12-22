// Unless explicitly stated otherwise all files in this repository are licensed under the Apache License Version 2.0.
// This product includes software developed at Datadog (https://www.datadoghq.com/).
// Copyright 2026-Present Datadog, Inc.

using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace Datadog.Unity.Flags.Tests
{
    public class FlagsClientContextSwitchTests
    {
        private const string FlagKey = "owner";
        private const string DefaultValue = "default";

        private DeferredFetcher _fetcher;
        private List<ExposureEvent> _exposures;
        private List<FlagEvaluationEvent> _evaluations;
        private FlagsClient _client;

        [SetUp]
        public void SetUp()
        {
            _fetcher = new DeferredFetcher();
            _exposures = new List<ExposureEvent>();
            _evaluations = new List<FlagEvaluationEvent>();
            _client = new FlagsClient(
                repository: new FlagsRepository(),
                exposureTracker: new ExposureTracker(),
                evaluationAggregator: new EvaluationAggregator(events => _evaluations.AddRange(events)),
                fetcher: _fetcher,
                logger: null,
                trackExposures: true,
                trackEvaluations: true,
                onExposure: _exposures.Add);
        }

        [TearDown]
        public void TearDown()
        {
            _client.Dispose();
        }

        // ─── New targeting key ───────────────────────────────────────────────────────

        [Test]
        public void NewUser_WhileFetching_GetsDefaults()
        {
            Load("user-a");

            _client.SetEvaluationContext(User("user-b"));

            Assert.AreEqual(FlagsClientState.Reconciling, _client.State);
            var details = _client.GetStringDetails(FlagKey, DefaultValue);
            Assert.AreEqual(DefaultValue, details.Value);
            Assert.AreEqual(FlagEvaluationError.ProviderNotReady, details.Error);
        }

        [Test]
        public void NewUser_FetchFails_GetsDefaultsAndError()
        {
            Load("user-a");
            var results = new List<bool>();

            _client.SetEvaluationContext(User("user-b"), results.Add);
            _fetcher.Fail(1);

            Assert.AreEqual(FlagsClientState.Error, _client.State);
            Assert.AreEqual(DefaultValue, Evaluate());
            CollectionAssert.AreEqual(new[] { false }, results);
        }

        [Test]
        public void NewUser_FetchSucceeds_GetsOwnFlags()
        {
            Load("user-a");

            Load("user-b");

            Assert.AreEqual(FlagsClientState.Ready, _client.State);
            Assert.AreEqual("user-b", Evaluate());
        }

        [Test]
        public void NewUser_RetrySucceedsAfterFailure_GetsOwnFlags()
        {
            Load("user-a");
            _client.SetEvaluationContext(User("user-b"));
            _fetcher.Fail(1);

            _client.SetEvaluationContext(User("user-b"));
            Assert.AreEqual(DefaultValue, Evaluate());
            _fetcher.Succeed(2);

            Assert.AreEqual(FlagsClientState.Ready, _client.State);
            Assert.AreEqual("user-b", Evaluate());
        }

        [Test]
        public void TargetingKeysThatDifferOnlyByCaseAreDifferentUsers()
        {
            Load("user-a");

            _client.SetEvaluationContext(User("USER-A"));

            Assert.AreEqual(DefaultValue, Evaluate());
        }

        [Test]
        public void ReturnToTheLoadedUser_FetchFails_KeepsTheirFlags()
        {
            Load("user-a");
            _client.SetEvaluationContext(User("user-b"));
            _fetcher.Fail(1);

            _client.SetEvaluationContext(User("user-a"));
            Assert.AreEqual("user-a", Evaluate());
            _fetcher.Fail(2);

            Assert.AreEqual(FlagsClientState.Stale, _client.State);
            Assert.AreEqual("user-a", Evaluate());
        }

        // ─── Same targeting key, new attributes ──────────────────────────────────────

        [Test]
        public void NewAttributes_WhileFetching_KeepsFlags()
        {
            Load("user-a", level: 1);

            _client.SetEvaluationContext(User("user-a", level: 2));

            Assert.AreEqual(FlagsClientState.Reconciling, _client.State);
            Assert.AreEqual("user-a", Evaluate());
        }

        [Test]
        public void NewAttributes_FetchFails_KeepsFlagsAsStale()
        {
            Load("user-a", level: 1);
            var results = new List<bool>();

            _client.SetEvaluationContext(User("user-a", level: 2), results.Add);
            _fetcher.Fail(1);

            Assert.AreEqual(FlagsClientState.Stale, _client.State);
            Assert.AreEqual("user-a", Evaluate());
            CollectionAssert.AreEqual(new[] { false }, results);
        }

        [Test]
        public void KeptFlags_AreReportedWithTheContextTheyWereFetchedFor()
        {
            Load("user-a", level: 1);
            _client.SetEvaluationContext(User("user-a", level: 2));
            _fetcher.Fail(1);

            Evaluate();
            _client.Flush();

            Assert.AreEqual("1", _exposures.Single().Subject.Attributes["level"]);
            Assert.AreEqual("1", _evaluations.Single().Context.Evaluation["level"]);
        }

        [Test]
        public void HiddenFlags_AreNotReportedForEitherUser()
        {
            Load("user-a");
            _client.SetEvaluationContext(User("user-b"));

            Evaluate();
            _client.Flush();

            Assert.IsEmpty(_exposures);
            var evaluation = _evaluations.Single();
            Assert.IsTrue(evaluation.RuntimeDefaultUsed);
            Assert.AreNotEqual("user-a", evaluation.TargetingKey);
        }

        // ─── Results for older requests ──────────────────────────────────────────────

        [Test]
        public void OlderSuccess_AfterNewerSuccess_IsIgnored()
        {
            var results = new List<string>();
            _client.SetEvaluationContext(User("user-a"), ok => results.Add($"a:{ok}"));
            _client.SetEvaluationContext(User("user-b"), ok => results.Add($"b:{ok}"));

            _fetcher.Succeed(1);
            _fetcher.Succeed(0);

            Assert.AreEqual(FlagsClientState.Ready, _client.State);
            Assert.AreEqual("user-b", Evaluate());
            CollectionAssert.AreEqual(new[] { "b:True", "a:False" }, results);
        }

        [Test]
        public void OlderSuccess_WhileNewerRequestIsPending_IsIgnored()
        {
            _client.SetEvaluationContext(User("user-a"));
            _client.SetEvaluationContext(User("user-b"));

            _fetcher.Succeed(0);

            Assert.AreEqual(FlagsClientState.Reconciling, _client.State);
            Assert.AreEqual(DefaultValue, Evaluate());
        }

        [Test]
        public void OlderFailure_AfterNewerSuccess_IsIgnored()
        {
            _client.SetEvaluationContext(User("user-a"));
            _client.SetEvaluationContext(User("user-b"));

            _fetcher.Succeed(1);
            _fetcher.Fail(0);

            Assert.AreEqual(FlagsClientState.Ready, _client.State);
        }

        [Test]
        public void OlderSuccess_AfterNewerFailure_IsIgnored()
        {
            _client.SetEvaluationContext(User("user-a"));
            _client.SetEvaluationContext(User("user-b"));

            _fetcher.Fail(1);
            _fetcher.Succeed(0);

            Assert.AreEqual(FlagsClientState.Error, _client.State);
            Assert.AreEqual(DefaultValue, Evaluate());
        }

        [Test]
        public void OlderSuccess_WithOldAttributes_IsIgnored()
        {
            _client.SetEvaluationContext(User("user-a", level: 1));
            _client.SetEvaluationContext(User("user-a", level: 2));

            _fetcher.Succeed(1);
            _fetcher.Succeed(0);
            Evaluate();

            Assert.AreEqual("2", _exposures.Single().Subject.Attributes["level"]);
        }

        [Test]
        public void QuickSwitches_OnlyTheLastUserIsInstalled(
            [Values("0,1,2", "0,2,1", "1,0,2", "1,2,0", "2,0,1", "2,1,0")] string completionOrder)
        {
            foreach (var user in new[] { "user-a", "user-b", "user-c" })
            {
                _client.SetEvaluationContext(User(user));
            }

            foreach (var index in completionOrder.Split(',').Select(int.Parse))
            {
                _fetcher.Succeed(index);
                Assert.That(Evaluate(), Is.EqualTo("user-c").Or.EqualTo(DefaultValue));
            }

            Assert.AreEqual(FlagsClientState.Ready, _client.State);
            Assert.AreEqual("user-c", Evaluate());
        }

        [Test]
        public void SwitchAwayAndBack_IgnoresTheFirstRequest()
        {
            _client.SetEvaluationContext(User("user-a"));
            _client.SetEvaluationContext(User("user-b"));
            _client.SetEvaluationContext(User("user-a"));

            _fetcher.Succeed(0);
            Assert.AreEqual(FlagsClientState.Reconciling, _client.State);

            _fetcher.Succeed(2);
            Assert.AreEqual(FlagsClientState.Ready, _client.State);
        }

        [Test]
        public void ContextSetInsideAStateHandler_ReplacesTheOuterRequest()
        {
            var results = new List<string>();
            var switched = false;
            _client.StateChanged += (_, change) =>
            {
                if (change.New == FlagsClientState.Reconciling && !switched)
                {
                    switched = true;
                    _client.SetEvaluationContext(User("user-b"), ok => results.Add($"b:{ok}"));
                }
            };

            _client.SetEvaluationContext(User("user-a"), ok => results.Add($"a:{ok}"));

            CollectionAssert.AreEqual(new[] { "user-b" }, _fetcher.RequestedUsers);
            _fetcher.Succeed(0);
            Assert.AreEqual("user-b", Evaluate());
            CollectionAssert.AreEqual(new[] { "a:False", "b:True" }, results);
        }

        // ─── Same context set again ──────────────────────────────────────────────────

        [Test]
        public void EqualContextWhileFetching_JoinsTheRequest([Values] bool success)
        {
            var results = new List<string>();
            _client.SetEvaluationContext(User("user-a", level: 1), ok => results.Add($"first:{ok}"));
            _client.SetEvaluationContext(User("user-a", level: 1), ok => results.Add($"second:{ok}"));

            Assert.AreEqual(1, _fetcher.RequestedUsers.Count);
            _fetcher.Complete(0, success);

            CollectionAssert.AreEqual(new[] { $"first:{success}", $"second:{success}" }, results);
        }

        [Test]
        public void EqualContextAfterTheFetch_FetchesAgain()
        {
            Load("user-a");
            Load("user-a");

            Assert.AreEqual(2, _fetcher.RequestedUsers.Count);
        }

        [Test]
        public void ThrowingCallback_DoesNotChangeTheResult()
        {
            var results = new List<bool>();
            _client.SetEvaluationContext(User("user-a"), ok =>
            {
                results.Add(ok);
                throw new InvalidOperationException("from the app");
            });
            _client.SetEvaluationContext(User("user-a"), results.Add);

            _fetcher.Succeed(0);

            Assert.AreEqual(FlagsClientState.Ready, _client.State);
            CollectionAssert.AreEqual(new[] { true, true }, results);
        }

        // ─── Dispose ─────────────────────────────────────────────────────────────────

        [Test]
        public void ResultAfterDispose_IsIgnored([Values] bool success)
        {
            var results = new List<bool>();
            _client.SetEvaluationContext(User("user-a"), results.Add);
            var states = new List<FlagsClientState>();
            _client.StateChanged += (_, change) => states.Add(change.New);
            states.Clear();

            _client.Dispose();
            _fetcher.Complete(0, success);

            Assert.IsEmpty(states);
            Assert.AreEqual(DefaultValue, Evaluate());
            CollectionAssert.AreEqual(new[] { false }, results);
        }

        [Test]
        public void SetEvaluationContextAfterDispose_DoesNotFetch()
        {
            var results = new List<bool>();
            _client.Dispose();

            _client.SetEvaluationContext(User("user-a"), results.Add);

            Assert.IsEmpty(_fetcher.RequestedUsers);
            Assert.AreEqual(FlagsClientState.NotReady, _client.State);
            CollectionAssert.AreEqual(new[] { false }, results);
        }

        // ─── Helpers ─────────────────────────────────────────────────────────────────

        private static FlagsEvaluationContext User(string targetingKey, int level = 1) =>
            new FlagsEvaluationContext(targetingKey, new Dictionary<string, object> { { "level", level } });

        private void Load(string targetingKey, int level = 1)
        {
            _client.SetEvaluationContext(User(targetingKey, level));
            _fetcher.Succeed(_fetcher.RequestedUsers.Count - 1);
        }

        private string Evaluate() => _client.GetStringValue(FlagKey, DefaultValue);

        // Holds each request until the test completes it. A success returns one flag whose value is
        // the targeting key of the request, so a value shows which user it was fetched for.
        internal sealed class DeferredFetcher : PrecomputeAssignmentsFetcher
        {
            private readonly List<Action<bool>> _requests = new();

            public DeferredFetcher()
                : base("https://example.invalid/precompute-assignments", "token", null, "prod", null)
            {
            }

            public List<string> RequestedUsers { get; } = new();

            public override void Fetch(
                FlagsEvaluationContext context,
                Action<Dictionary<string, FlagAssignment>, string> onComplete)
            {
                RequestedUsers.Add(context.TargetingKey);
                _requests.Add(success =>
                {
                    var body = "{\"data\":{\"attributes\":{\"flags\":{\"" + FlagKey + "\":{" +
                        "\"variationType\":\"string\",\"variationValue\":\"" + context.TargetingKey + "\"," +
                        "\"doLog\":true,\"allocationKey\":\"alloc\",\"variationKey\":\"on\",\"reason\":\"STATIC\"}}}}}";
                    HandleResponse(new Response(success, body), onComplete);
                });
            }

            public void Succeed(int index) => Complete(index, true);

            public void Fail(int index) => Complete(index, false);

            public void Complete(int index, bool success) => _requests[index](success);
        }

        private sealed class Response : IPrecomputeResponse
        {
            public Response(bool succeeded, string body)
            {
                Succeeded = succeeded;
                Body = succeeded ? body : null;
            }

            public bool Succeeded { get; }

            public long StatusCode => Succeeded ? 200 : 0;

            public string Body { get; }

            public string GetHeader(string name) => null;
        }
    }
}
