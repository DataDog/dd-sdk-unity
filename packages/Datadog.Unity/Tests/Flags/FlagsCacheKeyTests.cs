// Unless explicitly stated otherwise all files in this repository are licensed under the Apache License Version 2.0.
// This product includes software developed at Datadog (https://www.datadoghq.com/).
// Copyright 2026-Present Datadog, Inc.

using System.Collections.Generic;
using NUnit.Framework;

namespace Datadog.Unity.Flags.Tests
{
    public class FlagsCacheKeyTests
    {
        [Test]
        public void EqualRequestsHaveEqualKeys()
        {
            var first = Key(
                selection: new CanonicalFlagSelection(new[] { "mobile" }, new[] { "search.*" }),
                attributes: new Dictionary<string, object> { { "plan", "pro" }, { "level", 1 } });
            var second = Key(
                selection: new CanonicalFlagSelection(new[] { "mobile" }, new[] { "search.*" }),
                attributes: new Dictionary<string, object> { { "level", 1 }, { "plan", "pro" } });

            Assert.AreEqual(first, second);
            Assert.AreEqual(first.GetHashCode(), second.GetHashCode());
        }

        [Test]
        public void EachPartOfTheRequestChangesTheKey()
        {
            var selection = new CanonicalFlagSelection(new[] { "a" }, new string[0]);
            var keys = new[]
            {
                Key(),
                Key(site: DatadogSite.Eu1),
                Key(env: "staging"),
                Key(clientToken: "other"),
                Key(endpoint: "https://example.invalid"),
                Key(targetingKey: "user-2"),
                Key(targetingKey: "USER-1"),
                Key(attributes: new Dictionary<string, object> { { "a", "b" } }),
                Key(attributes: new Dictionary<string, object> { { "a", "B" } }),
                Key(attributes: new Dictionary<string, object> { { "a", string.Empty } }),
                Key(selection: selection),
                Key(selection: new CanonicalFlagSelection(new string[0], new[] { "a" })),
                Key(selection: new CanonicalFlagSelection(new[] { "a", "b" }, new string[0])),
            };

            for (var i = 0; i < keys.Length; i++)
            {
                for (var j = i + 1; j < keys.Length; j++)
                {
                    Assert.IsFalse(keys[i].Equals(keys[j]), $"Keys {i} and {j}");
                }
            }
        }

        [Test]
        public void MovingTextBetweenPartsChangesTheKey()
        {
            Assert.AreNotEqual(Key(env: "ab", clientToken: "c"), Key(env: "a", clientToken: "bc"));
            Assert.AreNotEqual(
                Key(attributes: new Dictionary<string, object> { { "ab", "c" } }),
                Key(attributes: new Dictionary<string, object> { { "a", "bc" } }));
        }

        [Test]
        public void NullAndEmptyEndpointsAreEqual()
        {
            Assert.AreEqual(Key(endpoint: null), Key(endpoint: string.Empty));
        }

        // A changed digest makes every stored entry unusable after an SDK update.
        [Test]
        public void DigestIsStable()
        {
            Assert.AreEqual("d5b3cee620e4ec6f582f8d55c31e477e66b126a79ee9fa883c42ee3f68e810a3", FlagsCacheKey.Digest(new[] { "ab", "é" }));
        }

        private static FlagsCacheKey Key(
            DatadogSite site = DatadogSite.Us1,
            string env = "prod",
            string clientToken = "token",
            string endpoint = null,
            CanonicalFlagSelection selection = null,
            string targetingKey = "user-1",
            Dictionary<string, object> attributes = null) =>
            FlagsCacheKey.Create(
                site, env, clientToken, endpoint, selection, new FlagsEvaluationContext(targetingKey, attributes));
    }
}
