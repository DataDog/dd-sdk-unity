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
    [Category("integration")]
    public class RumResourceTypesIntegrationTests : IntegrationTestBase
    {
        private static readonly object[][] ResourceTypes =
        {
            new object[] { RumHttpMethod.Get, "GET", RumResourceType.Document, "document" },
            new object[] { RumHttpMethod.Head, "HEAD", RumResourceType.Image, "image" },
            new object[] { RumHttpMethod.Post, "POST", RumResourceType.Xhr, "xhr" },
            new object[] { RumHttpMethod.Put, "PUT", RumResourceType.Beacon, "beacon" },
            new object[] { RumHttpMethod.Delete, "DELETE", RumResourceType.Css, "css" },
            new object[] { RumHttpMethod.Patch, "PATCH", RumResourceType.Fetch, "fetch" },
            new object[] { RumHttpMethod.Get, "GET", RumResourceType.Font, "font" },
            new object[] { RumHttpMethod.Get, "GET", RumResourceType.Js, "js" },
            new object[] { RumHttpMethod.Get, "GET", RumResourceType.Media, "media" },
            new object[] { RumHttpMethod.Get, "GET", RumResourceType.Other, "other" },
            new object[] { RumHttpMethod.Get, "GET", RumResourceType.Native, "native" },
        };

        private static readonly object[][] ResourceOptions =
        {
            new object[] { null, null },
            new object[] { 404, 0L },
            new object[] { 500, 5000000000L },
        };

        private static readonly object[][] ResourceFailures =
        {
            new object[] { false, null },
            new object[] { true, null },
            new object[] { true, "at ResourceLoader.Load()\nat ResourceLoader.Send()" },
        };

        [TestCaseSource(nameof(ResourceTypes))]
        public async Task ResourcePreservesMethodTypeAttributesAndTraceContext(
            RumHttpMethod method, string expectedMethod, RumResourceType kind, string expectedKind)
        {
            var view = StartView();
            var key = $"{view}-resource";
            var url = $"https://resource-types.invalid/{view}";
            const string traceId = "1234567890abcdef1234567890abcdef";
            var rum = DatadogSdk.Instance.Rum;
            var attributes = new Dictionary<string, object>
            {
                { "resource_state", "started" },
                { "request_id", "桌面-request" },
                { "nested", new Dictionary<string, object> { { "ready", true } } },
                { "_dd.trace_id", traceId },
                { "_dd.span_id", "456" },
                { "_dd.rule_psr", 0.25f },
            };
            rum.StartResource(key, method, url, attributes);
            rum.StopResource(key, kind, 201, 8192, new()
            {
                { "resource_state", "completed" },
                { "response_id", "桌面-response" },
            });
            RumScenario.CloseView(view);

            var received = await MockServer.WaitForClosedView(view, visit => visit.ResourceEvents.Count >= 1);
            var visit = received.Result;
            Assert.That(visit.ResourceEvents, Has.Count.EqualTo(1));
            Assert.IsEmpty(visit.ErrorEvents);
            var resource = visit.ResourceEvents.Single();
            Assert.AreEqual(expectedMethod, resource.Method);
            Assert.AreEqual(expectedKind, resource.ResourceType);
            Assert.AreEqual(url, resource.Url);
            Assert.AreEqual(201, resource.StatusCode);
            Assert.AreEqual(8192, resource.Size);
            Assert.AreEqual("completed", resource.Attributes?["resource_state"]?.Value<string>());
            Assert.AreEqual("桌面-request", resource.Attributes?["request_id"]?.Value<string>());
            Assert.AreEqual("桌面-response", resource.Attributes?["response_id"]?.Value<string>());
            Assert.AreEqual(true, resource.Attributes?["nested"]?["ready"]?.Value<bool>());
#if UNITY_WEBGL
            // Browser manual resources retain the supplied trace carriers in context instead of promoting them.
            AssertRetainedTraceAttributes(resource.rumEvent, resource.Attributes, traceId, "456", 0.25);
#else
            AssertPromotedTraceAttributes(resource.rumEvent, resource.Attributes, traceId, "456", 0.25);
#endif
            Assert.IsNull(resource.Attributes?["_dd.timestamp"]);
        }

        [TestCaseSource(nameof(ResourceOptions))]
        public async Task ResourcePreservesOptionalStatusAnd64BitSize(int? status, long? size)
        {
            var view = StartView();
            var key = $"{view}-resource";
            var rum = DatadogSdk.Instance.Rum;
            var url = $"https://resource-types.invalid/{view}";
            rum.StartResource(key, RumHttpMethod.Get, url);
            rum.StopResource(key, RumResourceType.Native, status, size);
            RumScenario.CloseView(view);

            var received = await MockServer.WaitForClosedView(view, visit => visit.ResourceEvents.Count >= 1);
            Assert.IsEmpty(received.Result.ErrorEvents, "HTTP error statuses still complete a resource successfully");
            var resource = received.Result.ResourceEvents.Single().rumEvent["resource"];
            Assert.AreEqual(url, resource?["url"]?.Value<string>());
            Assert.AreEqual("GET", resource?["method"]?.Value<string>());
            Assert.AreEqual("native", resource?["type"]?.Value<string>());
            if (status.HasValue)
            {
                Assert.AreEqual(status.Value, resource?["status_code"]?.Value<int>());
            }
            else
            {
#if UNITY_IOS
                // TODO(RUM-20772): Assert native zero after the iOS unknown-status ABI is corrected.
#else
                Assert.IsNull(resource?["status_code"], "Unknown status is omitted");
#endif
            }

            if (size.HasValue)
            {
                Assert.AreEqual(size.Value, resource?["size"]?.Value<long>());
            }
            else
            {
#if UNITY_IOS
                // The iOS resource model represents an unknown size as zero.
                Assert.AreEqual(0L, resource?["size"]?.Value<long>());
#else
                Assert.IsNull(resource?["size"], "Unknown size is omitted");
#endif
            }
        }

        [TestCaseSource(nameof(ResourceFailures))]
        public async Task ResourceFailureEmitsOneNetworkError(bool useErrorInfo, string stack)
        {
            var view = StartView();
            var key = $"{view}-failed";
            var url = $"https://resource-types.invalid/{view}";
            const string traceId = "abcdef1234567890abcdef1234567890";
            var rum = DatadogSdk.Instance.Rum;
            rum.StartResource(key, RumHttpMethod.Post, url, new()
            {
                { "resource_state", "started" },
                { "request_id", "request-failed" },
                { "_dd.trace_id", traceId },
                { "_dd.span_id", "789" },
                { "_dd.rule_psr", 0.5f },
            });
            var attributes = new Dictionary<string, object> { { "resource_state", "failed" } };
            if (useErrorInfo)
            {
                rum.StopResourceWithError(key, new ErrorInfo("ResourceNetworkError", "Connection failed", stack), attributes);
            }
            else
            {
                rum.StopResourceWithError(key, "ResourceNetworkError", "Connection failed", attributes);
            }

            RumScenario.CloseView(view);
#if UNITY_WEBGL
            const int expectedResourceCount = 1;
#else
            const int expectedResourceCount = 0;
#endif
            var received = await MockServer.WaitForClosedView(view, visit =>
                visit.ErrorEvents.Count >= 1 && visit.ResourceEvents.Count >= expectedResourceCount);
            Assert.AreEqual(expectedResourceCount, received.Result.ResourceEvents.Count);
#if UNITY_WEBGL
            // The WebGL bridge completes a manual resource before emitting its separate network error.
            var failedResource = received.Result.ResourceEvents.Single();
            Assert.AreEqual(url, failedResource.Url);
            Assert.AreEqual("POST", failedResource.Method);
            Assert.AreEqual("other", failedResource.ResourceType);
            Assert.AreEqual("request-failed", failedResource.Attributes?["request_id"]?.Value<string>());
            Assert.AreEqual("failed", failedResource.Attributes?["resource_state"]?.Value<string>());
#endif
            var error = received.Result.ErrorEvents.Single();
            Assert.AreEqual("ResourceNetworkError", error.ErrorType);
            Assert.AreEqual("Connection failed", error.Message);
            Assert.AreEqual("network", error.Source);
#if UNITY_IOS
            const string expectedCategory = "Exception";
#elif UNITY_ANDROID
            var expectedCategory = string.IsNullOrEmpty(stack) ? null : "Exception";
#elif UNITY_WEBGL
            const string expectedCategory = null;
#else
            const string expectedCategory = "Network";
#endif
            var category = error.rumEvent["error"]?["category"];
            if (expectedCategory == null)
            {
                Assert.IsNull(category, "This backend does not categorize this resource failure");
            }
            else
            {
                Assert.AreEqual(expectedCategory, category?.Value<string>());
            }
            Assert.AreEqual(url, error.ResourceUrl);
            Assert.AreEqual("POST", error.ResourceMethod);
            if (stack == null)
            {
                Assert.That(error.Stack, Is.Null.Or.Empty);
            }
            else
            {
                Assert.AreEqual(stack, error.Stack);
            }

            Assert.AreEqual("request-failed", error.Attributes?["request_id"]?.Value<string>());
            Assert.AreEqual("failed", error.Attributes?["resource_state"]?.Value<string>());
#if UNITY_ANDROID || UNITY_WEBGL
            // Android resource errors and Browser manual errors retain trace carriers in custom context.
            AssertRetainedTraceAttributes(error.rumEvent, error.Attributes, traceId, "789", 0.5);
#else
            AssertPromotedTraceAttributes(error.rumEvent, error.Attributes, traceId, "789", 0.5);
#endif
            Assert.IsNull(error.Attributes?["_dd.timestamp"]);
        }

        private static void AssertPromotedTraceAttributes(JObject rumEvent, JObject attributes,
            string traceId, string spanId, double rulePsr)
        {
            Assert.AreEqual(traceId, rumEvent["_dd"]?["trace_id"]?.Value<string>());
            Assert.AreEqual(spanId, rumEvent["_dd"]?["span_id"]?.Value<string>());
            Assert.AreEqual(rulePsr, rumEvent["_dd"]?["rule_psr"]?.Value<double>());
            Assert.IsNull(attributes?["_dd.trace_id"]);
            Assert.IsNull(attributes?["_dd.span_id"]);
            Assert.IsNull(attributes?["_dd.rule_psr"]);
        }

        private static void AssertRetainedTraceAttributes(JObject rumEvent, JObject attributes,
            string traceId, string spanId, double rulePsr)
        {
            Assert.IsNull(rumEvent["_dd"]?["trace_id"]);
            Assert.IsNull(rumEvent["_dd"]?["span_id"]);
            Assert.IsNull(rumEvent["_dd"]?["rule_psr"]);
            Assert.AreEqual(traceId, attributes?["_dd.trace_id"]?.Value<string>());
            Assert.AreEqual(spanId, attributes?["_dd.span_id"]?.Value<string>());
            Assert.AreEqual(rulePsr, attributes?["_dd.rule_psr"]?.Value<double>());
        }

        private static string StartView()
        {
            var sdk = DatadogSdk.Instance;
            sdk.SetTrackingConsent(TrackingConsent.Granted);
            var view = $"ResourceTypes-{Guid.NewGuid():N}";
            sdk.Rum.StartView(view, view);
            return view;
        }
    }
}
