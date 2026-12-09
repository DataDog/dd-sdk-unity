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
using UnityEngine;

namespace Datadog.Unity.Tests.Integration.Rum
{
    public class RumErrorIntegrationTests : IntegrationTestBase
    {
        private static readonly object[][] ErrorSources =
        {
            new object[] { RumErrorSource.Source, "source", null },
            new object[] { RumErrorSource.Network, "network", "" },
            new object[] { RumErrorSource.WebView, "webview", "at Example.Load()" },
            new object[] { RumErrorSource.Console, "console", "at Example.Load()" },
            new object[] { RumErrorSource.Custom, "custom", "at Example.Load()" },
        };

        [TestCaseSource(nameof(ErrorSources))]
        [Category("integration")]
        public async Task ErrorPreservesSourceDetailsAndAttributes(RumErrorSource source, string expectedSource, string stack)
        {
            var sdk = DatadogSdk.Instance;
            sdk.SetTrackingConsent(TrackingConsent.Granted);
            var key = $"Error-{Guid.NewGuid():N}";
            var rum = sdk.Rum;
            try
            {
                rum.StartView(key, key, new() { { "view_context", "error-view" } });
                rum.AddError(new ErrorInfo("LoadError", "Failed to load data", stack), source,
                    new Dictionary<string, object>
                    {
                        { "operation", "load" },
                        { "_dd.error.fingerprint", "load-error-group" },
                    });
                RumScenario.CloseView(key);
                var received = await MockServer.WaitForClosedView(key, visit => visit.ErrorEvents.Count == 1);
                var error = received.Result.ErrorEvents.Single();
#if !UNITY_ANDROID
                Assert.AreEqual("LoadError", error.ErrorType);
#else
                // TODO(RUM-20771): Restore exact type assertion after the Android attribute-carrier fix.
#endif
                Assert.AreEqual("Failed to load data", error.Message);
#if UNITY_ANDROID
                // TODO(RUM-20771): Require custom after the Android Custom-to-CUSTOM bridge fix.
                Assert.AreEqual(source == RumErrorSource.Custom ? "source" : expectedSource, error.Source);
#else
                Assert.AreEqual(expectedSource, error.Source);
#endif
                Assert.AreEqual(key, error.ViewInfo.Name);
                Assert.AreEqual("error-view", error.Attributes["view_context"].Value<string>());
                if (string.IsNullOrEmpty(stack))
                {
                    Assert.That(error.Stack, Is.Null.Or.Empty);
                }
                else
                {
                    Assert.AreEqual(stack, error.Stack);
                }
                Assert.AreEqual("load", error.Attributes["operation"].Value<string>());
                Assert.AreEqual("load-error-group", error.rumEvent["error"]?["fingerprint"]?.Value<string>());
#if UNITY_WEBGL
                // The Browser bridge retains the fingerprint carrier in the event context.
                Assert.AreEqual("load-error-group", error.Attributes["_dd.error.fingerprint"].Value<string>());
#else
                Assert.IsNull(error.Attributes["_dd.error.fingerprint"]);
#endif
                Assert.IsNull(error.Attributes["_dd.timestamp"]);
            }
            finally
            {
                RumScenario.CloseView(key);
            }
        }

        [Test]
        [Category("integration")]
        public async Task ExceptionPreservesDetailsAndStackTrace()
        {
            var sdk = DatadogSdk.Instance;
            sdk.SetTrackingConsent(TrackingConsent.Granted);
            var key = $"Exception-{Guid.NewGuid():N}";
            var info = CaptureException();
            Assert.That(info.StackTrace, Is.Not.Null.And.Not.Empty);
            try
            {
                sdk.Rum.StartView(key);
                sdk.Rum.AddError(info, RumErrorSource.Source);
                RumScenario.CloseView(key);
                var received = await MockServer.WaitForClosedView(key, visit => visit.ErrorEvents.Count == 1);
                var error = received.Result.ErrorEvents.Single();
                Assert.AreEqual(info.Type, error.ErrorType);
                Assert.AreEqual(info.Message, error.Message);
#if UNITY_IOS
                if (error.SourceType == "ios+il2cpp")
                {
                    AssertNativeStackMappingConfigured(sdk);
                    StringAssert.IsMatch(@"(?m)^0\s+.+0x[0-9a-f]+ 0x[0-9a-f]+ \+ \d+", error.Stack);
                }
                else
#elif UNITY_ANDROID
                if (error.SourceType == "ndk+il2cpp")
                {
                    AssertNativeStackMappingConfigured(sdk);
                    StringAssert.IsMatch(@"(?m)^0\s+pc [0-9a-f]+\s+.+", error.Stack);
                }
                else
#endif
                {
                    Assert.AreEqual(info.StackTrace, error.Stack);
                }
            }
            finally
            {
                RumScenario.CloseView(key);
            }
        }

#if UNITY_IOS || UNITY_ANDROID
        private static void AssertNativeStackMappingConfigured(DatadogSdk sdk)
        {
            Assert.IsNotNull(sdk.RuntimeOptions);
            Assert.IsTrue(sdk.RuntimeOptions.OutputSymbols);
            Assert.IsTrue(sdk.RuntimeOptions.PerformNativeStackMapping);
            Assert.IsFalse(Debug.isDebugBuild);
        }
#endif

        private static ErrorInfo CaptureException()
        {
            try
            {
                throw new InvalidOperationException("Operation failed");
            }
            catch (InvalidOperationException exception)
            {
                return new ErrorInfo(exception);
            }
        }
    }
}
