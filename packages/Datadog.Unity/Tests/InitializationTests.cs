// Unless explicitly stated otherwise all files in this repository are licensed under the Apache License Version 2.0.
// This product includes software developed at Datadog (https://www.datadoghq.com/).
// Copyright 2026-Present Datadog, Inc.

using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Datadog.Unity.Core;
using Datadog.Unity.Flags;
using Datadog.Unity.Logs;
using Datadog.Unity.Rum;
using Datadog.Unity.Worker;
using NSubstitute;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Datadog.Unity.Tests
{
    public class InitializationTests
    {
        private readonly List<UnityEngine.Object> _objects = new();
        private IDatadogPlatform _platform;
        private IInternalLogger _logger;
        private DatadogConfigurationOptions _settings;
        private DatadogConfigurationOptions _initializedOptions;

        [SetUp]
        public void SetUp()
        {
            DatadogSdk.Shutdown();
            _logger = Substitute.For<IInternalLogger>();
            DatadogSdk.Instance.InternalLogger = _logger;
            _platform = Substitute.For<IDatadogPlatform>();
            _platform.CreateWorker(Arg.Any<IInternalLogger>()).Returns(new PassthroughWorker());
            _platform.CreateLogger(Arg.Any<DatadogLoggingOptions>(), Arg.Any<DatadogWorker>()).Returns(new DdNoOpLogger());
            _platform.Init(Arg.Do<DatadogConfigurationOptions>(options => _initializedOptions = options));
            _settings = ScriptableObject.CreateInstance<DatadogConfigurationOptions>();
            _objects.Add(_settings);
            _settings.ClientToken = "client-token";
            _settings.AutomaticSceneTracking = false;
            _settings.VitalsUpdateFrequency = VitalsUpdateFrequency.None;
            _initializedOptions = null;
        }

        [TearDown]
        public void TearDown()
        {
            DatadogSdk.Shutdown();
            DatadogSdk.RegisterPlatform(null);
            foreach (var value in _objects)
            {
                UnityEngine.Object.DestroyImmediate(value);
            }
            _objects.Clear();
        }

        [Test]
        public void RegistrationLeavesSdkInactiveUntilInitialization()
        {
            DatadogSdk.RegisterPlatform(_platform);

            _platform.DidNotReceive().Init(Arg.Any<DatadogConfigurationOptions>());
            _platform.DidNotReceive().CreateWorker(Arg.Any<IInternalLogger>());
            Assert.IsNull(DatadogSdk.Instance.RuntimeOptions);
            Assert.IsInstanceOf<DdNoOpLogger>(DatadogSdk.Instance.DefaultLogger);
            Assert.IsInstanceOf<DdNoOpRum>(DatadogSdk.Instance.Rum);
            DatadogSdk.Instance.SetTrackingConsent(TrackingConsent.Granted);
            _platform.DidNotReceive().SetTrackingConsent(Arg.Any<TrackingConsent>());

            DatadogSdk.InitializeRuntime(
                () => DatadogConfigurationOptions.CreateRuntimeOptionsFromSettings(_settings));

            _platform.Received(1).Init(Arg.Any<DatadogConfigurationOptions>());
        }

        [TestCase(false, true)]
        [TestCase(true, false)]
        public void AutomaticInitializationHonorsAssetFlags(bool enabled, bool automaticallyInitialize)
        {
            _settings.Enabled = enabled;
            _settings.AutomaticallyInitialize = automaticallyInitialize;
            var called = false;
            ConfigureScript(_ => called = true);
            InitializeAutomatically(_settings, _platform);
            Assert.IsFalse(called);
            _platform.DidNotReceive().Init(Arg.Any<DatadogConfigurationOptions>());
        }

        [Test]
        public void AutomaticInitializationWithoutAnAssetDoesNothing()
        {
            InitializeAutomatically(null, _platform);
            _platform.DidNotReceive().Init(Arg.Any<DatadogConfigurationOptions>());
        }

        [Test]
        public void AutomaticInitializationRunsConfigurationScript()
        {
            ConfigureScript(options => options.Env = "script");
            InitializeAutomatically(_settings, _platform);
            Assert.AreEqual("script", _initializedOptions.Env);
        }

        [Test]
        public void ManualCallbackOverridesScriptAndLeavesTheAssetUnchanged()
        {
            _settings.AutomaticallyInitialize = false;
            _settings.Env = "asset";
            _settings.FirstPartyHosts.Add(new FirstPartyHostOption("asset.example", TracingHeaderType.Datadog));
            _settings.CustomResourceHeaders.Add("asset-header");
            ConfigureScript(options =>
            {
                Assert.AreEqual("asset", options.Env);
                options.Env = "script";
                options.FirstPartyHosts[0].Host = "script.example";
                options.CustomResourceHeaders.Add("script-header");
            });
            Initialize(_settings, options =>
            {
                Assert.AreEqual("script", options.Env);
                options.Env = "caller";
                options.Site = DatadogSite.Ap1;
                options.RumEnabled = true;
                options.RumApplicationId = "runtime-application";
            });

            Assert.AreNotSame(_settings, _initializedOptions);
            Assert.AreEqual("caller", _initializedOptions.Env);
            Assert.AreEqual(DatadogSite.Ap1, _initializedOptions.Site);
            Assert.IsTrue(_initializedOptions.RumEnabled);
            _platform.Received(1).InitRum(_initializedOptions);
            Assert.AreEqual("asset", _settings.Env);
            Assert.IsFalse(_settings.RumEnabled);
            Assert.AreEqual("asset.example", _settings.FirstPartyHosts[0].Host);
            CollectionAssert.AreEqual(new[] { "asset-header" }, _settings.CustomResourceHeaders);
        }

        [Test]
        public void MissingAssetUsesTheSameDefaultsAsANewSettingsAsset()
        {
            Initialize(null, options => options.ClientToken = "runtime-token");
            Assert.AreEqual("runtime-token", _initializedOptions.ClientToken);
            Assert.AreEqual("prod", _initializedOptions.Env);
            Assert.AreEqual(BatchSize.Medium, _initializedOptions.BatchSize);
            Assert.AreEqual(UploadFrequency.Average, _initializedOptions.UploadFrequency);
            Assert.AreEqual(20, _initializedOptions.TelemetrySampleRate);
            Assert.IsFalse(_initializedOptions.RumEnabled);
        }

        [TestCase(false, 0)]
        [TestCase(true, 1)]
        public void InitializationHonorsAutomaticTrackingForAlreadyLoadedScene(bool automaticSceneTracking, int expectedViews)
        {
            var scene = SceneManager.GetActiveScene();
            Assert.IsTrue(scene.IsValid());
            Assert.IsTrue(scene.isLoaded);
            _settings.AutomaticallyInitialize = false;
            _settings.RumEnabled = true;
            _settings.RumApplicationId = "application";
            _settings.AutomaticSceneTracking = automaticSceneTracking;
            var rum = Substitute.For<IDdRumInternal>();
            _platform.InitRum(Arg.Any<DatadogConfigurationOptions>()).Returns(rum);

            Initialize(_settings);

            rum.Received(expectedViews).StartView(scene.path, scene.name,
                Arg.Is<Dictionary<string, object>>(attributes =>
                    (bool)attributes["is_loaded"] && (bool)attributes["is_sub_scene"] == scene.isSubScene));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void RuntimeCallbacksCannotChangeSymbolOutput(bool outputSymbols)
        {
            _settings.OutputSymbols = outputSymbols;
            Initialize(_settings, options => options.OutputSymbols = !outputSymbols);
            Assert.AreEqual(outputSymbols, _initializedOptions.OutputSymbols);
        }

        [Test]
        public void DisabledAssetCannotBeEnabledAtRuntime()
        {
            _settings.Enabled = false;
            Initialize(_settings, options => options.Enabled = true);
            _platform.DidNotReceive().Init(Arg.Any<DatadogConfigurationOptions>());
        }

        [Test]
        public void CallbackCanDisableInitialization()
        {
            Initialize(_settings, options => options.Enabled = false);
            _platform.DidNotReceive().Init(Arg.Any<DatadogConfigurationOptions>());
        }

        [Test]
        public void ConfigurationScriptFailureSkipsCallerAndLeavesSdkInactive()
        {
            ConfigureScript(_ => throw new InvalidOperationException("script failed"));
            var callerRan = false;

            Initialize(_settings, _ => callerRan = true);

            Assert.IsFalse(callerRan);
            _logger.Received(1).Log(DdLogLevel.Error, Arg.Is<string>(message => message.Contains("script failed")));
            Assert.IsInstanceOf<DdNoOpLogger>(DatadogSdk.Instance.DefaultLogger);
            Assert.IsInstanceOf<DdNoOpRum>(DatadogSdk.Instance.Rum);
            _platform.DidNotReceive().Init(Arg.Any<DatadogConfigurationOptions>());
        }

        [Test]
        public void CallerCallbackFailureLogsToUnityAndLeavesSdkInactive()
        {
            DatadogSdk.Instance.InternalLogger = new PassThroughInternalLogger();
            LogAssert.Expect(LogType.Error, new Regex("Datadog SDK initialization failed: .*callback failed"));

            Initialize(_settings, _ => throw new InvalidOperationException("callback failed"));

            Assert.IsInstanceOf<DdNoOpLogger>(DatadogSdk.Instance.DefaultLogger);
            Assert.IsInstanceOf<DdNoOpRum>(DatadogSdk.Instance.Rum);
            _platform.DidNotReceive().Init(Arg.Any<DatadogConfigurationOptions>());
        }

        [TestCase("")]
        [TestCase(null)]
        [TestCase(" ")]
        public void ClientTokenValidationIsDelegatedToThePlatform(string clientToken)
        {
            Initialize(_settings, options => options.ClientToken = clientToken);
            _platform.Received(1).Init(Arg.Any<DatadogConfigurationOptions>());
            Assert.AreEqual(clientToken, _initializedOptions.ClientToken);
        }

        [Test]
        public void MissingRumApplicationIdDisablesRumWithoutDisablingLogs()
        {
            _settings.RumEnabled = true;
            Initialize(_settings);
            _platform.Received(1).Init(Arg.Any<DatadogConfigurationOptions>());
            _platform.DidNotReceive().InitRum(Arg.Any<DatadogConfigurationOptions>());
            Assert.IsFalse(_initializedOptions.RumEnabled);
            Assert.IsTrue(_settings.RumEnabled);
            _logger.Received(1).Log(DdLogLevel.Error, Arg.Is<string>(message => message.Contains("Application ID")));
        }

        [TestCase(-1f, 0f)]
        [TestCase(101f, 100f)]
        [TestCase(float.NaN, 0f)]
        [TestCase(float.PositiveInfinity, 100f)]
        [TestCase(float.NegativeInfinity, 0f)]
        public void SamplingRatesAreNormalizedWithoutDisablingLogs(float rate, float expected)
        {
            Initialize(_settings, options =>
            {
                options.SessionSampleRate = rate;
                options.TraceSampleRate = rate;
                options.TelemetrySampleRate = rate;
            });
            _platform.Received(1).Init(Arg.Any<DatadogConfigurationOptions>());
            Assert.AreEqual(expected, _initializedOptions.SessionSampleRate);
            Assert.AreEqual(expected, _initializedOptions.TraceSampleRate);
            Assert.AreEqual(expected, _initializedOptions.TelemetrySampleRate);
        }

        [Test]
        public void UnknownSiteIsPassedToExistingPlatformFallbacks()
        {
            var site = (DatadogSite)int.MaxValue;
            Initialize(_settings, options => options.Site = site);
            Assert.AreEqual(site, _initializedOptions.Site);
            _platform.Received(1).Init(Arg.Any<DatadogConfigurationOptions>());
        }

        [Test]
        public void RuntimeOverridesReachThePlatform()
        {
            _settings.ClientToken = string.Empty;
            Initialize(_settings, options => options.ClientToken = "repaired-token");
            Assert.AreEqual("repaired-token", _initializedOptions.ClientToken);
        }

        [Test]
        public void FeatureFlagsUsesRuntimeConfiguration()
        {
            Initialize(_settings, options => options.Env = "runtime-env");
            try
            {
                Assert.DoesNotThrow(() => DdFlags.Enable());
            }
            finally
            {
                DdFlags.Shutdown();
            }
        }

        [Test]
        [UnityPlatform(include = new[] { RuntimePlatform.OSXEditor, RuntimePlatform.WindowsEditor, RuntimePlatform.LinuxEditor })]
        public void EditorWarningIsEmittedByInitializationAndNotByConstructionOrShutdown()
        {
            const string Warning = "Datadog SDK is running in Editor mode. No data will be sent to Datadog.";
            var warnings = new List<string>();
            Application.LogCallback onLog = (message, stack, type) =>
            {
                if (type == LogType.Warning)
                {
                    warnings.Add(message);
                }
            };
            Application.logMessageReceived += onLog;
            try
            {
                var platform = new DatadogNoOpPlatform();
                Assert.IsEmpty(warnings);

                LogAssert.Expect(LogType.Warning, Warning);
                Initialize(_settings, platform: platform);
                CollectionAssert.AreEqual(new[] { Warning }, warnings);

                DatadogSdk.Shutdown();
                CollectionAssert.AreEqual(new[] { Warning }, warnings);
            }
            finally
            {
                Application.logMessageReceived -= onLog;
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void NoOpPlatformDoesNotInstallManagedTracking(bool automatically)
        {
            _settings.RumEnabled = true;
            _settings.RumApplicationId = "application";
            _settings.AutomaticSceneTracking = true;
            _settings.VitalsUpdateFrequency = VitalsUpdateFrequency.Frequent;
            _settings.ForwardUnityLogs = true;
            _settings.FirstPartyHosts.Add(new FirstPartyHostOption("example.test", TracingHeaderType.Datadog));
            var handler = Debug.unityLogger.logHandler;
            var trackerCount = Resources.FindObjectsOfTypeAll<DatadogPerformanceTracker>().Length;
            if (Application.isEditor)
            {
                LogAssert.Expect(LogType.Warning, "Datadog SDK is running in Editor mode. No data will be sent to Datadog.");
            }

            var platform = new DatadogNoOpPlatform();
            if (automatically)
            {
                InitializeAutomatically(_settings, platform);
            }
            else
            {
                Initialize(_settings, platform: platform);
            }

            Assert.IsNotNull(DatadogSdk.Instance.RuntimeOptions);
            Assert.IsNull(DatadogSdk.Instance.ResourceTrackingHelper);
            Assert.IsNull(DatadogSdk.Instance.CurrentRumSessionContext);
            Assert.IsInstanceOf<DdNoOpLogger>(DatadogSdk.Instance.DefaultLogger);
            Assert.IsInstanceOf<DdNoOpRum>(DatadogSdk.Instance.Rum);
            Assert.AreSame(handler, Debug.unityLogger.logHandler);
            Assert.AreEqual(trackerCount, Resources.FindObjectsOfTypeAll<DatadogPerformanceTracker>().Length);
        }

        [Test]
        public void DuplicateCallsPreserveTheActiveSdkWithoutRunningCallbacks()
        {
            Initialize(_settings);
            var logger = DatadogSdk.Instance.DefaultLogger;
            var called = false;
            LogAssert.Expect(LogType.Warning, new Regex("Datadog SDK is already initialized or initializing"));
            DatadogSdk.Initialize(_ => called = true);
            Assert.IsFalse(called);
            Assert.AreSame(logger, DatadogSdk.Instance.DefaultLogger);
            _platform.Received(1).Init(Arg.Any<DatadogConfigurationOptions>());
        }

        [Test]
        public void ReentrantCallsDoNotInitializeTwice()
        {
            Initialize(_settings, _ => DatadogSdk.Initialize());
            _platform.Received(1).Init(Arg.Any<DatadogConfigurationOptions>());
            _logger.Received(1).Log(DdLogLevel.Warn, Arg.Any<string>());
        }

        [Test]
        [UnityPlatform(include = new[] { RuntimePlatform.OSXEditor, RuntimePlatform.WindowsEditor, RuntimePlatform.LinuxEditor })]
        public void PublicInitializeWithoutRegisteredPlatformUsesNoOp()
        {
            var called = false;
            LogAssert.Expect(LogType.Warning, "Datadog SDK is running in Editor mode. No data will be sent to Datadog.");
            DatadogSdk.Initialize(options =>
            {
                called = true;
                options.ClientToken = "runtime-token";
                options.RumEnabled = false;
                options.ForwardUnityLogs = false;
            });
            Assert.IsTrue(called);
            Assert.AreEqual("runtime-token", DatadogSdk.Instance.RuntimeOptions.ClientToken);
            _platform.DidNotReceive().Init(Arg.Any<DatadogConfigurationOptions>());
        }

        [Test]
        public void ProviderCleanupFailureStillStopsWorkerAndDropsManagedReferences()
        {
            _settings.RumEnabled = true;
            _settings.RumApplicationId = "application";
            var provider = Substitute.For<IRumContextProvider>();
            provider.When(value => value.Dispose()).Do(_ => throw new InvalidOperationException("dispose failed"));
            var worker = Substitute.For<DatadogWorker>();
            _platform.CreateWorker(Arg.Any<IInternalLogger>()).Returns(worker);
            _platform.CreateRumContextProvider().Returns(provider);
            _platform.InitRum(Arg.Any<DatadogConfigurationOptions>()).Returns(_ => throw new InvalidOperationException("managed failure"));
            LogAssert.Expect(LogType.Error, new Regex("Datadog SDK cleanup failed"));

            Initialize(_settings);

            worker.Received(1).Stop();
            worker.ClearReceivedCalls();
            DatadogSdk.Instance.SetUserInfo("after-failure");
            DatadogSdk.Instance.AddLogsAttribute("after-failure", true);
            worker.DidNotReceive().AddMessage(Arg.Any<IDatadogWorkerMessage>());
            Assert.IsNull(DatadogSdk.Instance.CurrentRumSessionContext);
            Assert.IsNull(DatadogSdk.Instance.ResourceTrackingHelper);
        }

        [Test]
        public void ShutdownLogsReleaseFailuresWithoutThrowingAndContinuesCleanup()
        {
            _settings.RumEnabled = true;
            _settings.RumApplicationId = "application";
            var provider = Substitute.For<IRumContextProvider>();
            provider.When(value => value.Dispose()).Do(_ => throw new InvalidOperationException("provider cleanup failed"));
            var worker = Substitute.For<DatadogWorker>();
            worker.When(value => value.Stop()).Do(_ => throw new InvalidOperationException("worker cleanup failed"));
            _platform.CreateWorker(Arg.Any<IInternalLogger>()).Returns(worker);
            _platform.CreateRumContextProvider().Returns(provider);
            _platform.InitRum(Arg.Any<DatadogConfigurationOptions>()).Returns(Substitute.For<IDdRumInternal>());
            Initialize(_settings);
            DatadogSdk.Instance.InternalLogger = _logger;

            Assert.DoesNotThrow(() => DatadogSdk.Shutdown());

            provider.Received(1).Dispose();
            worker.Received(1).Stop();
            _logger.Received(1).Log(DdLogLevel.Error, Arg.Is<string>(message => message.Contains("provider cleanup failed")));
            _logger.Received(1).Log(DdLogLevel.Error, Arg.Is<string>(message => message.Contains("worker cleanup failed")));
            Assert.IsNull(DatadogSdk.Instance.RuntimeOptions);
            Assert.IsNull(DatadogSdk.Instance.ResourceTrackingHelper);
            Assert.IsInstanceOf<DdNoOpLogger>(DatadogSdk.Instance.DefaultLogger);
            Assert.IsInstanceOf<DdNoOpRum>(DatadogSdk.Instance.Rum);
        }

        private void Initialize(DatadogConfigurationOptions settings,
            Action<DatadogConfigurationOptions> configure = null, IDatadogPlatform platform = null)
        {
            DatadogSdk.RegisterPlatform(platform ?? _platform);
            DatadogSdk.InitializeRuntime(
                () => DatadogConfigurationOptions.CreateRuntimeOptionsFromSettings(settings, configure));
        }

        private void InitializeAutomatically(DatadogConfigurationOptions settings, IDatadogPlatform platform)
        {
            if (settings != null && settings.Enabled && settings.AutomaticallyInitialize)
            {
                Initialize(settings, platform: platform);
            }
        }

        private void ConfigureScript(Action<DatadogConfigurationOptions> configure)
        {
            var script = ScriptableObject.CreateInstance<TestOptionsConfiguration>();
            script.ConfigureOptions = configure;
            _objects.Add(script);
            _settings.ConfigurationScript = script;
        }

        private class TestOptionsConfiguration : DatadogOptionsConfiguration
        {
            public Action<DatadogConfigurationOptions> ConfigureOptions;

            public override void Configure(DatadogConfigurationOptions options) => ConfigureOptions(options);
        }
    }
}
