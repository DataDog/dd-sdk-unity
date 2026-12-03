// Unless explicitly stated otherwise all files in this repository are licensed under the Apache License Version 2.0.
// This product includes software developed at Datadog (https://www.datadoghq.com/).
// Copyright 2026-Present Datadog, Inc.

using System;
using System.Collections.Generic;
using Datadog.Unity.Logs;
using UnityEngine;

namespace Datadog.Unity
{
    public partial class DatadogSdk
    {
        private static IDatadogPlatform _registeredPlatform;

        private bool _initialized;
        private bool _initializing;
        private DatadogConfigurationOptions _runtimeOptions;

        internal DatadogConfigurationOptions RuntimeOptions => _runtimeOptions;

        /// <summary>
        /// Initializes the SDK on the Unity main thread using a copy of the settings asset, or SDK defaults
        /// if the asset is missing. The asset's configuration script runs before <paramref name="configure"/>.
        /// Disable Automatically Initialize in Datadog settings to control startup timing.
        /// Call from AfterAssembliesLoaded or later, after platform registration has completed.
        /// Activity before initialization is not monitored.
        /// </summary>
        /// <remarks>
        /// Callbacks run synchronously and cannot change build settings such as symbol output.
        /// A disabled settings asset keeps SDK integration disabled. Duplicate calls log a warning
        /// and preserve the active SDK. Configuration callback failures are logged and leave
        /// managed APIs using no-op implementations.
        /// </remarks>
        /// <param name="configure">Optional overrides applied after the asset's configuration script.</param>
        public static void Initialize(Action<DatadogConfigurationOptions> configure = null)
        {
            InitializeRuntime(() => DatadogConfigurationOptions.CreateRuntimeOptions(configure));
        }

        internal static void RegisterPlatform(IDatadogPlatform platform)
        {
            _registeredPlatform = platform;
        }

        internal static void InitializeRuntime(
            Func<DatadogConfigurationOptions> createOptions)
        {
            if (!Instance.CanInitialize())
            {
                return;
            }

            Instance._initializing = true;
            DatadogConfigurationOptions options = null;
            var logger = Instance.InternalLogger;
            try
            {
                options = createOptions();
                if (!options.Enabled)
                {
                    return;
                }

                NormalizeConfiguration(options);
                var platform = _registeredPlatform ?? new DatadogNoOpPlatform();
                platform.Init(options);
                if (Instance.Init(platform, options))
                {
                    Instance._runtimeOptions = options;
                    options = null;
                    if (Application.isEditor && platform is DatadogNoOpPlatform)
                    {
                        Debug.LogWarning("Datadog SDK is running in Editor mode. No data will be sent to Datadog.");
                    }
                }
                else
                {
                    logger.Log(DdLogLevel.Error, "Datadog SDK managed initialization failed.");
                }
            }
            catch (Exception exception)
            {
                Instance.CleanupFailedInitialization();
                logger.Log(DdLogLevel.Error, $"Datadog SDK initialization failed: {exception}");
            }
            finally
            {
                Instance._initializing = false;
                if (options != null)
                {
                    UnityEngine.Object.Destroy(options);
                }
            }
        }

        private bool CanInitialize()
        {
            if (_initialized || _initializing)
            {
                InternalLogger.Log(DdLogLevel.Warn, "Datadog SDK is already initialized or initializing. Ignoring Initialize.");
                return false;
            }

            return true;
        }

        private void CleanupFailedInitialization()
        {
            try
            {
                ReleaseResources(false);
            }
            catch (Exception exception)
            {
                InternalLogger.Log(DdLogLevel.Error, $"Datadog SDK cleanup failed: {exception}");
            }
            finally
            {
                ResetInactiveState();
            }
        }

        private static void NormalizeConfiguration(DatadogConfigurationOptions options)
        {
            options.Env = string.IsNullOrEmpty(options.Env) ? "prod" : options.Env;
            options.CustomEndpoint ??= string.Empty;
            options.FirstPartyHosts ??= new List<FirstPartyHostOption>();
            options.CustomResourceHeaders ??= new List<string>();
            options.SessionSampleRate = DeterministicSampler.NormalizeRate(options.SessionSampleRate);
            options.TraceSampleRate = DeterministicSampler.NormalizeRate(options.TraceSampleRate);
            options.TelemetrySampleRate = DeterministicSampler.NormalizeRate(options.TelemetrySampleRate);
            if (options.RumEnabled && string.IsNullOrEmpty(options.RumApplicationId))
            {
                Instance.InternalLogger.Log(DdLogLevel.Error, "Datadog RUM is enabled but an Application ID is not set.");
                options.RumEnabled = false;
            }
        }
    }
}
