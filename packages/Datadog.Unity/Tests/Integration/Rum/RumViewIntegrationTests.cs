// Unless explicitly stated otherwise all files in this repository are licensed under the Apache License Version 2.0.
// This product includes software developed at Datadog (https://www.datadoghq.com/).
// Copyright 2026-Present Datadog, Inc.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Datadog.Unity.Tests.Integration.Rum.Decoders;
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

                var received = await MockServer.WaitFor(
                    select: snapshot => snapshot.RumEvents.OfType<RumViewEventDecoder>()
                        .FirstOrDefault(view => view.View.Name == name && !view.View.IsActive
                            && view.Attributes?["finished"]?.Value<bool>() == true),
                    until: view => view != null);
                var view = received.Result;
                Assert.AreEqual(name, view.View.Name);
                Assert.AreEqual("view", view.Attributes[attribute].Value<string>());
                Assert.AreEqual(true, view.Attributes["nested"]["enabled"].Value<bool>());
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

                var received = await MockServer.WaitFor(
                    select: snapshot => snapshot.RumEvents.OfType<RumViewEventDecoder>()
                        .Where(view => !view.View.IsActive
                            && (view.View.Name == firstKey || view.View.Name == secondKey)).ToList(),
                    until: views => views.Any(view => view.View.Name == firstKey)
                        && views.Any(view => view.View.Name == secondKey));
                var first = received.Result.Where(view => view.View.Name == firstKey)
                    .OrderBy(view => RumEventDecoder.jsonGetProp<long>(view.rumEvent, "_dd.document_version")).Last();
                var second = received.Result.Where(view => view.View.Name == secondKey)
                    .OrderBy(view => RumEventDecoder.jsonGetProp<long>(view.rumEvent, "_dd.document_version")).Last();
                Assert.AreEqual(firstKey, first.View.Name);
                Assert.AreEqual(secondKey, second.View.Name);
                Assert.IsNotNull(first.Attributes?[attribute], $"First closed view lost global attribute '{attribute}': {first.rumEvent}");
                Assert.AreEqual("global", first.Attributes[attribute].Value<string>(), first.rumEvent.ToString());
                Assert.IsNotNull(first.FeatureFlags?["scenario_flag"], $"First closed view lost feature flag: {first.rumEvent}");
                Assert.AreEqual("variant-b", first.FeatureFlags["scenario_flag"].Value<string>(), first.rumEvent.ToString());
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
