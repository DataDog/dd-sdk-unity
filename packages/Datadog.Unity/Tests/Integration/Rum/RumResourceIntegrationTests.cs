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
            var kinds = Enum.GetValues(typeof(RumResourceType)).Cast<RumResourceType>().ToArray();
            var count = Math.Max(methods.Length, kinds.Length);
            var viewKey = StartView(out var viewStartedAt);
            var rum = DatadogSdk.Instance.Rum;
            var url = $"https://resource.invalid/{viewKey}";
            const string traceId = "1234567890abcdef1234567890abcdef";
            var keys = Enumerable.Range(0, count).Select(i => $"{viewKey}-{i}").ToArray();
            var startedAt = new long[count];
            var clocks = new Stopwatch[count];
            var durationLowerBounds = new double[count];
            var durationUpperBounds = new double[count];

            try
            {
                // Distinct keys sharing a URL must keep their metadata when completed out of order.
                for (var i = 0; i < count; i++)
                {
                    startedAt[i] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                    clocks[i] = Stopwatch.StartNew();
                    rum.StartResource(keys[i], methods[i % methods.Length], url, new()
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
                foreach (var i in Enumerable.Range(0, count).Reverse())
                {
                    durationLowerBounds[i] = clocks[i].Elapsed.TotalMilliseconds - 100;
                    rum.StopResource(keys[i], kinds[i % kinds.Length], 200 + i, 121999 + i, new()
                    {
                        { "completion_reason", "response_received" },
                        { "resource_state", "completed" },
                    });
                    durationUpperBounds[i] = clocks[i].Elapsed.TotalMilliseconds + 100;
                }

                RumScenario.CloseView(viewKey);
                var received = await MockServer.WaitForClosedView(viewKey,
                    value => value.ResourceEvents.Count >= count);
                var visit = received.Result;
                Assert.AreEqual(count, visit.ResourceEvents.Count);
                Assert.IsEmpty(visit.ErrorEvents);
                var clockOffset = GetClockOffset(visit, viewStartedAt);

                for (var i = 0; i < count; i++)
                {
                    var resource = visit.ResourceEvents.Single(value => value.Attributes?["resource_index"]?.Value<int>() == i);
                    var method = methods[i % methods.Length];
                    var expectedMethod = method == unknownMethod ? "GET" : method.ToString().ToUpperInvariant();
                    Assert.AreEqual(url, resource.Url);
                    Assert.AreEqual(expectedMethod, resource.Method, $"HTTP method {method}");
                    Assert.AreEqual(kinds[i % kinds.Length].ToString().ToLowerInvariant(), resource.ResourceType);
                    Assert.AreEqual(200 + i, resource.StatusCode);
                    Assert.AreEqual(121999 + i, resource.Size);
                    Assert.That(resource.Date, Is.EqualTo(startedAt[i] + clockOffset).Within(100));
                    Assert.Greater(resource.Duration, (long)int.MaxValue);
                    Assert.That(
                        resource.Duration / 1000000.0,
                        Is.InRange(durationLowerBounds[i], durationUpperBounds[i]),
                        "Resource duration is in nanoseconds");
                    AssertAttributes(resource, "completed", "response_received");

                    AssertTraceAttributes(resource, traceId, (456 + i).ToString(), 0.5);
                    Assert.IsNull(resource.GetAttribute<JToken>("_dd.timestamp"));
                }
            }
            finally
            {
                RumScenario.CloseView(viewKey);
            }
        }

        [Test]
        [Category("integration")]
        public async Task StopResourcePreservesStatusAndSize()
        {
            var options = new (int? Status, long? Size)[]
            {
                (null, null),
                (404, 0L),
                (500, 5000000000L),
            };
            var viewKey = StartView(out _);
            var rum = DatadogSdk.Instance.Rum;
            try
            {
                for (var i = 0; i < options.Length; i++)
                {
                    var key = $"{viewKey}-options-{i}";
                    rum.StartResource(key, RumHttpMethod.Get, $"https://resource.invalid/{key}");
                    if (!options[i].Status.HasValue && !options[i].Size.HasValue)
                    {
                        rum.StopResource(key, RumResourceType.Image);
                    }
                    else
                    {
                        rum.StopResource(key, RumResourceType.Image, options[i].Status, options[i].Size);
                    }
                }

                RumScenario.CloseView(viewKey);
                var received = await MockServer.WaitForClosedView(viewKey,
                    value => value.ResourceEvents.Count >= options.Length);
                Assert.AreEqual(options.Length, received.Result.ResourceEvents.Count);
                Assert.IsEmpty(received.Result.ErrorEvents, "HTTP error statuses still complete a resource successfully");

                for (var i = 0; i < options.Length; i++)
                {
                    var url = $"https://resource.invalid/{viewKey}-options-{i}";
                    var resource = received.Result.ResourceEvents.Single(value => value.Url == url).rumEvent["resource"];
                    if (options[i].Status.HasValue)
                    {
                        Assert.AreEqual(options[i].Status.Value, resource["status_code"]?.Value<int>());
                    }
                    else
                    {
#if UNITY_IOS
                        // The iOS SDK represents omitted status and size as zero.
                        Assert.That(resource["status_code"]?.Value<long>(), Is.EqualTo(0L));
#else
                        Assert.That(resource["status_code"], Is.Null);
#endif
                    }

                    if (options[i].Size.HasValue)
                    {
                        Assert.AreEqual(options[i].Size.Value, resource["size"]?.Value<long>());
                    }
                    else
                    {
#if UNITY_IOS
                        Assert.That(resource["size"]?.Value<long>(), Is.EqualTo(0L));
#else
                        Assert.That(resource["size"], Is.Null);
#endif
                    }
                }
            }
            finally
            {
                RumScenario.CloseView(viewKey);
            }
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
            const string traceId = "abcdef1234567890abcdef1234567890";
            rum.StartResource(key, RumHttpMethod.Post, url, new()
            {
                { "request_id", "request-123" },
                { "resource_state", "loading" },
                { "_dd.trace_id", traceId },
                { "_dd.span_id", "789" },
                { "_dd.rule_psr", 0.5f },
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
#if UNITY_STANDALONE && !UNITY_EDITOR
            // Verify exception categorization independently of the network source.
            Assert.AreEqual("Exception", error.GetAttribute<string>("error.category"));
#endif
            AssertTraceAttributes(error, traceId, "789", 0.5);
            Assert.IsNull(error.GetAttribute<JToken>("_dd.timestamp"));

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

        private static void AssertTraceAttributes(RumEventDecoder value, string traceId, string spanId, double rulePsr)
        {
            Assert.AreEqual(traceId, value.GetAttribute<string>("_dd.trace_id"));
            Assert.AreEqual(spanId, value.GetAttribute<string>("_dd.span_id"));
            Assert.AreEqual(rulePsr, value.GetAttribute<double?>("_dd.rule_psr"));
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
