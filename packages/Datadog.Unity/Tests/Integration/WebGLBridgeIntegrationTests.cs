// Unless explicitly stated otherwise all files in this repository are licensed under the Apache License Version 2.0.
// This product includes software developed at Datadog (https://www.datadoghq.com/).
// Copyright 2026-Present Datadog, Inc.

#if UNITY_WEBGL
using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Datadog.Unity.Logs;
using Datadog.Unity.Rum;
using Datadog.Unity.Tests.Integration.Rum;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Datadog.Unity.Tests.Integration
{
    [UnityPlatform(include = new[] { RuntimePlatform.WebGLPlayer })]
    public class WebGLBridgeIntegrationTests : IntegrationTestBase
    {
        [Test]
        [Category("integration")]
        public async Task RumContinuesAfterJavaScriptError()
        {
            var sdk = DatadogSdk.Instance;
            var key = $"BridgeError-{Guid.NewGuid():N}";

            LogAssert.Expect(LogType.Warning,
                new Regex(@"^Datadog: Error calling DDRum_StartView: Error: Test RUM bridge failure[\s\S]*at "));
            DDTests_SetRumBridgeFailure(true);
            try
            {
                sdk.Rum.StartView("Dropped view");
            }
            finally
            {
                DDTests_SetRumBridgeFailure(false);
            }

            sdk.Rum.StartView(key, key);
            sdk.Rum.AddAction(RumUserActionType.Custom, "After JavaScript error");
            RumScenario.CloseView(key);
            var received = await MockServer.WaitForClosedView(key, visit => visit.ActionEvents.Count >= 1);
            Assert.AreEqual("After JavaScript error", received.Result.ActionEvents.Single().ActionName);
        }

        [Test]
        [Category("integration")]
        public async Task LogsContinueAfterJavaScriptError()
        {
            var sdk = DatadogSdk.Instance;
            var message = $"After JavaScript error {Guid.NewGuid():N}";
            var logger = sdk.DefaultLogger;

            LogAssert.Expect(LogType.Warning,
                new Regex(@"^Datadog: Error calling DDLogs_Log: TypeError:[\s\S]*at "));
            DDTests_SetLogsBridgeFailure(true);
            try
            {
                logger.Log(DdLogLevel.Info, "Dropped log");
            }
            finally
            {
                DDTests_SetLogsBridgeFailure(false);
            }

            logger.Log(DdLogLevel.Info, message);
            var received = await MockServer.WaitFor(
                snapshot => snapshot.Logs.Where(log => log.Message == message).ToList(),
                logs => logs.Count >= 1);
            Assert.AreEqual(1, received.Result.Count);
        }

        [Test]
        [Category("integration")]
        public async Task CollectingLoggerRemovesItsBridgeEntry()
        {
            var options = new DatadogLoggingOptions { Name = Guid.NewGuid().ToString() };
            DatadogSdk.Instance.CreateLogger(options);
            Assert.AreEqual(1, DDTests_CountLoggers(options.Name));

            // WebGL defers collection and finalization until the player loop can return.
            GC.Collect();
            await AsyncTestHelpers.WaitUntil(() => DDTests_CountLoggers(options.Name) == 0);
        }

        [DllImport("__Internal")]
        private static extern void DDTests_SetRumBridgeFailure(bool enabled);

        [DllImport("__Internal")]
        private static extern void DDTests_SetLogsBridgeFailure(bool enabled);

        [DllImport("__Internal")]
        private static extern int DDTests_CountLoggers(string name);
    }
}
#endif
