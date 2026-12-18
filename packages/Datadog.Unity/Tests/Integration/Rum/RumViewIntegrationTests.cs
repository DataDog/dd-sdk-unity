// Unless explicitly stated otherwise all files in this repository are licensed under the Apache License Version 2.0.
// This product includes software developed at Datadog (https://www.datadoghq.com/).
// Copyright 2026-Present Datadog, Inc.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Datadog.Unity.Tests.Integration.Rum
{
    public class RumViewIntegrationTests : IntegrationTestBase
    {
        [Test]
        [Category("integration")]
        // The Browser SDK has no StopView API and cannot attach attributes when explicitly closing a view.
        [UnityPlatform(exclude = new[] { RuntimePlatform.WebGLPlayer })]
        public async Task ViewStartAndStopPreserveAttributes()
        {
            var sdk = DatadogSdk.Instance;
            sdk.SetTrackingConsent(TrackingConsent.Granted);
            var rum = sdk.Rum;
            var key = $"ManualView-{Guid.NewGuid():N}";
            var name = $"Named {key}";
            var attribute = $"view_{Guid.NewGuid():N}";
            try
            {
                rum.AddAttribute(attribute, "global");
                rum.StartView(key, name, new Dictionary<string, object>
                {
                    { attribute, "view" },
                    { "nested", new Dictionary<string, object> { { "enabled", true } } },
                });
                rum.StopView(key, new Dictionary<string, object> { { "finished", true } });

                var received = await MockServer.WaitForClosedView(
                    name, visit => visit.LatestView.GetAttribute<bool?>("finished") == true);
                var view = received.Result.LatestView;
                Assert.AreEqual(name, view.View.Name);
                Assert.AreEqual("view", view.Attributes[attribute].Value<string>());
                Assert.AreEqual(true, view.GetAttribute<bool?>("nested.enabled"));
            }
            finally
            {
                RumScenario.CloseView(key);
                rum.RemoveAttribute(attribute);
            }
        }

        [Test]
        [Category("integration")]
        public async Task FeatureFlagsAreScopedToViewAndGlobalAttributesCanBeRemoved()
        {
            var sdk = DatadogSdk.Instance;
            sdk.SetTrackingConsent(TrackingConsent.Granted);
            var rum = sdk.Rum;
            var firstKey = $"ViewFlags-{Guid.NewGuid():N}";
            var secondKey = $"ViewNoFlags-{Guid.NewGuid():N}";
            var attribute = $"view_{Guid.NewGuid():N}";
            string activeView = null;
            try
            {
                rum.AddAttribute(attribute, "global");
                rum.StartView(firstKey);
                activeView = firstKey;
                rum.AddFeatureFlagEvaluation("scenario_flag", "variant-a");
                rum.AddFeatureFlagEvaluation("scenario_flag", "variant-b");
                RumScenario.CloseView(firstKey);
                activeView = null;
                // Observe native view closure before mutating globals shared with its asynchronous worker.
                await MockServer.WaitForClosedView(firstKey);
                rum.RemoveAttribute(attribute);
                rum.StartView(secondKey);
                activeView = secondKey;
                RumScenario.CloseView(secondKey);
                activeView = null;

                var received = await MockServer.WaitForClosedView(secondKey);
                var first = received.Snapshot.RumVisits.Single(visit => visit.Name == firstKey).LatestView;
                var second = received.Result.LatestView;
                Assert.AreEqual(firstKey, first.View.Name);
                Assert.AreEqual(secondKey, second.View.Name);
                Assert.AreEqual("global", first.Attributes?[attribute]?.Value<string>(), $"First closed view global attribute '{attribute}'");
                Assert.AreEqual("variant-b", first.FeatureFlags?["scenario_flag"]?.Value<string>(), "First closed view feature flag");
                Assert.IsNull(second.Attributes?[attribute]);
                Assert.IsNull(second.FeatureFlags?["scenario_flag"]);
            }
            finally
            {
                if (activeView != null)
                {
                    RumScenario.CloseView(activeView);
                }
                rum.RemoveAttribute(attribute);
            }
        }
    }
}
