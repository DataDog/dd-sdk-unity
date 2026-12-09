// Unless explicitly stated otherwise all files in this repository are licensed under the Apache License Version 2.0.
// This product includes software developed at Datadog (https://www.datadoghq.com/).
// Copyright 2023-Present Datadog, Inc.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Datadog.Unity.Logs;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Datadog.Unity.Tests.Integration.Logs
{
    public class LoggingIntegrationTests : IntegrationTestBase
    {
        [Test]
        [Category("integration")]
        public async Task LoggingIntegrationScenario()
        {
            await AsyncTestHelpers.WaitFor(new MonoBehaviourTest<TestLoggingMonoBehavior>());

            var received = await MockServer.WaitFor(select: snapshot => snapshot.Logs, until: values => values.Count >= 6);
            var logs = received.Result;

            foreach (var log in received.Snapshot.Endpoints)
            {
                foreach (var request in log.Requests)
                {
                    Assert.AreEqual("unity", request.QueryParameters["ddsource"]);
                }
            }

            Assert.AreEqual(6, logs.Count);

            foreach (var log in logs)
            {
                Assert.AreEqual(DatadogSdk.SdkVersion, log.SdkVersion);
            }

            var debugLog = logs[0];
            Assert.AreEqual("debug", debugLog.Status);
            Assert.AreEqual("debug message", debugLog.Message);
            Assert.AreEqual("string value", (string)debugLog.RawJson["logger-attribute1"]);
            Assert.AreEqual(1000, (long)debugLog.RawJson["logger-attribute2"]);
            Assert.IsFalse(debugLog.RawJson.ContainsKey("global-attribute-1"));
            Assert.IsFalse(debugLog.RawJson.ContainsKey("global-attribute-2"));
#if !UNITY_WEBGL
            // The WebGL logger bridge does not apply per-logger service overrides.
            Assert.AreEqual("logging.service", debugLog.ServiceName);
#endif
            Assert.Contains("tag1:tag-value", debugLog.Tags);
            Assert.Contains("tag1:second-value", debugLog.Tags);
            Assert.Contains("my-tag", debugLog.Tags);
            Assert.AreEqual("not_silent_logger", debugLog.LoggerName);
            Assert.AreEqual("string", debugLog.RawJson["stringAttribute"]);

            var infoLog = logs[1];
            Assert.AreEqual("info", infoLog.Status);
            Assert.AreEqual("info message", infoLog.Message);
#if !UNITY_WEBGL
            Assert.AreEqual("logging.service", infoLog.ServiceName);
#endif
            Assert.Contains("tag1:tag-value", infoLog.Tags);
            Assert.Contains("tag1:second-value", debugLog.Tags);
            CollectionAssert.DoesNotContain(infoLog.Tags, "my-tag");
            Assert.AreEqual("string value", (string)infoLog.RawJson["logger-attribute1"]);
            Assert.AreEqual("value-1", (string)infoLog.RawJson["global-attribute-1"]);
            Assert.AreEqual(1255, (long)infoLog.RawJson["global-attribute-2"]);
            Assert.AreEqual(1000, (long)infoLog.RawJson["logger-attribute2"]);
            var nestedAttribute = infoLog.RawJson["nestedAttribute"] as JObject;
            Assert.AreEqual("test", (string)nestedAttribute["internal"]);
            Assert.AreEqual(true, (bool)nestedAttribute["isValid"]);

            var warnLog = logs[2];
            Assert.AreEqual("warn", warnLog.Status);
            Assert.AreEqual("warn message", warnLog.Message);
#if !UNITY_WEBGL
            Assert.AreEqual("logging.service", warnLog.ServiceName);
#endif
            Assert.Contains("tag1:tag-value", warnLog.Tags);
            Assert.Contains("tag1:second-value", debugLog.Tags);
            CollectionAssert.DoesNotContain(warnLog.Tags, "my-tag");
            Assert.AreEqual("string value", (string)warnLog.RawJson["logger-attribute1"]);
            Assert.AreEqual("value-1", (string)infoLog.RawJson["global-attribute-1"]);
            Assert.AreEqual(1255, (long)infoLog.RawJson["global-attribute-2"]);
            Assert.AreEqual(1000, (long)warnLog.RawJson["logger-attribute2"]);
            Assert.AreEqual(10.34, (double)warnLog.RawJson["doubleAttribute"]);

            var errorLog = logs[3];
            Assert.AreEqual("error", errorLog.Status);
            Assert.AreEqual("error message", errorLog.Message);
#if !UNITY_WEBGL
            Assert.AreEqual("logging.service", errorLog.ServiceName);
#endif
            CollectionAssert.DoesNotContain(errorLog.Tags, "tag1:tag-value");
            CollectionAssert.DoesNotContain(errorLog.Tags, "tag1:second-value");
            CollectionAssert.DoesNotContain(errorLog.Tags, "my-tag");
            Assert.IsFalse(errorLog.RawJson.ContainsKey("logger-attribute1"));
            Assert.AreEqual(1000, (long)errorLog.RawJson["logger-attribute2"]);
            Assert.AreEqual("value-1", (string)infoLog.RawJson["global-attribute-1"]);
            Assert.IsFalse(errorLog.RawJson.ContainsKey("global-attribute-2"));
            Assert.AreEqual("value", (string)errorLog.RawJson["attribute"]);
            Assert.AreEqual("user-id", errorLog.UserId);
            Assert.AreEqual("user-name", errorLog.UserName);
            Assert.AreEqual("user@example.com", errorLog.UserEmail);
            Assert.AreEqual("property", errorLog.UserExtraInfo["extra"].ToString());

            var userInfoLog = logs[4];
            Assert.AreEqual("info", userInfoLog.Status);
            Assert.AreEqual("added user info message", userInfoLog.Message);
#if !UNITY_WEBGL
            Assert.AreEqual("logging.service", userInfoLog.ServiceName);
#endif
            CollectionAssert.DoesNotContain(userInfoLog.Tags, "tag1:tag-value");
            CollectionAssert.DoesNotContain(userInfoLog.Tags, "tag1:second-value");
            CollectionAssert.DoesNotContain(userInfoLog.Tags, "my-tag");
            Assert.IsFalse(userInfoLog.RawJson.ContainsKey("logger-attribute1"));
            Assert.AreEqual(1000, (long)userInfoLog.RawJson["logger-attribute2"]);
            Assert.AreEqual("value-1", (string)userInfoLog.RawJson["global-attribute-1"]);
            Assert.IsFalse(userInfoLog.RawJson.ContainsKey("global-attribute-2"));
            Assert.AreEqual("user-id", userInfoLog.UserId);
            Assert.AreEqual("user-name", userInfoLog.UserName);
            Assert.AreEqual("user@example.com", userInfoLog.UserEmail);
            Assert.AreEqual("property", userInfoLog.UserExtraInfo["extra"].ToString());
            Assert.AreEqual("error message", userInfoLog.UserExtraInfo["saw_error"].ToString());

            var exceptionLog = logs[5];
            Assert.AreEqual("warn", exceptionLog.Status);
            Assert.AreEqual("Warning: this error occurred", exceptionLog.Message);
#if !UNITY_WEBGL
            Assert.AreEqual("logging.service", exceptionLog.ServiceName);
#endif
            CollectionAssert.DoesNotContain(exceptionLog.Tags, "tag1:tag-value");
            CollectionAssert.DoesNotContain(exceptionLog.Tags, "tag1:second-value");
            CollectionAssert.DoesNotContain(exceptionLog.Tags, "my-tag");
            Assert.AreEqual("System.InvalidOperationException", exceptionLog.ErrorKind);
            Assert.IsFalse(exceptionLog.RawJson.ContainsKey("logger-attribute1"));
            Assert.AreEqual(1000, (long)exceptionLog.RawJson["logger-attribute2"]);
            Assert.AreEqual("value-1", (string)infoLog.RawJson["global-attribute-1"]);
            Assert.IsFalse(debugLog.RawJson.ContainsKey("global-attribute-2"));
            Assert.AreEqual("Error Message", exceptionLog.ErrorMessage);
            Assert.NotNull(exceptionLog.ErrorStack);

            foreach (var log in logs)
            {
                Assert.AreEqual(log.ApplicationVersion, "1.123");
            }
        }

        [Test]
        [Category("integration")]
        public async Task LogLevelsRespectRemoteThresholdAndSampling()
        {
            var sdk = DatadogSdk.Instance;
            sdk.SetTrackingConsent(TrackingConsent.Granted);
            var prefix = $"LogLevels-{Guid.NewGuid():N}";
            var logger = sdk.CreateLogger(new() { RemoteLogThreshold = DdLogLevel.Debug });
            var levels = new (string Status, Action<string> Send)[]
            {
                ("debug", message => logger.Debug(message)),
                ("info", message => logger.Info(message)),
                ("notice", message => logger.Notice(message)),
                ("warn", message => logger.Warn(message)),
                ("error", message => logger.Error(message)),
                ("critical", message => logger.Critical(message)),
            };
            foreach (var (status, send) in levels)
            {
                send($"{prefix}-{status}");
            }

            logger.Log(DdLogLevel.Notice, $"{prefix}-explicit");
            var filtered = sdk.CreateLogger(new() { RemoteLogThreshold = DdLogLevel.Error });
            filtered.Warn($"{prefix}-below-threshold");
            filtered.Error($"{prefix}-at-threshold");
            var silent = sdk.CreateLogger(new() { RemoteSampleRate = 0 });
            silent.Critical($"{prefix}-sampled-out");
            logger.Info($"{prefix}-complete");

            var received = await MockServer.WaitFor(
                select: snapshot => snapshot.Logs.Where(log => log.Message.StartsWith(prefix, StringComparison.Ordinal)).ToList(),
                until: logs => logs.Any(log => log.Message == $"{prefix}-complete"));
            var logs = received.Result.ToDictionary(log => log.Message);
            Assert.AreEqual(levels.Length + 3, logs.Count);
#if UNITY_ANDROID
            // The Android SDK has no Notice level. Unity forwards it as Info.
            const string expectedNoticeStatus = "info";
#else
            const string expectedNoticeStatus = "notice";
#endif
            foreach (var (status, _) in levels)
            {
                var expectedStatus = status == "notice" ? expectedNoticeStatus : status;
                Assert.AreEqual(expectedStatus, logs[$"{prefix}-{status}"].Status, $"{status} log");
            }

            Assert.AreEqual(expectedNoticeStatus, logs[$"{prefix}-explicit"].Status);
            Assert.AreEqual("error", logs[$"{prefix}-at-threshold"].Status);
            Assert.IsFalse(logs.ContainsKey($"{prefix}-below-threshold"));
            Assert.IsFalse(logs.ContainsKey($"{prefix}-sampled-out"));
        }

        [Test]
        [Category("integration")]
        public async Task LogErrorWithFingerprintIsDelivered()
        {
            var sdk = DatadogSdk.Instance;
            sdk.SetTrackingConsent(TrackingConsent.Granted);
            var logger = sdk.CreateLogger(new() { RemoteSampleRate = 100 });
            var message = $"FingerprintLog-{Guid.NewGuid():N}";
            const string kind = "FingerprintLogError";
            const string errorMessage = "Fingerprint operation failed";
            const string stack = "FingerprintLogError: Fingerprint operation failed\n" +
                "  at FingerprintRegression.Send @ https://example.invalid/fingerprint.js:12:34";

            logger.Error(message, new() { { "_dd.error.fingerprint", "fingerprint-log-group" } },
                new ErrorInfo(kind, errorMessage, stack));

            var received = await MockServer.WaitFor(
                select: snapshot => snapshot.Logs.Where(log => log.Message == message).ToList(),
                until: logs => logs.Count >= 1);
            Assert.AreEqual(1, received.Result.Count);
            var log = received.Result.Single();
            Assert.AreEqual("error", log.Status);
            Assert.AreEqual(kind, log.ErrorKind);
            Assert.AreEqual(errorMessage, log.ErrorMessage);
            Assert.AreEqual(stack, log.ErrorStack);
        }

        public class TestLoggingMonoBehavior : MonoBehaviour, IMonoBehaviourTest
        {
            private bool _didSendLog = false;

            public bool IsTestFinished
            {
                get { return _didSendLog; }
            }

            public void Awake()
            {
                DatadogSdk.Instance.SetTrackingConsent(TrackingConsent.Granted);

                var silentLogger = DatadogSdk.Instance.CreateLogger(new()
                {
                    RemoteSampleRate = 0.0f,
                    Name = "silent_logger",
                });
                silentLogger.Info("Interesting logging information");

                var loggingOptions = new DatadogLoggingOptions()
                {
                    Service = "logging.service",
                    Name = "not_silent_logger",
                };
                var logger = DatadogSdk.Instance.CreateLogger(loggingOptions);
                logger.AddTag("tag1", "tag-value");
                logger.AddTag("tag1", "second-value");
                logger.AddTag("my-tag");
                logger.AddAttribute("logger-attribute1", "string value");
                logger.AddAttribute("logger-attribute2", 1000);
                logger.Debug("debug message", new() { { "stringAttribute", "string" } });

                logger.RemoveTag("my-tag");
                DatadogSdk.Instance.AddLogsAttributes(new Dictionary<string, object>()
                {
                    { "global-attribute-1", "value-1" },
                    { "global-attribute-2", 1255 },
                });
                logger.Info("info message", new()
                {
                    {
                        "nestedAttribute", new Dictionary<string, object>()
                        {
                            { "internal", "test" },
                            { "isValid", true },
                        }
                    },
                });
                logger.Warn("warn message", new() { { "doubleAttribute", 10.34 } });

                logger.RemoveAttribute("logger-attribute1");
                logger.RemoveTagsWithKey("tag1");
                DatadogSdk.Instance.RemoveLogsAttribute("global-attribute-2");

                DatadogSdk.Instance.SetUserInfo("user-id", "user-name", "user@example.com", extraInfo: new()
                {
                    { "extra", "property" },
                });

                logger.Error("error message", new() { { "attribute", "value" } });

                DatadogSdk.Instance.AddUserExtraInfo(new()
                {
                    { "saw_error", "error message" },
                });
                logger.Info("added user info message");

                try
                {
                    throw new InvalidOperationException("Error Message");
                }
                catch (Exception e)
                {
                    logger.Warn("Warning: this error occurred", error: e);
                }

                DatadogSdk.Instance.ClearUserInfo();

                _didSendLog = true;
            }
        }
    }
}
