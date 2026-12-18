// Unless explicitly stated otherwise all files in this repository are licensed under the Apache License Version 2.0.
// This product includes software developed at Datadog (https://www.datadoghq.com/).
// Copyright 2023-Present Datadog, Inc.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Datadog.Unity.Rum;
using Datadog.Unity.Tests.Integration.Rum.Decoders;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace Datadog.Unity.Tests.Integration.Rum
{
    public class RumActionIntegrationTests : IntegrationTestBase
    {
        private static readonly object[][] ActionTypes =
        {
            new object[] { RumUserActionType.Tap, "tap" },
            new object[] { RumUserActionType.Click, "click" },
            new object[] { RumUserActionType.Scroll, "scroll" },
            new object[] { RumUserActionType.Swipe, "swipe" },
            new object[] { RumUserActionType.Custom, "custom" },
        };

        [TestCaseSource(nameof(ActionTypes))]
        [Category("integration")]
        public async Task DiscreteActionsPreserveTypeAndContext(RumUserActionType type, string expectedType)
        {
            var sdk = DatadogSdk.Instance;
            sdk.SetTrackingConsent(TrackingConsent.Granted);
            var rum = sdk.Rum;
            var key = $"DiscreteAction-{Guid.NewGuid():N}";
            var globalAttribute = $"action_{Guid.NewGuid():N}";
            var name = $"Discrete {expectedType} 🎮";
            try
            {
                rum.AddAttribute(globalAttribute, "global");
                rum.StartView(key, key, new() { { "view_context", "scenario view" } });
                rum.AddAction(type, name, new()
                {
                    { "action_id", "download-123" },
                    { "action_context", new Dictionary<string, object> { { "completed", true } } },
                });
                RumScenario.CloseView(key);

                var received = await MockServer.WaitForClosedView(key, visit => visit.ActionEvents.Count >= 1);
                var action = received.Result.ActionEvents.Single();
                AssertAction(action, expectedType, name, key);
                Assert.AreEqual("download-123", action.Attributes["action_id"].Value<string>());
                Assert.AreEqual("global", action.Attributes[globalAttribute].Value<string>());
                Assert.AreEqual("scenario view", action.Attributes["view_context"].Value<string>());
                Assert.AreEqual(true, action.GetAttribute<bool?>("action_context.completed"));
            }
            finally
            {
                RumScenario.CloseView(key);
                rum.RemoveAttribute(globalAttribute);
            }
        }

        [TestCaseSource(nameof(ActionTypes))]
        [Category("integration")]
        public async Task ContinuousActionsMergeStopAttributes(RumUserActionType type, string expectedType)
        {
            var sdk = DatadogSdk.Instance;
            sdk.SetTrackingConsent(TrackingConsent.Granted);
            var rum = sdk.Rum;
            var key = $"ContinuousAction-{Guid.NewGuid():N}";
            var name = $"Continuous {expectedType}";
            try
            {
                rum.StartView(key);
                rum.StartAction(type, name, new()
                {
                    { "start_value", 42 },
                    { "state", "active" },
                });
                rum.StopAction(type, name, new()
                {
                    { "stop_value", true },
                    { "state", "completed" },
                });
                RumScenario.CloseView(key);

                var received = await MockServer.WaitForClosedView(key, visit => visit.ActionEvents.Count >= 1);
                var action = received.Result.ActionEvents.Single();
                AssertAction(action, expectedType, name, key);
                Assert.AreEqual(42, action.Attributes["start_value"].Value<int>());
                Assert.AreEqual(true, action.Attributes["stop_value"].Value<bool>());
                Assert.AreEqual("completed", action.Attributes["state"].Value<string>());
            }
            finally
            {
                RumScenario.CloseView(key);
            }
        }

        [Test]
        [Category("integration")]
        public async Task ActionWithoutAttributesInheritsGlobalContext()
        {
            var sdk = DatadogSdk.Instance;
            sdk.SetTrackingConsent(TrackingConsent.Granted);
            var rum = sdk.Rum;
            var key = $"ActionWithoutAttributes-{Guid.NewGuid():N}";
            var globalAttribute = $"action_{Guid.NewGuid():N}";
            const string name = "Action without attributes";
            try
            {
                rum.AddAttribute(globalAttribute, 1);
                rum.StartView(key, key);
                rum.AddAction(RumUserActionType.Tap, name);
                RumScenario.CloseView(key);

                var received = await MockServer.WaitForClosedView(key, visit => visit.ActionEvents.Count >= 1);
                var action = received.Result.ActionEvents.Single();
                AssertAction(action, "tap", name, key);
                Assert.AreEqual(1, action.Attributes[globalAttribute].Value<int>());
            }
            finally
            {
                RumScenario.CloseView(key);
                rum.RemoveAttribute(globalAttribute);
            }
        }

        private static void AssertAction(RumActionEventDecoder action, string type, string name, string viewName)
        {
            Assert.AreEqual(type, action.ActionType);
            Assert.AreEqual(name, action.ActionName);
            Assert.AreEqual(viewName, action.ViewInfo.Name);
            Assert.AreEqual(UnityEngine.Application.version, action.ddtags["version"]);
            Assert.AreEqual(DatadogSdk.SdkVersion, action.ddtags["sdk_version"]);
            Assert.IsNull(action.GetAttribute<JToken>("_dd.timestamp"));
        }
    }
}
