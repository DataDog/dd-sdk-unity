// Unless explicitly stated otherwise all files in this repository are licensed under the Apache License Version 2.0.
// This product includes software developed at Datadog (https://www.datadoghq.com/).
// Copyright 2026-Present Datadog, Inc.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Datadog.Unity.Rum;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace Datadog.Unity.Tests.Integration.Rum
{
    public class RumActionTypesIntegrationTests : IntegrationTestBase
    {
        private static readonly object[][] ActionTypes =
        {
            new object[] { RumUserActionType.Tap, "tap" },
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
                    { "action_context", new Dictionary<string, object> { { "completed", true } } },
                });
                RumScenario.CloseView(key);

                var received = await MockServer.WaitForClosedView(key, visit => visit.ActionEvents.Count >= 1);
                var action = received.Result.ActionEvents.Single();
                Assert.AreEqual(expectedType, action.ActionType);
                Assert.AreEqual(name, action.ActionName);
                Assert.AreEqual(key, action.ViewInfo.Name);
                Assert.AreEqual("global", action.Attributes[globalAttribute].Value<string>());
                Assert.AreEqual("scenario view", action.Attributes["view_context"].Value<string>());
                Assert.AreEqual(true, action.Attributes["action_context"]["completed"].Value<bool>());
                Assert.IsNull(action.Attributes["_dd.timestamp"]);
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
                Assert.AreEqual(expectedType, action.ActionType);
                Assert.AreEqual(name, action.ActionName);
                Assert.AreEqual(key, action.ViewInfo.Name);
                Assert.AreEqual(42, action.Attributes["start_value"].Value<int>());
                Assert.AreEqual(true, action.Attributes["stop_value"].Value<bool>());
                Assert.AreEqual("completed", action.Attributes["state"].Value<string>());
                Assert.IsNull(action.Attributes["_dd.timestamp"]);
            }
            finally
            {
                RumScenario.CloseView(key);
            }
        }
    }
}
