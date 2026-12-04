// Unless explicitly stated otherwise all files in this repository are licensed under the Apache License Version 2.0.
// This product includes software developed at Datadog (https://www.datadoghq.com/).
// Copyright 2023-Present Datadog, Inc.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using Datadog.Unity.Core;
using Datadog.Unity.Logs;
using Datadog.Unity.Rum;
using Datadog.Unity.Worker;
using UnityEngine;

namespace Datadog.Unity.Desktop
{
    internal sealed class DatadogDesktopPlatform : IDatadogPlatform, IDisposable
    {
        private readonly ConcurrentBag<DatadogDesktopLogger> _loggers = new();
        private IntPtr _core;
        private IntPtr _logging;

        public void Init(DatadogConfigurationOptions options)
        {
            if (_core != IntPtr.Zero)
            {
                return;
            }

            var configuration = DatadogNative.CreateCoreConfiguration(options.ClientToken, options.ServiceName, options.Env);
            if (configuration == IntPtr.Zero)
            {
                throw new InvalidOperationException("Failed to create the native Datadog core configuration.");
            }

            try
            {
                Directory.CreateDirectory(Application.persistentDataPath);
                DatadogNative.SetCoreStoragePath(configuration, Application.persistentDataPath);
                DatadogNative.SetCoreSite(configuration, ToNativeSite(options.Site));
                DatadogNative.SetCoreVersion(configuration, Application.version);
                DatadogNative.SetCoreBatchSize(configuration, options.BatchSize);
                DatadogNative.SetCoreUploadFrequency(configuration, options.UploadFrequency);
                DatadogNative.SetCoreBatchProcessingLevel(configuration, options.BatchProcessingLevel);
                DatadogNative.SetCoreDiagnosticThreshold(configuration, options.SdkVerbosity switch
                {
                    CoreLoggerLevel.Debug => DatadogNative.DiagnosticLevel.Debug,
                    CoreLoggerLevel.Warn => DatadogNative.DiagnosticLevel.Warning,
                    _ => DatadogNative.DiagnosticLevel.Error,
                });
                DatadogNative.SetCoreSource(configuration, "unity");
                DatadogNative.SetCoreSdkVersion(configuration, DatadogSdk.SdkVersion);
                if (!string.IsNullOrEmpty(options.CustomEndpoint))
                {
                    DatadogNative.SetCoreCustomEndpoint(configuration, options.CustomEndpoint);
                }

                _core = DatadogNative.CreateCore(configuration, TrackingConsent.Pending);
            }
            finally
            {
                DatadogNative.DestroyCoreConfiguration(configuration);
            }

            if (_core == IntPtr.Zero)
            {
                throw new InvalidOperationException("Failed to create the native Datadog SDK core.");
            }

            _logging = DatadogNative.InitLogging(_core);
            if (_logging == IntPtr.Zero)
            {
                throw new InvalidOperationException("Failed to register the native Datadog Logs feature.");
            }
        }

        internal void Start()
        {
            if (_core == IntPtr.Zero || !DatadogNative.StartCore(_core))
            {
                throw new InvalidOperationException("Failed to start the native Datadog SDK core.");
            }
        }

        public void SetTrackingConsent(TrackingConsent trackingConsent)
        {
            DatadogNative.SetTrackingConsent(_core, trackingConsent);
        }

        public void Dispose()
        {
            if (_core == IntPtr.Zero)
            {
                return;
            }

            DatadogNative.StopCore(_core);
            while (_loggers.TryTake(out var logger))
            {
                logger.Dispose();
            }

            DatadogNative.DestroyLogging(_logging);
            _logging = IntPtr.Zero;
            DatadogNative.DestroyCore(_core);
            _core = IntPtr.Zero;
        }

        private static DatadogNative.Site ToNativeSite(DatadogSite site)
        {
            return site switch
            {
                DatadogSite.Us1 => DatadogNative.Site.Us1,
                DatadogSite.Us3 => DatadogNative.Site.Us3,
                DatadogSite.Us5 => DatadogNative.Site.Us5,
                DatadogSite.Eu1 => DatadogNative.Site.Eu1,
                DatadogSite.Us1Fed => DatadogNative.Site.Us1Fed,
                DatadogSite.Ap1 => DatadogNative.Site.Ap1,
                DatadogSite.Ap2 => DatadogNative.Site.Ap2,
            };
        }

        public DatadogWorker CreateWorker(IInternalLogger logger) => new PassthroughWorker();

        public DdLogger CreateLogger(DatadogLoggingOptions options, DatadogWorker worker)
        {
            if (_core == IntPtr.Zero)
            {
                return new DdNoOpLogger();
            }

            var configuration = DatadogNative.CreateLoggerConfiguration();
            if (configuration == IntPtr.Zero)
            {
                throw new InvalidOperationException("Failed to create the native Datadog logger configuration.");
            }

            IntPtr logger;
            try
            {
                DatadogNative.SetLoggerService(configuration, options.Service);
                DatadogNative.SetLoggerName(configuration, options.Name);
                DatadogNative.SetLoggerEnrichWithRumContext(configuration, options.BundleWithRumEnabled);
                logger = DatadogNative.CreateLogger(_logging, configuration);
            }
            finally
            {
                DatadogNative.DestroyLoggerConfiguration(configuration);
            }

            if (logger == IntPtr.Zero)
            {
                throw new InvalidOperationException("Failed to create a native Datadog logger.");
            }

            var innerLogger = new DatadogDesktopLogger(options.RemoteLogThreshold, options.RemoteSampleRate, logger);
            _loggers.Add(innerLogger);
            return new DdWorkerProxyLogger(worker, innerLogger);
        }

        public IDdRumInternal InitRum(DatadogConfigurationOptions options) => new DdNoOpRum();

        public IRumContextProvider CreateRumContextProvider() => NoOpRumContextProvider.Instance;

        public string GetNativeStack(Exception error) => string.Empty;

        public void SetVerbosity(CoreLoggerLevel logLevel)
        {
        }

        public void AddLogsAttributes(Dictionary<string, object> attributes)
        {
            if (attributes == null || _logging == IntPtr.Zero)
            {
                return;
            }

            foreach (var attribute in attributes)
            {
                using var value = new DatadogNativeAttribute(attribute.Value);
                DatadogNative.AddLogsAttribute(_logging, attribute.Key, ref value.Value);
            }
        }

        public void RemoveLogsAttribute(string key)
        {
            DatadogNative.RemoveLogsAttribute(_logging, key);
        }

        public void SetUserInfo(string id, string name, string email, Dictionary<string, object> extraInfo)
        {
            if (_core == IntPtr.Zero)
            {
                return;
            }

            using var nativeExtraInfo = new DatadogNativeAttribute(extraInfo);
            DatadogNative.SetUserInfo(_core, id, name, email, ref nativeExtraInfo.Value);
        }

        public void ClearUserInfo()
        {
            DatadogNative.ClearUserInfo(_core);
        }

        public void AddUserExtraInfo(Dictionary<string, object> extraInfo)
        {
            if (extraInfo == null || _core == IntPtr.Zero)
            {
                return;
            }

            using var nativeExtraInfo = new DatadogNativeAttribute(extraInfo);
            DatadogNative.AddUserExtraInfo(_core, ref nativeExtraInfo.Value);
        }

        public void SendDebugTelemetry(string message)
        {
        }

        public void SendDebugTelemetry(string message, IDictionary<string, object> attributes)
        {
        }

        public void SendErrorTelemetry(string message, string stack, string kind)
        {
        }

        public void ClearAllData()
        {
        }
    }
}
