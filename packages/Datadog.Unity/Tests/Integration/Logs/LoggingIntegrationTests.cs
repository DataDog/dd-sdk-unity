// Unless explicitly stated otherwise all files in this repository are licensed under the Apache License Version 2.0.
// This product includes software developed at Datadog (https://www.datadoghq.com/).
// Copyright 2023-Present Datadog, Inc.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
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
        private static readonly object[][] AttributeSources =
        {
            new object[] { nameof(DatadogSdk.AddLogsAttributes) },
            new object[] { nameof(DatadogSdk.SetUserInfo) },
            new object[] { nameof(DatadogSdk.AddUserExtraInfo) },
        };

        [TestCaseSource(nameof(AttributeSources))]
        [Category("integration")]
        // This scenario requires a second managed thread.
        [UnityPlatform(exclude = new[] { RuntimePlatform.WebGLPlayer })]
        public async Task AttributeConversionCanLogFromAnotherThread(string attributeSource)
        {
            var sdk = DatadogSdk.Instance;
            sdk.SetTrackingConsent(TrackingConsent.Granted);
            var logger = sdk.CreateLogger(new() { Name = "attribute-conversion" });
            var key = $"conversion_{Guid.NewGuid():N}";
            var message = $"AttributeConversion-{Guid.NewGuid():N}";
            var conversion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

            IEnumerable<int> Values()
            {
                var logging = Task.Run(() => logger.Info($"{message}-during-conversion"));
                conversion.TrySetResult(logging.Wait(TimeSpan.FromSeconds(2)));
                yield return 42;
            }

            var attributes = new Dictionary<string, object> { { key, Values() } };
            try
            {
                switch (attributeSource)
                {
                    case nameof(DatadogSdk.AddLogsAttributes):
                        sdk.AddLogsAttributes(attributes);
                        break;
                    case nameof(DatadogSdk.SetUserInfo):
                        sdk.SetUserInfo("conversion-user", extraInfo: attributes);
                        break;
                    case nameof(DatadogSdk.AddUserExtraInfo):
                        sdk.SetUserInfo("conversion-user");
                        sdk.AddUserExtraInfo(attributes);
                        break;
                    default:
                        throw new ArgumentOutOfRangeException(nameof(attributeSource), attributeSource, null);
                }

                var completed = await Task.WhenAny(conversion.Task, Task.Delay(TimeSpan.FromSeconds(5)));
                Assert.AreSame(conversion.Task, completed, "Attribute conversion did not execute.");
                Assert.IsTrue(await conversion.Task, "Attribute conversion blocked a concurrent logging call.");
                logger.Info(message);
                var received = await MockServer.WaitFor(
                    select: snapshot => snapshot.Logs.FirstOrDefault(log => log.Message == message),
                    until: log => log != null);
                var attributePath = attributeSource == nameof(DatadogSdk.AddLogsAttributes) ? key : $"usr.{key}";
                var actual = received.Result.GetAttribute<JToken>(attributePath);
                CollectionAssert.AreEqual(new[] { 42 }, actual.Values<int>());
            }
            finally
            {
                sdk.RemoveLogsAttribute(key);
                sdk.ClearUserInfo();
            }
        }

        [Test]
        [Category("integration")]
        [UnityPlatform(RuntimePlatform.OSXPlayer, RuntimePlatform.WindowsPlayer, RuntimePlatform.LinuxPlayer)]
        public async Task DiscardedDesktopLoggerCanBeCollected()
        {
            var sdk = DatadogSdk.Instance;
            sdk.SetTrackingConsent(TrackingConsent.Granted);
            var message = $"LoggerLifetime-{Guid.NewGuid():N}";
            var liveLogger = sdk.CreateLogger(new() { Name = "live-logger" });
            var discarded = CreateDiscardedLogger(message);
            await MockServer.WaitFor(
                select: snapshot => snapshot.Logs.FirstOrDefault(log => log.Message == message),
                until: log => log != null);

            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            Assert.IsFalse(discarded.IsAlive, "Discarded desktop loggers must not be retained by the platform.");

            liveLogger.Info($"{message}-after-gc");
            await MockServer.WaitFor(
                select: snapshot => snapshot.Logs.FirstOrDefault(log => log.Message == $"{message}-after-gc"),
                until: log => log != null);
            GC.KeepAlive(liveLogger);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static WeakReference CreateDiscardedLogger(string message)
        {
            var logger = DatadogSdk.Instance.CreateLogger(new() { Name = "discarded-logger" });
            logger.Info(message);
            // The proxy can be collected even while the platform retains its inner native logger.
            var inner = typeof(DdWorkerProxyLogger).GetField("_logger", BindingFlags.Instance | BindingFlags.NonPublic)
                .GetValue(logger);
            return new WeakReference(inner);
        }

        [Test]
        [Category("integration")]
        public async Task AttributeValuesPreserveTypes()
        {
            var sdk = DatadogSdk.Instance;
            sdk.SetTrackingConsent(TrackingConsent.Granted);
            var logger = sdk.CreateLogger(new() { Name = "attribute-types", RemoteSampleRate = 100 });
            var message = $"AttributeTypes-{Guid.NewGuid():N}";

            Assert.DoesNotThrow(() => logger.Info($"{message}-invalid", new()
            {
                { "invalid_dictionary", new Hashtable { { 42, "non-string key" } } },
            }));

            var attributes = new Dictionary<string, object>
            {
                { "bool_true", true },
                { "bool_false", false },
                { "int8_min", sbyte.MinValue },
                { "uint8_max", byte.MaxValue },
                { "int16_min", short.MinValue },
                { "uint16_max", ushort.MaxValue },
                { "int32_min", int.MinValue },
                { "int32_max", int.MaxValue },
                { "uint32_max", uint.MaxValue },
                { "int64_safe_min", -9007199254740991L },
                { "int64_safe_max", 9007199254740991L },
                { "float_value", 1.25f },
                { "double_value", 10.5d },
                { "decimal_value", 12.5m },
                { "string_empty", string.Empty },
                { "string_escaped", "quote \" slash \\ newline\n" },
                { "unicode_value", "héllo 世界 🎮" },
                { "unicode_ключ", "Unicode key" },
                { "null_value", null },
                { "dictionary_value", new Dictionary<string, object> { { "text", "nested" }, { "flag", false }, { "null", null } } },
                { "typed_dictionary", new Dictionary<string, int> { { "count", 42 } } },
                { "dictionary_nongeneric", new Hashtable { { "text", "value" }, { "null", null } } },
                { "readonly_dictionary", new ReadOnlyDictionary<string, object>(new Dictionary<string, object> { { "count", 42 } }) },
                { "array_value", new object[] { 1, "two", true, null, new Dictionary<string, object> { { "nested", 3 } } } },
                { "typed_array", new[] { 1, 2, 3 } },
                { "list_value", new List<object> { "one", 2, false, null, new List<object> { "nested", null } } },
                { "set_value", new HashSet<string> { "one", "two" } },
                { "enumerable_value", Enumerable.Range(1, 3).Select(number => number * 2) },
                { "array_empty", Array.Empty<object>() },
                { "dictionary_empty", new Dictionary<string, object>() },
            };
#if !UNITY_WEBGL
            // JavaScript numbers cannot preserve the full 64-bit integer range.
            attributes["int64_min"] = long.MinValue;
            attributes["int64_max"] = long.MaxValue;
#if !UNITY_ANDROID
            // TODO(RUM-20770): Enable UInt64 inputs on Android after the JNI representation is resolved.
            attributes["uint64_zero"] = 0UL;
            attributes["uint64_small"] = 42UL;
            attributes["uint64_signed_max"] = (ulong)long.MaxValue;
            attributes["uint64_signed_max_plus_one"] = (ulong)long.MaxValue + 1;
            attributes["uint64_max"] = ulong.MaxValue;
            attributes["dictionary_uint64"] = new Dictionary<string, object> { { "value", ulong.MaxValue } };
            attributes["array_uint64"] = new[] { ulong.MaxValue };
#endif
#endif

            logger.Info(message, attributes);
            var received = await MockServer.WaitFor(
                select: snapshot => snapshot.Logs.Where(log => log.Message == message).ToList(),
                until: logs => logs.Count >= 1);
            Assert.AreEqual(1, received.Result.Count);
            var actual = received.Result.Single();
            var expected = JObject.FromObject(attributes);

            var mismatches = new List<string>();
            foreach (var property in expected.Properties())
            {
                var value = actual.GetAttribute<JToken>(property.Name);
                if (value == null)
                {
                    mismatches.Add($"Missing attribute '{property.Name}'.");
                    continue;
                }

                if (!JToken.DeepEquals(property.Value, value))
                {
                    mismatches.Add(
                        $"Attribute '{property.Name}': expected {property.Value.Type} {property.Value}, got {value.Type} {value}.");
                }
            }

            Assert.IsEmpty(mismatches, string.Join("\n", mismatches));
        }

        [Test]
        [Category("integration")]
        public async Task LogErrorWithFingerprintIsDelivered()
        {
            var sdk = DatadogSdk.Instance;
            sdk.SetTrackingConsent(TrackingConsent.Granted);
            var logger = sdk.CreateLogger(new() { Name = "fingerprint-error", RemoteSampleRate = 100 });
            var message = $"FingerprintLog-{Guid.NewGuid():N}";
            const string kind = "FingerprintLogError";
            const string errorMessage = "Fingerprint operation failed";
            const string stack = "FingerprintLogError: Fingerprint operation failed\n" +
                "  at FingerprintRegression.Send @ https://example.invalid/fingerprint.js:12:34";
            var attributes = new Dictionary<string, object>();
            attributes["_dd.error.fingerprint"] = "fingerprint-log-group";
            logger.Error(message, attributes, new ErrorInfo(kind, errorMessage, stack));

            var received = await MockServer.WaitFor(
                select: snapshot => snapshot.Logs.Where(log => log.Message == message).ToList(),
                until: logs => logs.Count >= 1);
            Assert.AreEqual(1, received.Result.Count);
            var log = received.Result.Single();
            Assert.AreEqual(message, log.Message);
            Assert.AreEqual("error", log.Status);
            Assert.AreEqual(kind, log.ErrorKind);
            Assert.AreEqual(errorMessage, log.ErrorMessage);
            Assert.AreEqual(stack, log.ErrorStack);
        }

        [Test]
        [Category("integration")]
        public async Task LogLevelsRespectRemoteThresholdAndSampling()
        {
            var sdk = DatadogSdk.Instance;
            sdk.SetTrackingConsent(TrackingConsent.Granted);
            var prefix = $"LogLevels-{Guid.NewGuid():N}";
            var logger = sdk.CreateLogger(new() { RemoteLogThreshold = DdLogLevel.Debug });
            logger.Debug($"{prefix}-debug");
            logger.Info($"{prefix}-info");
            logger.Notice($"{prefix}-notice");
            logger.Warn($"{prefix}-warn");
            logger.Error($"{prefix}-error");
            logger.Critical($"{prefix}-critical");
            logger.Log(DdLogLevel.Notice, $"{prefix}-explicit");

            var filtered = sdk.CreateLogger(new() { RemoteLogThreshold = DdLogLevel.Error });
            filtered.Warn($"{prefix}-below-threshold");
            filtered.Error($"{prefix}-at-threshold");
            var silent = sdk.CreateLogger(new() { RemoteSampleRate = 0 });
            silent.Critical($"{prefix}-sampled-out");
            logger.Info($"{prefix}-complete");

            var received = await MockServer.WaitFor(
                select: snapshot => snapshot.Logs.Where(log => log.Message.StartsWith(prefix)).ToList(),
                until: logs => logs.Any(log => log.Message == $"{prefix}-complete"));
            var logs = received.Result.ToDictionary(log => log.Message);
            Assert.AreEqual(9, logs.Count);
#if UNITY_ANDROID
            // Android SDK priorities have no Notice level; Unity forwards Notice as INFO.
            const string expectedNoticeStatus = "info";
            const string expectedCriticalStatus = "critical";
#else
            const string expectedNoticeStatus = "notice";
            const string expectedCriticalStatus = "critical";
#endif
            foreach (var status in new[] { "debug", "info", "notice", "warn", "error", "critical" })
            {
                var expectedStatus = status == "notice" ? expectedNoticeStatus
                    : status == "critical" ? expectedCriticalStatus : status;
                Assert.AreEqual(expectedStatus, logs[$"{prefix}-{status}"].Status);
            }

            Assert.AreEqual(expectedNoticeStatus, logs[$"{prefix}-explicit"].Status);
            Assert.AreEqual("error", logs[$"{prefix}-at-threshold"].Status);
            Assert.IsFalse(logs.ContainsKey($"{prefix}-below-threshold"));
            Assert.IsFalse(logs.ContainsKey($"{prefix}-sampled-out"));
        }

        [Test]
        [Category("integration")]
        [UnityPlatform(exclude = new[] { RuntimePlatform.WebGLPlayer })]
        public async Task ConcurrentLoggersKeepAttributesAndTagsSeparate()
        {
            var sdk = DatadogSdk.Instance;
            sdk.SetTrackingConsent(TrackingConsent.Granted);
            var prefix = $"ConcurrentLogs-{Guid.NewGuid():N}";
            var first = sdk.CreateLogger(new() { Name = "first-concurrent-logger" });
            var second = sdk.CreateLogger(new() { Name = "second-concurrent-logger" });
            first.AddAttribute("logger_owner", "first");
            first.AddTag("owner", "first");
            second.AddAttribute("logger_owner", "second");
            second.AddTag("owner", "second");

            const int workerCount = 4;
            const int messagesPerWorker = 8;
            await Task.WhenAll(Enumerable.Range(0, workerCount).Select(worker => Task.Run(() =>
            {
                var target = worker % 2 == 0 ? first : second;
                for (var index = 0; index < messagesPerWorker; index++)
                {
                    target.Info($"{prefix}-{worker}-{index}", new() { { "worker", worker } });
                }
            })));

            var received = await MockServer.WaitFor(
                select: snapshot => snapshot.Logs.Where(log => log.Message.StartsWith(prefix)).ToList(),
                until: logs => logs.Count >= workerCount * messagesPerWorker);
            Assert.AreEqual(workerCount * messagesPerWorker, received.Result.Count);
            Assert.AreEqual(received.Result.Count, received.Result.Select(log => log.Message).Distinct().Count());
            foreach (var log in received.Result)
            {
                var worker = log.GetAttribute<int?>("worker");
                Assert.IsNotNull(worker, "The worker attribute is missing");
                var owner = worker % 2 == 0 ? "first" : "second";
                Assert.AreEqual(owner, log.GetAttribute<string>("logger_owner"));
                Assert.AreEqual($"{owner}-concurrent-logger", log.LoggerName);
                CollectionAssert.Contains(log.Tags, $"owner:{owner}");
                CollectionAssert.DoesNotContain(log.Tags, $"owner:{(owner == "first" ? "second" : "first")}");
            }
        }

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
            Assert.AreEqual("string value", debugLog.GetAttribute<string>("logger-attribute1"));
            Assert.AreEqual(1000, debugLog.GetAttribute<long>("logger-attribute2"));
            Assert.IsNull(debugLog.GetAttribute<JToken>("global-attribute-1"));
            Assert.IsNull(debugLog.GetAttribute<JToken>("global-attribute-2"));
#if !UNITY_WEBGL
            // The WebGL logger bridge does not apply per-logger service overrides.
            Assert.AreEqual("logging.service", debugLog.ServiceName);
#endif
            Assert.Contains("tag1:tag-value", debugLog.Tags);
            Assert.Contains("tag1:second-value", debugLog.Tags);
            Assert.Contains("my-tag", debugLog.Tags);
            Assert.AreEqual("not_silent_logger", debugLog.LoggerName);
            Assert.AreEqual("string", debugLog.GetAttribute<string>("stringAttribute"));

            var infoLog = logs[1];
            Assert.AreEqual("info", infoLog.Status);
            Assert.AreEqual("info message", infoLog.Message);
#if !UNITY_WEBGL
            Assert.AreEqual("logging.service", infoLog.ServiceName);
#endif
            Assert.Contains("tag1:tag-value", infoLog.Tags);
            Assert.Contains("tag1:second-value", infoLog.Tags);
            CollectionAssert.DoesNotContain(infoLog.Tags, "my-tag");
            Assert.AreEqual("string value", infoLog.GetAttribute<string>("logger-attribute1"));
            Assert.AreEqual("value-1", infoLog.GetAttribute<string>("global-attribute-1"));
            Assert.AreEqual(1255, infoLog.GetAttribute<long>("global-attribute-2"));
            Assert.AreEqual(1000, infoLog.GetAttribute<long>("logger-attribute2"));
            Assert.AreEqual("test", infoLog.GetAttribute<string>("nestedAttribute.internal"));
            Assert.AreEqual(true, infoLog.GetAttribute<bool?>("nestedAttribute.isValid"));

            var warnLog = logs[2];
            Assert.AreEqual("warn", warnLog.Status);
            Assert.AreEqual("warn message", warnLog.Message);
#if !UNITY_WEBGL
            Assert.AreEqual("logging.service", warnLog.ServiceName);
#endif
            Assert.Contains("tag1:tag-value", warnLog.Tags);
            Assert.Contains("tag1:second-value", warnLog.Tags);
            CollectionAssert.DoesNotContain(warnLog.Tags, "my-tag");
            Assert.AreEqual("string value", warnLog.GetAttribute<string>("logger-attribute1"));
            Assert.AreEqual("value-1", warnLog.GetAttribute<string>("global-attribute-1"));
            Assert.AreEqual(1255, warnLog.GetAttribute<long>("global-attribute-2"));
            Assert.AreEqual(1000, warnLog.GetAttribute<long>("logger-attribute2"));
            Assert.AreEqual(10.34, warnLog.GetAttribute<double>("doubleAttribute"));

            var errorLog = logs[3];
            Assert.AreEqual("error", errorLog.Status);
            Assert.AreEqual("error message", errorLog.Message);
#if !UNITY_WEBGL
            Assert.AreEqual("logging.service", errorLog.ServiceName);
#endif
            CollectionAssert.DoesNotContain(errorLog.Tags, "tag1:tag-value");
            CollectionAssert.DoesNotContain(errorLog.Tags, "tag1:second-value");
            CollectionAssert.DoesNotContain(errorLog.Tags, "my-tag");
            Assert.IsNull(errorLog.GetAttribute<JToken>("logger-attribute1"));
            Assert.AreEqual(1000, errorLog.GetAttribute<long>("logger-attribute2"));
            Assert.AreEqual("value-1", errorLog.GetAttribute<string>("global-attribute-1"));
            Assert.IsNull(errorLog.GetAttribute<JToken>("global-attribute-2"));
            Assert.AreEqual("value", errorLog.GetAttribute<string>("attribute"));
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
            Assert.IsNull(userInfoLog.GetAttribute<JToken>("logger-attribute1"));
            Assert.AreEqual(1000, userInfoLog.GetAttribute<long>("logger-attribute2"));
            Assert.AreEqual("value-1", userInfoLog.GetAttribute<string>("global-attribute-1"));
            Assert.IsNull(userInfoLog.GetAttribute<JToken>("global-attribute-2"));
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
            Assert.IsNull(exceptionLog.GetAttribute<JToken>("logger-attribute1"));
            Assert.AreEqual(1000, exceptionLog.GetAttribute<long>("logger-attribute2"));
            Assert.AreEqual("value-1", exceptionLog.GetAttribute<string>("global-attribute-1"));
            Assert.IsNull(exceptionLog.GetAttribute<JToken>("global-attribute-2"));
            Assert.AreEqual("Error Message", exceptionLog.ErrorMessage);
            Assert.NotNull(exceptionLog.ErrorStack);

            foreach (var log in logs)
            {
                Assert.AreEqual("1.123", log.ApplicationVersion);
            }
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
