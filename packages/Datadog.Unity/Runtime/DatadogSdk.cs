// Unless explicitly stated otherwise all files in this repository are licensed under the Apache License Version 2.0.
// This product includes software developed at Datadog (https://www.datadoghq.com/).
// Copyright 2023-Present Datadog, Inc.

using System;
using System.Collections.Generic;
using System.Reflection;
using Datadog.Unity.Core;
using Datadog.Unity.Logs;
using Datadog.Unity.Rum;
using Datadog.Unity.Worker;
using JetBrains.Annotations;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Datadog.Unity
{
    /// <summary>
    /// Provides access to Datadog SDK initialization, logging, and RUM.
    /// </summary>
    /// <remarks>
    /// Datadog APIs are safe to call from any application thread unless otherwise documented.
    /// Concurrent calls have no guaranteed execution order, so we recommend calling the SDK
    /// from a single thread to keep reported analytics consistent.
    /// </remarks>
    public partial class DatadogSdk
    {
        public static readonly DatadogSdk Instance = new();

        /// <summary>
        /// Lets assemblies that this one does not reference delete their own data in <see cref="ClearAllData"/>.
        /// </summary>
        internal static event Action ClearAllDataRequested;

        private IDatadogPlatform _platform;

        private DdUnityLogHandler _logHandler;
        private DatadogWorker _worker;
        private IInternalLogger _internalLogger;
        private ResourceTrackingHelper _resourceTrackingHelper;
        private IRumContextProvider _rumContextProvider;

        private GameObject _performanceTrackerObject;

        /// <summary>
        /// Gets the full semantic version of the SDK reported to Datadog.
        /// </summary>
        public static string SdkVersion
        {
            get
            {
                var assembly = typeof(DatadogSdk).Assembly;
                var informationalVersion = assembly
                    .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
                if (!string.IsNullOrEmpty(informationalVersion))
                {
                    return informationalVersion;
                }

                var version = assembly.GetName().Version;
                return version != null ? $"{version.Major}.{version.Minor}.{version.Build}" : "0.0.0";
            }
        }

        private DatadogSdk()
        {
            ResetInactiveState();
        }

        /// <summary>
        /// The default logger. This logger is used when intercepting Unity logs.
        /// </summary>
        /// <remarks>
        /// A logger obtained before <see cref="Initialize"/> remains a no-op afterward.
        /// </remarks>
        public DdLogger DefaultLogger
        {
            get; private set;
        }

        /// <summary>
        /// The instance of the RUM feature of the Datadog SDK. If RUM is not enabled,
        /// this property returns a NoOp implementation of the RUM interface, and will never return null.
        /// </summary>
        public IDdRum Rum { get; private set; }

        internal IInternalLogger InternalLogger
        {
            get { return _internalLogger;  }
            set
            {
                _internalLogger = value ?? new PassThroughInternalLogger();
            }
        }

        /// <summary>
        /// Provides access to the logic used to generate and inject trace context. If you're using
        /// <see cref="DatadogTrackedWebRequest"/>, HTTP requests are tracked automatically. Use
        /// ResourceTrackingHelper only if you need lower-level control, e.g. to manually inject
        /// trace context into requests made with a different HTTP client implementation.
        /// </summary>
        public ResourceTrackingHelper ResourceTrackingHelper => _resourceTrackingHelper;

        internal RumSessionContext CurrentRumSessionContext => _rumContextProvider?.Current;

        internal IRumContextProvider CreateRumContextProvider()
        {
            return _platform?.CreateRumContextProvider() ?? NoOpRumContextProvider.Instance;
        }

        /// <summary>
        /// Shuts down the Datadog SDK.
        /// </summary>
        internal static void Shutdown()
        {
            Instance.ShutdownInstance(false);
        }

        /// <summary>
        /// Sets the verbosity level of the SDK. This will affect the amount of logs that the SDK will output.
        /// </summary>
        /// <param name="logLevel">The level of SDK verbosity.</param>
        public void SetSdkVerbosity(CoreLoggerLevel logLevel)
        {
            InternalHelpers.Wrap("SetSdkVerbosity", () =>
            {
                _platform.SetVerbosity(logLevel);
            });
        }

        /// <summary>
        /// Sets the tracking consent regarding the data collection for this instance of the Datadog SDK.
        ///
        /// Datadog always defaults to TrackingConsent.Pending, and it is expected that you call this method after
        /// asking the end user for their consent to track data.
        /// </summary>
        /// <remarks>
        /// Calls before <see cref="Initialize"/> are ignored. Apply the user's current consent
        /// after initialization, even if the consent decision was obtained earlier.
        /// </remarks>
        /// <param name="trackingConsent">The current value for tracking consent.</param>
        public void SetTrackingConsent(TrackingConsent trackingConsent)
        {
            InternalHelpers.Wrap("SetTrackingConsent", () =>
            {
                _platform.SetTrackingConsent(trackingConsent);
            });
        }

        /// <summary>
        /// Replaces the current user's ID, name, email, and extra info, including attributes added by
        /// <see cref="AddUserExtraInfo"/>. Subsequent logs, traces, and RUM events include this information.
        /// A null or empty ID logs a warning and leaves the current user unchanged.
        /// </summary>
        /// <param name="id">The non-empty ID for the user.</param>
        /// <param name="name">The user's name. Null or empty values are omitted.</param>
        /// <param name="email">The user's email. Null or empty values are omitted.</param>
        /// <param name="extraInfo">Custom user attributes. The keys "id", "name", "email", and "anonymous_id"
        /// are reserved; their values are ignored with a warning. Null or empty maps set no extra info.</param>
        public void SetUserInfo(
            string id,
            string name = null,
            string email = null,
            Dictionary<string, object> extraInfo = null)
        {
            if (string.IsNullOrEmpty(id))
            {
                _internalLogger.Log(DdLogLevel.Warn, "SetUserInfo requires a non-empty id. Ignoring.");
                return;
            }
            InternalHelpers.Wrap("SetUserInfo", () =>
            {
                _worker?.AddMessage(new DdSdkProcessor.SetUserInfoMessage(
                    id,
                    string.IsNullOrEmpty(name) ? null : name,
                    string.IsNullOrEmpty(email) ? null : email,
                    FilterUserExtraInfo(extraInfo)));
            });
        }

        /// <summary>
        /// Clears the current user's ID, name, email, and custom attributes.
        /// Subsequent logs and RUM events will not include this information.
        ///
        /// After this call, subsequent updates for any still-active RUM sessions or views will carry no user information.
        /// On iOS and Android, call <see cref="IDdRum.StopSession"/> or <see cref="IDdRum.StopView"/>
        /// before clearing to retain user information on that session or view.
        /// Stopping views is not supported on WebGL.
        /// </summary>
        public void ClearUserInfo()
        {
            InternalHelpers.Wrap("ClearUserInfo", () =>
            {
                _worker?.AddMessage(new DdSdkProcessor.ClearUserInfoMessage());
            });
        }

        /// <summary>
        /// Adds custom user attributes, replacing existing values with the same keys.
        /// The user's ID, name, and email are unchanged. If no user is set, events include the extra info alone.
        /// </summary>
        /// <param name="extraInfo">Custom user attributes. The keys "id", "name", "email", and "anonymous_id"
        /// are reserved; their values are ignored with a warning. Null or empty maps have no effect.</param>
        public void AddUserExtraInfo(Dictionary<string, object> extraInfo)
        {
            InternalHelpers.Wrap("AddUserExtraInfo", () =>
            {
                var filteredExtraInfo = FilterUserExtraInfo(extraInfo);
                if (filteredExtraInfo == null || filteredExtraInfo.Count == 0)
                {
                    return;
                }

                _worker?.AddMessage(new DdSdkProcessor.AddUserExtraInfoMessage(filteredExtraInfo));
            });
        }

        private Dictionary<string, object> FilterUserExtraInfo(Dictionary<string, object> extraInfo)
        {
            if (extraInfo == null)
            {
                return null;
            }

            var filtered = new Dictionary<string, object>();
            foreach (var item in extraInfo)
            {
                switch (item.Key)
                {
                    case "id":
                    case "name":
                    case "email":
                    case "anonymous_id":
                        _internalLogger.Log(DdLogLevel.Warn, $"User extra info key '{item.Key}' is reserved. Ignoring.");
                        break;
                    default:
                        filtered[item.Key] = item.Value;
                        break;
                }
            }

            return filtered;
        }

        /// <summary>
        /// Creates a logger with the given logging options.
        /// </summary>
        /// <remarks>
        /// A logger created before <see cref="Initialize"/> remains a no-op afterward.
        /// Create loggers after initialization.
        /// </remarks>
        /// <param name="options">The options for the logger.</param>
        /// <returns>A logger, or a no-op logger if the SDK is not initialized or creation fails.</returns>
        public DdLogger CreateLogger(DatadogLoggingOptions options)
        {
            try
            {
                return _platform.CreateLogger(options, _worker) ?? new DdNoOpLogger();
            }
            catch (Exception e)
            {
                var internalLogger = DatadogSdk.Instance.InternalLogger;
                internalLogger?.Log(DdLogLevel.Warn, $"Error creating logger: {e}");
                internalLogger?.Log(DdLogLevel.Warn, "A NoOp logger will be used instead.");

                internalLogger?.TelemetryError("Error creating logger", e);

                return new DdNoOpLogger();
            }
        }

        /// <summary>
        /// Add a custom attribute to all future logs sent by all loggers.
        ///
        /// Values can be nested up to 10 levels deep. Keys using more than 10 levels will be sanitized by SDK.
        /// </summary>
        /// <param name="key">The key of the attribute to add.</param>
        /// <param name="value">The value of the attribute.</param>
        public void AddLogsAttribute(string key, object value)
        {
            if (key == null)
            {
                _internalLogger.Log(DdLogLevel.Warn, "Attempting to add `null` key to logs attributes. Ignoring.");
                return;
            }

            InternalHelpers.Wrap("AddLogsAttribute", () =>
            {
                _worker?.AddMessage(DdSdkProcessor.AddGlobalAttributesMessage.Create(new Dictionary<string, object> { { key, value } }));
            });
        }

        /// <summary>
        /// Add multiple custom attribute to all future logs sent by all loggers. This call will replace values
        /// on previous attributes if they exit.
        ///
        /// Values can be nested up to 10 levels deep. Keys using more than 10 levels will be sanitized by SDK.
        /// </summary>
        /// <param name="attributes">A map of custom attributes.</param>
        public void AddLogsAttributes(Dictionary<string, object> attributes)
        {
            InternalHelpers.Wrap("AddLogsAttributes", () =>
            {
                _worker?.AddMessage(DdSdkProcessor.AddGlobalAttributesMessage.Create(attributes));
            });
        }

        /// <summary>
        /// Remove a custom attribute from all future logs sent by all loggers.
        ///
        /// Previous logs won't lose the attribute value associated with this [key] if
        /// they were created prior to this call.
        /// </summary>
        /// <param name="key">The key of the attribute to remove.</param>
        public void RemoveLogsAttribute(string key)
        {
            if (key == null)
            {
                _internalLogger.Log(DdLogLevel.Warn, "Attempting to remove `null` key from logs attributes. Ignoring.");
                return;
            }

            InternalHelpers.Wrap("AddLogsAttributes", () =>
            {
                _worker?.AddMessage(DdSdkProcessor.RemoveGlobalAttributeMessage.Create(key));
            });
        }

        /// <summary>
        /// Clear all data currently stored by the Datadog SDK. This includes feature flag assignments
        /// that Datadog Flags stored for later sessions. Flags that are in use stay in use.
        /// </summary>
        public void ClearAllData()
        {
            InternalHelpers.Wrap("ClearAllData", () =>
            {
                _platform.ClearAllData();
            });
            InternalHelpers.Wrap("ClearAllData", () =>
            {
                ClearAllDataRequested?.Invoke();
            });
        }

        internal static void InitWithPlatform(IDatadogPlatform platform, DatadogConfigurationOptions options)
        {
            Instance.Init(platform, options);
        }

        private bool Init(IDatadogPlatform platform, DatadogConfigurationOptions options)
        {
            try
            {
                _platform = platform;

                if (platform is not DatadogNoOpPlatform)
                {
                    // Create our worker thread
                    _worker = _platform.CreateWorker(_internalLogger);
                    _worker.AddProcessor(DdSdkProcessor.SdkTargetName, new DdSdkProcessor(_platform));

                    _worker.AddProcessor(DdLogsProcessor.LogsTargetName, new DdLogsProcessor());
                    _internalLogger = new InternalLogger(_worker, _platform);
                    _rumContextProvider = options.RumEnabled
                        ? CreateRumContextProvider()
                        : NoOpRumContextProvider.Instance;
                    _resourceTrackingHelper = new ResourceTrackingHelper(options, _rumContextProvider);

                    var loggingOptions = new DatadogLoggingOptions()
                    {
                        RemoteLogThreshold = DdLogHelpers.LogTypeToDdLogLevel(options.RemoteLogThreshold),
                    };
                    DefaultLogger = CreateLogger(loggingOptions);

                    if (options.RumEnabled)
                    {
                        EnableRum(options);
                    }

                    if (options.ForwardUnityLogs)
                    {
                        _logHandler = new (DefaultLogger, options.RumEnabled ? Rum : null);
                        _logHandler.Attach();
                    }

                    _worker.Start();
                }

                Application.quitting += OnQuitting;
                _initialized = true;
                return true;
            }
            catch (Exception e)
            {
                _internalLogger?.TelemetryError("Error initializing DatadogSdk", e);
                CleanupFailedInitialization();
                return false;
            }
        }

        private void EnableRum(DatadogConfigurationOptions options)
        {
            // Require an application ID
            if (string.IsNullOrEmpty(options.RumApplicationId))
            {
                _internalLogger.Log(DdLogLevel.Error, "Datadog RUM is enabled but an Application ID is not set.");
                return;
            }

            // Prepare our interface to the platform-specific RUM API, and register it to handle worker messages in a
            // background thread
            var platformRum = _platform.InitRum(options);
            _worker.AddProcessor(DdRumProcessor.RumTargetName, new DdRumProcessor(platformRum));

            // Create our main-thread IDdRum interface, which will enqueue messages for the worker-thread implementation
            // to handle
            var rumProxy = new DdWorkerProxyRum(_worker);
            Rum = rumProxy;

            // If we're configured to send performance metrics, instantiate a helper object that will observe frame
            // timings from within the Unity scene
            if (options.VitalsUpdateFrequency != VitalsUpdateFrequency.None)
            {
                // Create a persistent GameObject and add the DatadogPerformanceTracker behavior to it
                _performanceTrackerObject = new GameObject("DatadogPerformanceTracker");
                var performanceTracker = _performanceTrackerObject.AddComponent<DatadogPerformanceTracker>();
                _performanceTrackerObject.hideFlags = HideFlags.HideAndDontSave;
                UnityEngine.Object.DontDestroyOnLoad(_performanceTrackerObject);

                // Determine how often we should read from the PerformanceTracker and pass the latest performance
                // metrics into the platform SDK
                float reportIntervalSeconds;
                switch (options.VitalsUpdateFrequency)
                {
                    case VitalsUpdateFrequency.Frequent:
                        reportIntervalSeconds = 0.1f;
                        break;
                    case VitalsUpdateFrequency.Average:
                        reportIntervalSeconds = 0.5f;
                        break;
                    default:
                        reportIntervalSeconds = 1.0f;
                        break;
                }

                // Pass a reference to our performance tracker into the RUM proxy, and configure it to periodically
                // sample the latest values (on the main thread) and initiate updateExternalRefreshRate calls
                rumProxy.InitPerformanceTracker(performanceTracker, reportIntervalSeconds);
            }

            // Track scene changes as RUM Views, if configured to do so
            if (options.AutomaticSceneTracking)
            {
                SceneManager.activeSceneChanged += SceneManagerOnActiveSceneChanged;
                var scene = SceneManager.GetActiveScene();
                if (scene.IsValid() && scene.isLoaded)
                {
                    SceneManagerOnActiveSceneChanged(default(Scene), scene);
                }
            }
        }

        private void SceneManagerOnActiveSceneChanged(Scene previousScene, Scene nextScene)
        {
            Rum.StartView(nextScene.path, nextScene.name, new Dictionary<string, object>()
            {
                { "is_sub_scene", nextScene.isSubScene },
                { "is_loaded", nextScene.isLoaded },
            });
        }

        /// <summary>
        /// Cleans up internal state owned by the SDK, either when quitting the application or when tearing down test
        /// state.
        /// </summary>
        /// <param name="isQuitting">Whether we're being called in response to <c>Application.quitting</c>.</param>
        private void ShutdownInstance(bool isQuitting)
        {
            try
            {
                ReleaseResources(isQuitting);
            }
            finally
            {
                ResetInactiveState();
            }
        }

        private void ReleaseResources(bool isQuitting)
        {
            Application.quitting -= OnQuitting;
            SceneManager.activeSceneChanged -= SceneManagerOnActiveSceneChanged;
            var performanceTracker = _performanceTrackerObject;
            var contextProvider = _rumContextProvider;
            var logHandler = _logHandler;
            var worker = _worker;
            var platform = _platform;
            var runtimeOptions = _runtimeOptions;
            _performanceTrackerObject = null;
            _rumContextProvider = null;
            _resourceTrackingHelper = null;
            _logHandler = null;
            _worker = null;
            _runtimeOptions = null;

            Release(() =>
            {
                // Unity destroys scene objects when the application quits.
                if (!isQuitting && performanceTracker != null)
                {
                    UnityEngine.Object.Destroy(performanceTracker);
                }
            });
            Release(() => contextProvider?.Dispose());
            Release(() => logHandler?.Detach());
            Release(() => worker?.Stop());
            Release(() => (platform as IDisposable)?.Dispose());
            Release(() =>
            {
                if (runtimeOptions != null)
                {
                    UnityEngine.Object.Destroy(runtimeOptions);
                }
            });
            void Release(Action action)
            {
                try
                {
                    action();
                }
                catch (Exception exception)
                {
                    InternalLogger.Log(DdLogLevel.Error, $"Datadog SDK cleanup failed: {exception}");
                }
            }
        }

        private void ResetInactiveState()
        {
            _platform = new DatadogNoOpPlatform();
            DefaultLogger = new DdNoOpLogger();
            Rum = new DdNoOpRum();
            _internalLogger = new PassThroughInternalLogger();
            _initialized = false;
        }

        private void OnQuitting()
        {
            ShutdownInstance(true);
        }

        internal class ConfigKeys
        {
            internal const string Source = "_dd.source";
            internal const string ErrorSourceType = "_dd.error.source_type";
            internal const string BuildId = "_dd.build_id";
            internal const string SdkVersion = "_dd.sdk_version";
            internal const string NativeSourceType = "_dd.native_source_type";
        }
    }
}
