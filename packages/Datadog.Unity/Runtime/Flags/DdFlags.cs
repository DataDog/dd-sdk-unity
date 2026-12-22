// Unless explicitly stated otherwise all files in this repository are licensed under the Apache License Version 2.0.
// This product includes software developed at Datadog (https://www.datadoghq.com/).
// Copyright 2025-Present Datadog, Inc.

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using Datadog.Unity.Core;
using Datadog.Unity.Logs;
using UnityEngine;

namespace Datadog.Unity.Flags
{
    /// <summary>
    /// Entry point for the Datadog Flags feature in Unity.
    ///
    /// <code>
    /// DdFlags.Enable(new FlagsConfiguration());
    /// var client = DdFlags.Instance.CreateClient();
    /// client.SetEvaluationContext(new FlagsEvaluationContext("user-123"), onComplete: success =>
    /// {
    ///     var showFeature = client.GetBooleanValue("show-new-feature", false);
    /// });
    /// </code>
    /// </summary>
    public class DdFlags
    {
        private static readonly object _enableLock = new();

        /// <summary>
        /// The singleton. Always non-null. Call <see cref="Enable"/> to configure it.
        /// Before <see cref="Enable"/> succeeds, <see cref="CreateClient"/> returns a
        /// <see cref="NoopFlagsClient"/> with reason <c>"DEFAULT"</c>.
        /// </summary>
        public static readonly DdFlags Instance = new();

        // Limits how long quitting waits for assignments that are not stored yet.
        private static readonly TimeSpan ShutdownFlushTimeout = TimeSpan.FromMilliseconds(500);

        // Unity gives this path only on the main thread, but ClearAllData can run on any thread.
        private static string _cacheDirectory;

        private FlagsConfiguration _configuration;
        private FlagsCache _cache;
        private EvpTelemetrySender _telemetrySender;
        private IInternalLogger _logger;
        private CanonicalFlagSelection _flagSelection;
        private FlagSelectionReporter _flagSelectionReporter;
        private volatile bool _isEnabled;
        private readonly Dictionary<string, IFlagsClient> _clients = new();
        private readonly object _lock = new();

        private DdFlags() { }

        // Runs even if the app never enables Flags, because ClearAllData must delete the assignments
        // that an earlier session stored.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void PrepareCache()
        {
            // The WebGL file system needs an explicit sync, and WebGL has no background threads.
            if (Application.platform == RuntimePlatform.WebGLPlayer)
            {
                return;
            }

            // The path is empty when the device storage is not available.
            var root = Application.persistentDataPath;
            if (string.IsNullOrEmpty(root))
            {
                return;
            }

            _cacheDirectory = Path.Combine(root, "com.datadoghq.unity.flags");
            DatadogSdk.ClearAllDataRequested -= ClearCache;
            DatadogSdk.ClearAllDataRequested += ClearCache;
        }

        internal static void ClearCache()
        {
            FlagsCache cache;
            lock (Instance._lock)
            {
                cache = Instance._cache;
            }

            cache ??= CreateCache(DatadogSdk.Instance?.InternalLogger);
            cache?.Clear();
        }

        // Returns null when this platform has no cache.
        private static FlagsCache CreateCache(IInternalLogger logger) =>
            _cacheDirectory == null ? null : new FlagsCache(new FlagsCacheFileStore(_cacheDirectory, logger));

        // Stored assignments can be fetched again, so they do not belong in a device backup.
        private static void ExcludeCacheFromBackup(IInternalLogger logger)
        {
#if UNITY_IOS && !UNITY_EDITOR
            try
            {
                Directory.CreateDirectory(_cacheDirectory);
                UnityEngine.iOS.Device.SetNoBackupFlag(_cacheDirectory);
            }
            catch (Exception e)
            {
                logger?.Log(DdLogLevel.Warn,
                    $"Unable to exclude cached flag assignments from backups ({e.GetType().Name}).");
            }
#endif
        }

        /// <summary>
        /// Enables the Datadog Flags feature. Must be called from the Unity main thread
        /// after Datadog SDK initialization. Subsequent calls are ignored.
        /// </summary>
        public static void Enable(FlagsConfiguration configuration = null)
        {
            lock (_enableLock)
            {
                if (Instance._isEnabled)
                {
                    DatadogSdk.Instance?.InternalLogger?.Log(DdLogLevel.Warn,
                        "DdFlags.Enable() called more than once — ignoring.");
                    return;
                }

                var logger = DatadogSdk.Instance?.InternalLogger;

                if (SynchronizationContext.Current == null)
                {
                    ReportMisconfiguration(logger,
                        "DdFlags.Enable() must be called from the Unity main thread. " +
                        "Automatic telemetry flushing will be disabled.");
                    // Non-fatal: continue in degraded mode without automatic flushing.
                }

                configuration ??= new FlagsConfiguration();

                var options = DatadogSdk.Instance.RuntimeOptions ?? DatadogConfigurationOptions.Load();

                if (string.IsNullOrEmpty(options?.Env))
                {
                    ReportMisconfiguration(logger,
                        "DdFlags.Enable() requires the Datadog 'Env' setting to be configured. " +
                        "Set Env during DatadogSdk.Initialize or in your DatadogSettings asset. " +
                        "Flag evaluations will return default values.");
                    return;
                }

                if (string.IsNullOrEmpty(options?.ClientToken))
                {
                    ReportMisconfiguration(logger,
                        "DdFlags.Enable() requires the Datadog 'ClientToken' setting to be configured. " +
                        "Set ClientToken during DatadogSdk.Initialize or in your DatadogSettings asset. " +
                        "Flag evaluations will return default values.");
                    return;
                }

                Instance.Configure(configuration, logger);
                Application.quitting += Shutdown;
            }
        }

        /// <summary>
        /// Shuts down the Flags feature, disposes all clients, and resets to pre-Enable state.
        /// Clients obtained before shutdown keep the flag selection they were created with.
        /// After calling <see cref="Enable"/> again, get new clients from <see cref="CreateClient"/>.
        /// </summary>
        internal static void Shutdown()
        {
            lock (_enableLock)
            {
                Application.quitting -= Shutdown;
                // Only flip _isEnabled — do not null out _configuration/_telemetrySender/_logger.
                // Nulling those fields under a different lock than CreateClient() uses (_lock)
                // creates a race where a concurrent CreateClient() could observe _isEnabled == true
                // and then hit NullReferenceException on _configuration.
                Instance._isEnabled = false;
            }

            Instance.ShutdownInternal();
        }

        /// <summary>
        /// Creates a flags client for the given name. Returns a <see cref="NoopFlagsClient"/>
        /// if the SDK has not been enabled yet.
        /// </summary>
        /// <remarks>
        /// Must be called from Unity's main thread.
        /// </remarks>
        public IFlagsClient CreateClient(string name = FlagsClient.DefaultName)
        {
            if (!_isEnabled)
            {
                return new NoopFlagsClient("DEFAULT", DatadogSdk.Instance?.InternalLogger);
            }

            lock (_lock)
            {
                if (_clients.TryGetValue(name, out var existingClient))
                {
                    return existingClient;
                }

                var options = DatadogSdk.Instance.RuntimeOptions ?? DatadogConfigurationOptions.Load();

                string precomputeEndpoint;
                if (!string.IsNullOrEmpty(_configuration.CustomFlagsEndpoint))
                {
                    precomputeEndpoint = _configuration.CustomFlagsEndpoint;
                }
                else if (options != null)
                {
                    precomputeEndpoint = FlagsEndpoints.GetPrecomputeEndpoint(options.Site);
                }
                else
                {
                    precomputeEndpoint = FlagsEndpoints.GetPrecomputeEndpoint(DatadogSite.Us1);
                }

                var sender = GetOrCreateSender(options);

                Action<ExposureEvent> onExposure = null;
                EvaluationAggregator evaluationAggregator = null;
                if (_configuration.TrackExposures)
                {
                    onExposure = sender.SendExposure;
                }

                if (_configuration.TrackEvaluations)
                {
                    evaluationAggregator = new EvaluationAggregator(
                        onFlush: events => sender.SendEvaluations(events),
                        flushIntervalSeconds: _configuration.EvaluationFlushIntervalSeconds);
                }

                var fetcher = new PrecomputeAssignmentsFetcher(
                    endpointUrl: precomputeEndpoint,
                    clientToken: options?.ClientToken ?? string.Empty,
                    applicationId: options?.RumApplicationId,
                    env: options?.Env ?? string.Empty,
                    logger: _logger,
                    flagSelection: _flagSelection,
                    flagSelectionReporter: _flagSelectionReporter);

                var client = new FlagsClient(
                    repository: new FlagsRepository(),
                    exposureTracker: new ExposureTracker(),
                    evaluationAggregator: evaluationAggregator,
                    fetcher: fetcher,
                    logger: _logger,
                    trackExposures: _configuration.TrackExposures,
                    trackEvaluations: _configuration.TrackEvaluations,
                    onExposure: onExposure,
                    cache: CreateClientCache(name, options));

                _clients[name] = client;
                return client;
            }
        }

        private FlagsClientCache CreateClientCache(string name, DatadogConfigurationOptions options)
        {
            if (_cache == null)
            {
                return null;
            }

            var site = options?.Site ?? DatadogSite.Us1;
            var env = options?.Env;
            var clientToken = options?.ClientToken;
            var customEndpoint = _configuration.CustomFlagsEndpoint;
            var flagSelection = _flagSelection;
            return new FlagsClientCache(_cache, name, context => FlagsCacheKey.Create(
                site, env, clientToken, customEndpoint, flagSelection, context));
        }

        internal IFlagsClient GetClient(string name = FlagsClient.DefaultName)
        {
            lock (_lock)
            {
                _clients.TryGetValue(name, out var client);
                return client;
            }
        }

        // Sets configuration and marks the instance as enabled.
        private void Configure(FlagsConfiguration configuration, IInternalLogger logger)
        {
            _configuration = configuration;
            _logger = logger;
            _flagSelectionReporter = new FlagSelectionReporter(logger);
            _flagSelection = ResolveFlagSelection(configuration.FlagSelection, _flagSelectionReporter);
            lock (_lock)
            {
                _cache = CreateCache(logger);
            }

            ExcludeCacheFromBackup(logger);
            _isEnabled = true;
        }

        // Every client shares one selection, so a dropped selection is reported once, when Flags is enabled.
        internal static CanonicalFlagSelection ResolveFlagSelection(
            FlagSelection selection,
            FlagSelectionReporter reporter,
            Func<FlagSelection, FlagSelectionResult> canonicalize = null)
        {
            FlagSelectionResult result;
            try
            {
                result = (canonicalize ?? FlagSelectionCanonicalizer.Canonicalize)(selection);
            }
            catch (Exception)
            {
                result = FlagSelectionResult.Dropped(FlagSelectionError.MalformedSelection);
            }

            if (result.Error.HasValue)
            {
                reporter.ReportDropped(result.Error.Value);
            }

            return result.Selection;
        }

        // Lazily creates the shared telemetry sender; reuses it on subsequent calls.
        private EvpTelemetrySender GetOrCreateSender(DatadogConfigurationOptions options)
        {
            if (_telemetrySender != null)
            {
                return _telemetrySender;
            }

            var site = options?.Site ?? DatadogSite.Us1;
            var exposureEndpoint = !string.IsNullOrEmpty(_configuration.CustomExposureEndpoint)
                ? _configuration.CustomExposureEndpoint
                : FlagsEndpoints.GetExposureEndpoint(site);
            var evaluationEndpoint = !string.IsNullOrEmpty(_configuration.CustomEvaluationEndpoint)
                ? _configuration.CustomEvaluationEndpoint
                : FlagsEndpoints.GetEvaluationEndpoint(site);

            _telemetrySender = new EvpTelemetrySender(
                clientToken: options?.ClientToken ?? string.Empty,
                exposureEndpoint: exposureEndpoint,
                evaluationEndpoint: evaluationEndpoint,
                env: options?.Env ?? string.Empty,
                logger: _logger);

            return _telemetrySender;
        }

        // Reports a misconfiguration: throws in editor/debug builds so developers catch it
        // immediately; logs at error level in production so the app never crashes.
        private static void ReportMisconfiguration(IInternalLogger logger, string message)
        {
            if (Application.isEditor || Debug.isDebugBuild)
            {
                throw new InvalidOperationException(message);
            }

            logger?.Log(DdLogLevel.Error, message);
        }

        private void ShutdownInternal()
        {
            List<IFlagsClient> clientsToDispose;
            FlagsCache cache;
            lock (_lock)
            {
                cache = _cache;
                clientsToDispose = new List<IFlagsClient>(_clients.Values);
                _clients.Clear();
            }

            foreach (var client in clientsToDispose)
            {
                client.Dispose();
            }

            cache?.Flush(ShutdownFlushTimeout);
        }
    }
}
