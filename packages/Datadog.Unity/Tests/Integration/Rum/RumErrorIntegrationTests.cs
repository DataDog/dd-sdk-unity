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
            new object[] { RumErrorSource.Source, "source" },
            new object[] { RumErrorSource.Network, "network" },
            new object[] { RumErrorSource.WebView, "webview" },
            new object[] { RumErrorSource.Console, "console" },
            new object[] { RumErrorSource.Custom, "custom" },
        };

        private static readonly string[] ErrorStacks =
        {
            null,
            string.Empty,
            "at Example.Load()",
        };

        [TestCaseSource(nameof(ErrorSources))]
        [Category("integration")]
        public async Task ErrorPreservesSourceAndAttributes(RumErrorSource source, string expectedSource)
        {
            var sdk = DatadogSdk.Instance;
            sdk.SetTrackingConsent(TrackingConsent.Granted);
            var key = $"Error-{Guid.NewGuid():N}";
            var rum = sdk.Rum;
            try
            {
                rum.StartView(key, key, new() { { "view_context", "error-view" } });
                var attributes = new Dictionary<string, object>
                {
                    { "operation", "load" },
                    { "_dd.error.fingerprint", "load-error-group" },
                };
                rum.AddError(new ErrorInfo("LoadError", "Failed to load data"), source, attributes);
                RumScenario.CloseView(key);
                var received = await MockServer.WaitForClosedView(key, visit => visit.ErrorEvents.Count == 1);
                var error = received.Result.ErrorEvents.Single();
                Assert.IsFalse(attributes.ContainsKey("_dd.error_type"));
                Assert.AreEqual("LoadError", error.ErrorType);
                Assert.AreEqual("Failed to load data", error.Message);
                Assert.AreEqual(expectedSource, error.Source);
                Assert.AreEqual(key, error.ViewInfo.Name);
                Assert.AreEqual("error-view", error.Attributes["view_context"].Value<string>());
                Assert.AreEqual("load", error.Attributes["operation"].Value<string>());
                Assert.AreEqual("load-error-group", error.GetAttribute<string>("error.fingerprint"));
                Assert.IsNull(error.GetAttribute<JToken>("_dd.timestamp"));
            }
            finally
            {
                RumScenario.CloseView(key);
            }
        }

        [TestCaseSource(nameof(ErrorStacks))]
        [Category("integration")]
        public async Task ErrorPreservesProvidedStackTrace(string stack)
        {
            var sdk = DatadogSdk.Instance;
            sdk.SetTrackingConsent(TrackingConsent.Granted);
            var key = $"ErrorStack-{Guid.NewGuid():N}";
            try
            {
                sdk.Rum.StartView(key);
                sdk.Rum.AddError(new ErrorInfo("LoadError", "Failed to load data", stack), RumErrorSource.Source);
                RumScenario.CloseView(key);
                var received = await MockServer.WaitForClosedView(key, visit => visit.ErrorEvents.Count == 1);
                var error = received.Result.ErrorEvents.Single();
                if (string.IsNullOrEmpty(stack))
                {
                    Assert.That(error.Stack, Is.Null.Or.Empty);
                }
                else
                {
                    Assert.AreEqual(stack, error.Stack);
                }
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
                if (error.SourceType == "ios+il2cpp")
                {
                    AssertNativeStackMappingConfigured(sdk);
                    StringAssert.IsMatch(@"(?m)^0\s+.+0x[0-9a-f]+ 0x[0-9a-f]+ \+ \d+", error.Stack);
                }
                else if (error.SourceType == "ndk+il2cpp")
                {
                    AssertNativeStackMappingConfigured(sdk);
                    StringAssert.IsMatch(@"(?m)^0\s+pc [0-9a-f]+\s+.+", error.Stack);
                }
                else
                {
                    Assert.AreEqual(info.StackTrace, error.Stack);
                }
            }
            finally
            {
                RumScenario.CloseView(key);
            }
        }

        private static void AssertNativeStackMappingConfigured(DatadogSdk sdk)
        {
            Assert.IsNotNull(sdk.RuntimeOptions);
            Assert.IsTrue(sdk.RuntimeOptions.OutputSymbols);
            Assert.IsTrue(sdk.RuntimeOptions.PerformNativeStackMapping);
            Assert.IsFalse(Debug.isDebugBuild);
        }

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
