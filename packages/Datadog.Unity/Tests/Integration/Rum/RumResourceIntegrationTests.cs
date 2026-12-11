// Unless explicitly stated otherwise all files in this repository are licensed under the Apache License Version 2.0.
// This product includes software developed at Datadog (https://www.datadoghq.com/).
// Copyright 2023-Present Datadog, Inc.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Datadog.Unity.Rum;
using Datadog.Unity.Tests.Integration.Rum.Decoders;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Datadog.Unity.Tests.Integration.Rum
{
    public class RumResourceIntegrationTests : IntegrationTestBase
    {
        private static readonly string[] ResourceErrorStacks =
        {
            null,
            string.Empty,
            "at ResourceLoader.Load()\nat ResourceLoader.Send()",
        };

        [Test]
        [Category("integration")]
        public async Task StartAndStopResource()
        {
            var unknownMethod = (RumHttpMethod)int.MaxValue;
            var methods = Enum.GetValues(typeof(RumHttpMethod)).Cast<RumHttpMethod>()
                .Append(unknownMethod).ToArray();
            var viewKey = StartView(out var viewStartedAt);
            var rum = DatadogSdk.Instance.Rum;
            var url = $"https://resource.invalid/{viewKey}";
            const string traceId = "1234567890abcdef1234567890abcdef";
            var keys = Enumerable.Range(0, methods.Length).Select(i => $"{viewKey}-{i}").ToArray();
            var startedAt = new long[methods.Length];
            var clocks = new Stopwatch[methods.Length];
            var durationLowerBounds = new double[methods.Length];
            var durationUpperBounds = new double[methods.Length];

            try
            {
                // Distinct keys sharing a URL must keep their metadata when completed out of order.
                for (var i = 0; i < methods.Length; i++)
                {
                    startedAt[i] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                    clocks[i] = Stopwatch.StartNew();
                    rum.StartResource(keys[i], methods[i], url, new()
                    {
                        { "resource_index", i },
                        { "request_id", "request-123" },
                        { "resource_state", "loading" },
                        { "_dd.trace_id", traceId },
                        { "_dd.span_id", (456 + i).ToString() },
                        { "_dd.rule_psr", 0.5f },
                    });
                }

                // Nanosecond durations must also survive beyond the Int32 limit of about 2.15 seconds.
                await AsyncTestHelpers.Delay(TimeSpan.FromSeconds(2.2));
                foreach (var i in Enumerable.Range(0, methods.Length).Reverse())
                {
                    durationLowerBounds[i] = clocks[i].Elapsed.TotalMilliseconds - 100;
                    rum.StopResource(keys[i], RumResourceType.Image, 200 + i, 121999 + i, new()
                    {
                        { "completion_reason", "response_received" },
                        { "resource_state", "completed" },
                    });
                    durationUpperBounds[i] = clocks[i].Elapsed.TotalMilliseconds + 100;
                }

                RumScenario.CloseView(viewKey);
                var received = await MockServer.WaitForClosedView(viewKey,
                    value => value.ResourceEvents.Count >= methods.Length);
                var visit = received.Result;
                Assert.AreEqual(methods.Length, visit.ResourceEvents.Count);
                Assert.IsEmpty(visit.ErrorEvents);
                var clockOffset = GetClockOffset(visit, viewStartedAt);

                for (var i = 0; i < methods.Length; i++)
                {
                    var resource = visit.ResourceEvents.Single(value => value.Attributes?["resource_index"]?.Value<int>() == i);
                    var expectedMethod = methods[i] == unknownMethod ? "GET" : methods[i].ToString().ToUpperInvariant();
                    Assert.AreEqual(url, resource.Url);
                    Assert.AreEqual(expectedMethod, resource.Method, $"HTTP method {methods[i]}");
                    Assert.AreEqual("image", resource.ResourceType);
                    Assert.AreEqual(200 + i, resource.StatusCode);
                    Assert.AreEqual(121999 + i, resource.Size);
                    Assert.That(resource.Date, Is.EqualTo(startedAt[i] + clockOffset).Within(100));
                    Assert.Greater(resource.Duration, (long)int.MaxValue);
                    Assert.That(
                        resource.Duration / 1000000.0,
                        Is.InRange(durationLowerBounds[i], durationUpperBounds[i]),
                        "Resource duration is in nanoseconds");
                    AssertAttributes(resource, "completed", "response_received");

                    // TODO: Follow up with Browser SDK and remove this gate when manual trace attributes are promoted.
#if !UNITY_WEBGL
                    Assert.AreEqual(traceId, resource.TraceId);
                    Assert.AreEqual((456 + i).ToString(), resource.SpanId);
                    Assert.AreEqual(0.5, resource.rumEvent["_dd"]?["rule_psr"]?.Value<double>());
                    Assert.IsNull(resource.Attributes["_dd.trace_id"], "Trace metadata belongs in _dd, not context");
                    Assert.IsNull(resource.Attributes["_dd.span_id"]);
                    Assert.IsNull(resource.Attributes["_dd.rule_psr"]);
#endif
                }

                // Allow a subsequent Browser SDK batch to expose late duplicates or errors.
                await MockServer.ExpectNoneFor(
                    snapshot => snapshot.RumVisits.Where(value => value.Name == viewKey)
                        .SelectMany(value => value.ResourceEvents.Skip(methods.Length).Cast<RumEventDecoder>()
                            .Concat(value.ErrorEvents)).ToList(),
                    TimeSpan.FromSeconds(35));
            }
            finally
            {
                RumScenario.CloseView(viewKey);
            }
        }

        [Test]
        [Category("integration")]
        public async Task StopResourceWithOmittedStatusAndSize()
        {
            var viewKey = StartView(out _);
            var rum = DatadogSdk.Instance.Rum;
            var key = $"{viewKey}-optional-status";
            var url = $"https://resource.invalid/{key}";
            rum.StartResource(key, RumHttpMethod.Get, url);
            rum.StopResource(key, RumResourceType.Image);

            RumScenario.CloseView(viewKey);
            var received = await MockServer.WaitForClosedView(viewKey, value => value.ResourceEvents.Count >= 1);
            var resource = received.Result.ResourceEvents.Single(value => value.Url == url).rumEvent["resource"];

#if UNITY_IOS
            // The iOS SDK turns the bridge's nil status and size into zero when it builds the event.
            Assert.That(resource["status_code"]?.Value<long>(), Is.EqualTo(0L));
            Assert.That(resource["size"]?.Value<long>(), Is.EqualTo(0L));
#else
            // The Android, Browser, and C++ SDKs omit these fields when no values are supplied.
            Assert.That(resource["status_code"], Is.Null);
            Assert.That(resource["size"], Is.Null);
#endif
        }

        [Test]
        [Category("integration")]
        public async Task StopResourceWithError()
        {
            var errorInfo = new ErrorInfo("ResourceLoadError", "Resource request failed");
            var error = await AssertResourceError(errorInfo, (key, attributes) =>
                DatadogSdk.Instance.Rum.StopResourceWithError(key, errorInfo.Type, errorInfo.Message, attributes));
            Assert.That(error.Stack, Is.Null.Or.Empty);
        }

        [TestCaseSource(nameof(ResourceErrorStacks))]
        [Category("integration")]
        public async Task StopResourceWithErrorInfo(string stackTrace)
        {
            var errorInfo = new ErrorInfo("ResourceLoadError", "Resource request failed", stackTrace);
            var error = await AssertResourceError(errorInfo, (key, attributes) =>
                DatadogSdk.Instance.Rum.StopResourceWithError(key, errorInfo, attributes));
            if (string.IsNullOrEmpty(stackTrace))
            {
                Assert.That(error.Stack, Is.Null.Or.Empty);
            }
            else
            {
                Assert.AreEqual(stackTrace, error.Stack);
            }
        }

        [Test]
        [Category("integration")]
        public async Task StopResourceWithExceptionPreservesManagedStackTrace()
        {
            var errorInfo = CreateResourceException();
            Assert.That(errorInfo.StackTrace, Is.Not.Null.And.Not.Empty);
            var error = await AssertResourceError(errorInfo, (key, attributes) =>
                DatadogSdk.Instance.Rum.StopResourceWithError(key, errorInfo, attributes));
            Assert.AreEqual(errorInfo.StackTrace, error.Stack);
        }

        private async Task<RumErrorEventDecoder> AssertResourceError(ErrorInfo errorInfo, Action<string, Dictionary<string, object>> stopResource)
        {
            var viewKey = StartView(out var viewStartedAt);
            var rum = DatadogSdk.Instance.Rum;
            var key = $"{viewKey}-failed";
            var url = $"https://resource.invalid/{viewKey}";
            rum.StartResource(key, RumHttpMethod.Post, url, new()
            {
                { "request_id", "request-123" },
                { "resource_state", "loading" },
            });

            // Keep request start outside the failure timestamp tolerance.
            await AsyncTestHelpers.Delay(TimeSpan.FromSeconds(0.25));

            var stoppedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            stopResource(key, new Dictionary<string, object>()
            {
                { "completion_reason", "network_error" },
                { "resource_state", "failed" },
            });

#if UNITY_WEBGL
            const int resourceCount = 1;
#else
            const int resourceCount = 0;
#endif
            RumScenario.CloseView(viewKey);
            var received = await MockServer.WaitForClosedView(
                viewKey,
                value => value.ResourceEvents.Count >= resourceCount && value.ErrorEvents.Count >= 1);
            var visit = received.Result;
            Assert.AreEqual(1, visit.ErrorEvents.Count);
            Assert.AreEqual(resourceCount, visit.ResourceEvents.Count);
#if UNITY_WEBGL
            var resource = visit.ResourceEvents.Single();
            Assert.AreEqual(url, resource.Url);
            Assert.AreEqual("POST", resource.Method);
            Assert.AreEqual("other", resource.ResourceType);
            AssertAttributes(resource, "failed", "network_error");
#endif

            var error = visit.ErrorEvents.Single();
            Assert.AreEqual(url, error.ResourceUrl);
            Assert.AreEqual("POST", error.ResourceMethod);
            Assert.AreEqual("network", error.Source);
            Assert.AreEqual(errorInfo.Type, error.ErrorType);
            Assert.AreEqual(errorInfo.Message, error.Message);

            var clockOffset = GetClockOffset(visit, viewStartedAt);
            Assert.That(error.Date, Is.EqualTo(stoppedAt + clockOffset).Within(100));
            AssertAttributes(error, "failed", "network_error");
            return error;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static ErrorInfo CreateResourceException()
        {
            try
            {
                throw new InvalidOperationException("Resource request failed");
            }
            catch (InvalidOperationException exception)
            {
                return new ErrorInfo(exception);
            }
        }

        private static string StartView(out long startedAt)
        {
            var sdk = DatadogSdk.Instance;
            sdk.SetTrackingConsent(TrackingConsent.Granted);
            Assert.IsNotNull(sdk.Rum, "RUM must be initialized before running resource scenarios");
            var key = $"ManualResource-{Guid.NewGuid():N}";
            startedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            sdk.Rum.StartView(key, key);
            return key;
        }

        private static long GetClockOffset(RumViewVisit visit, long viewStartedAt)
        {
            // Native SDKs cache a clock offset for the view. Estimate it from the SDK's
            // view date and our local StartView timestamp, then reuse it for events in that view.
            return visit.ViewEvents.First().Date - viewStartedAt;
        }

        private static void AssertAttributes(RumEventDecoder value, string expectedState, string expectedReason)
        {
            Assert.IsNotNull(value.Attributes);
            Assert.AreEqual("request-123", value.Attributes["request_id"]?.Value<string>());
            Assert.AreEqual(expectedReason, value.Attributes["completion_reason"]?.Value<string>());
            Assert.AreEqual(expectedState, value.Attributes["resource_state"]?.Value<string>(), "Stop attributes override start attributes");
        }
    }
}
