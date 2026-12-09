// Unless explicitly stated otherwise all files in this repository are licensed under the Apache License Version 2.0.
// This product includes software developed at Datadog (https://www.datadoghq.com/).
// Copyright 2026-Present Datadog, Inc.

using System;
using System.Linq;
using System.Threading.Tasks;
using Datadog.Unity.Tests.Integration.Logs;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Datadog.Unity.Tests.Integration
{
    public class CoreIntegrationTests : IntegrationTestBase
    {
        private static readonly object[][] ConsentStates =
        {
            new object[] { TrackingConsent.Pending },
            new object[] { TrackingConsent.NotGranted },
        };

        [TestCaseSource(nameof(ConsentStates))]
        [Category("integration")]
        public async Task ConsentControlsUploadAndRetention(TrackingConsent consent)
        {
#if UNITY_WEBGL
            // Browser consent has no Pending state and treats it as NotGranted.
            const bool canRetainPendingLogs = false;
#else
            const bool canRetainPendingLogs = true;
#endif
            var retainsLogs = consent == TrackingConsent.Pending && canRetainPendingLogs;
            var sdk = DatadogSdk.Instance;
            var prefix = $"Consent-{Guid.NewGuid():N}";
            var logger = sdk.CreateLogger(new() { Name = "consent" });
            try
            {
                sdk.SetTrackingConsent(consent);
                logger.Info($"{prefix}-before-grant");
                // Small C++ batches need 3.15s to become eligible; Frequent uploads may back off another 5s.
                var observationWindow = TimeSpan.FromSeconds(retainsLogs ? 12 : 2);
                await MockServer.ExpectNoneFor<LogDecoder>(
                    select: snapshot => snapshot.Logs.Where(log => log.Message.StartsWith(prefix)).ToList(),
                    duration: observationWindow);

                sdk.SetTrackingConsent(TrackingConsent.Granted);
                logger.Info($"{prefix}-after-grant");
                var received = await MockServer.WaitFor(
                    select: snapshot => snapshot.Logs.Where(log => log.Message.StartsWith(prefix)).ToList(),
                    until: logs => logs.Any(log => log.Message == $"{prefix}-after-grant")
                        && (!retainsLogs || logs.Any(log => log.Message == $"{prefix}-before-grant")));
                Assert.AreEqual(retainsLogs ? 2 : 1, received.Result.Count);
                Assert.AreEqual(retainsLogs, received.Result.Any(log => log.Message == $"{prefix}-before-grant"));
            }
            finally
            {
                sdk.SetTrackingConsent(TrackingConsent.Granted);
            }
        }

        [Test]
        [Category("integration")]
        [UnityPlatform(exclude = new[] { RuntimePlatform.WebGLPlayer })]
        public async Task ConcurrentUserUpdatesProduceCompleteUserSnapshots()
        {
            var sdk = DatadogSdk.Instance;
            sdk.SetTrackingConsent(TrackingConsent.Granted);
            sdk.ClearUserInfo();
            var prefix = $"UserSnapshots-{Guid.NewGuid():N}";
            var logger = sdk.CreateLogger(new() { Name = "user-snapshots" });
            const int workerCount = 2;
            const int messagesPerWorker = 8;
            try
            {
                await Task.WhenAll(Enumerable.Range(0, workerCount).Select(worker => Task.Run(() =>
                {
                    for (var index = 0; index < messagesPerWorker; index++)
                    {
                        sdk.SetUserInfo($"test-user-{worker}", $"Test User {worker}", $"user{worker}@example.com",
                            new() { { "owner", worker } });
                        logger.Info($"{prefix}-{worker}-{index}");
                    }
                })));
                sdk.ClearUserInfo();
                logger.Info($"{prefix}-cleared");

                var received = await MockServer.WaitFor(
                    select: snapshot => snapshot.Logs.Where(log => log.Message.StartsWith(prefix)).ToList(),
                    until: logs => logs.Count >= workerCount * messagesPerWorker + 1);
                Assert.AreEqual(workerCount * messagesPerWorker + 1, received.Result.Count);
                Assert.AreEqual(received.Result.Count, received.Result.Select(log => log.Message).Distinct().Count());
                foreach (var log in received.Result)
                {
                    var actual = JObject.FromObject(log.UserExtraInfo);
                    if (log.Message == $"{prefix}-cleared")
                    {
                        Assert.IsNull(UserInfoTestHelpers.GetUserMismatch(new JObject(), actual, log.Message));
                        continue;
                    }

                    var owner = actual.Value<int>("owner");
                    Assert.That(owner, Is.InRange(0, workerCount - 1));
                    var expected = new JObject
                    {
                        { "id", $"test-user-{owner}" },
                        { "name", $"Test User {owner}" },
                        { "email", $"user{owner}@example.com" },
                        { "owner", owner },
                    };
                    Assert.IsNull(UserInfoTestHelpers.GetUserMismatch(expected, actual, log.Message));
                }
            }
            finally
            {
                sdk.ClearUserInfo();
            }
        }
    }
}
