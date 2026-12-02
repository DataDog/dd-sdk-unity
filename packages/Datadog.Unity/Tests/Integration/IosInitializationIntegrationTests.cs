// Unless explicitly stated otherwise all files in this repository are licensed under the Apache License Version 2.0.
// This product includes software developed at Datadog (https://www.datadoghq.com/).
// Copyright 2026-Present Datadog, Inc.

#if UNITY_IOS && !UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Datadog.Unity.Tests.Integration
{
    [Category("integration")]
    public class IosInitializationIntegrationTests : IntegrationTestBase
    {
        [TestCase(nameof(DatadogConfigurationOptions.Site), -1)]
        [TestCase(nameof(DatadogConfigurationOptions.Site), 99)]
        [TestCase(nameof(DatadogConfigurationOptions.SdkVerbosity), -1)]
        [TestCase(nameof(DatadogConfigurationOptions.SdkVerbosity), 99)]
        [TestCase(nameof(DatadogConfigurationOptions.BatchSize), -1)]
        [TestCase(nameof(DatadogConfigurationOptions.BatchSize), 99)]
        [TestCase(nameof(DatadogConfigurationOptions.UploadFrequency), -1)]
        [TestCase(nameof(DatadogConfigurationOptions.UploadFrequency), 99)]
        [TestCase(nameof(DatadogConfigurationOptions.BatchProcessingLevel), -1)]
        [TestCase(nameof(DatadogConfigurationOptions.BatchProcessingLevel), 99)]
        [TestCase(nameof(DatadogConfigurationOptions.VitalsUpdateFrequency), -1)]
        [TestCase(nameof(DatadogConfigurationOptions.VitalsUpdateFrequency), 99)]
        [TestCase(nameof(DatadogConfigurationOptions.TimeseriesTypes), -1)]
        [TestCase(nameof(DatadogConfigurationOptions.TimeseriesTypes), 4)]
        public async Task InvalidEnumReportsNativeErrorInUnityLog(string fieldName, int value)
        {
            var options = DatadogConfigurationOptions.Load();
            var field = typeof(DatadogConfigurationOptions).GetField(fieldName);
            var previousValue = field.GetValue(options);
            var rumEnabled = options.RumEnabled;
            var enableTimeseries = options.EnableTimeseries;
            var defaultLogger = DatadogSdk.Instance.DefaultLogger;
            var rum = DatadogSdk.Instance.Rum;
            var message = $"Datadog SDK initialization failed: Invalid {fieldName} value: {value}.";
            try
            {
                options.RumEnabled = true;
                options.EnableTimeseries = true;
                field.SetValue(options, Enum.ToObject(field.FieldType, value));

                var platformType = Type.GetType("Datadog.Unity.iOS.DatadogiOSPlatform, com.datadoghq.unity.ios", true);
                var platform = (IDatadogPlatform)Activator.CreateInstance(platformType);
                var error = Assert.Throws<InvalidOperationException>(() => platform.Init(options));
                Assert.AreEqual(message, error.Message, "The native failure must reach C# with its diagnostic.");

                LogAssert.Expect(LogType.Error, message);
                var initialization = Type.GetType("Datadog.Unity.iOS.DatadogInitialization, com.datadoghq.unity.ios", true);
                initialization.GetMethod("InitializeDatadog", BindingFlags.Public | BindingFlags.Static)
                    .Invoke(null, null);
                await Task.Yield();

                Assert.AreSame(defaultLogger, DatadogSdk.Instance.DefaultLogger, "Failed initialization must not replace managed SDK state.");
                Assert.AreSame(rum, DatadogSdk.Instance.Rum);
                LogAssert.NoUnexpectedReceived();
            }
            finally
            {
                field.SetValue(options, previousValue);
                options.RumEnabled = rumEnabled;
                options.EnableTimeseries = enableTimeseries;
            }
        }

        [TestCase("")]
        [TestCase("{")]
        [TestCase("{}")]
        public async Task InvalidPayloadReturnsFailureAndDiagnostic(string json)
        {
            var errorBuffer = new byte[4096];
            var status = Datadog_Initialize(json, Application.buildGUID, DatadogSdk.SdkVersion, Application.unityVersion,
                0, errorBuffer, errorBuffer.Length);
            Assert.AreEqual(0, status);
            var message = Encoding.UTF8.GetString(errorBuffer, 0, Array.IndexOf(errorBuffer, (byte)0));
            StringAssert.StartsWith("Datadog SDK initialization failed: ", message);
            await Task.Yield();
        }

        [TestCase("buildID", "")]
        [TestCase("sdkVersion", "")]
        [TestCase("unityVersion", "")]
        public async Task EmptyMetadataReturnsFailureAndDiagnostic(string field, string value)
        {
            var metadata = new Dictionary<string, string>
            {
                { "buildID", Application.buildGUID },
                { "sdkVersion", DatadogSdk.SdkVersion },
                { "unityVersion", Application.unityVersion },
            };
            metadata[field] = value;
            var platform = Type.GetType("Datadog.Unity.iOS.DatadogiOSPlatform, com.datadoghq.unity.ios", true);
            var serialize = platform.GetMethod("SerializeConfiguration", BindingFlags.NonPublic | BindingFlags.Static);
            var json = (string)serialize.Invoke(null, new object[] { DatadogConfigurationOptions.Load() });
            var errorBuffer = new byte[4096];
            var status = Datadog_Initialize(json, metadata["buildID"], metadata["sdkVersion"], metadata["unityVersion"],
                0, errorBuffer, errorBuffer.Length);

            Assert.AreEqual(0, status);
            var message = Encoding.UTF8.GetString(errorBuffer, 0, Array.IndexOf(errorBuffer, (byte)0));
            Assert.AreEqual($"Datadog SDK initialization failed: Missing or invalid {field}; expected a non-empty UTF-8 string.", message);
            await Task.Yield();
        }

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(16)]
        public async Task ErrorDiagnosticRespectsBufferCapacity(int capacity)
        {
            var buffer = new byte[capacity + 4];
            for (var index = 0; index < buffer.Length; index++)
            {
                buffer[index] = 127;
            }

            Assert.AreEqual(0, Datadog_Initialize("", Application.buildGUID, DatadogSdk.SdkVersion, Application.unityVersion,
                0, buffer, capacity));
            for (var index = capacity; index < buffer.Length; index++)
            {
                Assert.AreEqual(127, buffer[index], "Native error reporting must stay within the supplied capacity.");
            }

            if (capacity > 0)
            {
                Assert.AreEqual(0, buffer[capacity - 1], "A truncated diagnostic must be null-terminated.");
            }

            await Task.Yield();
        }

        // Preserve sentinel bytes when checking native buffer bounds.
        [DllImport("__Internal")]
        private static extern int Datadog_Initialize(string options, string buildId, string sdkVersion,
            string unityVersion, int includeTestAssemblies, [In, Out] byte[] errorBuffer, int errorCapacity);
    }
}
#endif
