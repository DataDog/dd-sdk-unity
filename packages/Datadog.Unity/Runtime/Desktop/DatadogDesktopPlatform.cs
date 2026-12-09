// Unless explicitly stated otherwise all files in this repository are licensed under the Apache License Version 2.0.
// This product includes software developed at Datadog (https://www.datadoghq.com/).
// Copyright 2023-Present Datadog, Inc.

using System;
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
        // Keep native core and feature handles alive until each platform call returns.
        private readonly object _lifecycleLock = new();
        private IntPtr _core;
        private IntPtr _logging;
        private DatadogDesktopRum _rum;

        ~DatadogDesktopPlatform()
        {
            try
            {
                Dispose();
            }
            catch (Exception)
            {
                // Bridge cleanup is best effort during finalization.
            }
        }

        public void Init(DatadogConfigurationOptions options)
        {
            lock (_lifecycleLock)
            {
                if (_core != IntPtr.Zero)
                {
                    return;
                }

                try
                {
                    InitializeCore(options);
                    _logging = DatadogNative.InitLogging(_core);
                    if (_logging == IntPtr.Zero)
                    {
                        throw new InvalidOperationException("Failed to register the native Datadog Logs feature.");
                    }

                    if (options.RumEnabled)
                    {
                        try
                        {
                            _rum = new DatadogDesktopRum(_core, options);
                        }
                        catch (Exception exception)
                        {
                            DatadogSdk.Instance.InternalLogger.Log(DdLogLevel.Error,
                                $"Datadog desktop RUM was disabled because initialization failed. {exception.Message}");
                        }
                    }

                    if (!DatadogNative.StartCore(_core))
                    {
                        throw new InvalidOperationException("Failed to start the native Datadog SDK core.");
                    }
                }
                catch
                {
                    Dispose();
                    throw;
                }
            }
        }

        private void InitializeCore(DatadogConfigurationOptions options)
        {
            var serviceName = options.ServiceName;
            if (string.IsNullOrEmpty(serviceName))
            {
                serviceName = string.IsNullOrEmpty(Application.identifier)
                    ? Application.productName
                    : Application.identifier;
            }

            var configuration = DatadogNative.CreateCoreConfiguration(options.ClientToken, serviceName, options.Env);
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
        }

        public void SetTrackingConsent(TrackingConsent trackingConsent)
        {
            lock (_lifecycleLock)
            {
                DatadogNative.SetTrackingConsent(_core, trackingConsent);
            }
        }

        public void Dispose()
        {
            // The registered platform can be reused after cleanup, so finalization stays enabled.
            lock (_lifecycleLock)
            {
                if (_core == IntPtr.Zero)
                {
                    return;
                }

                _rum?.Dispose();
                _rum = null;
                DatadogNative.DestroyLogging(_logging);
                _logging = IntPtr.Zero;
                DatadogNative.DestroyCore(_core);
                _core = IntPtr.Zero;
            }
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
            lock (_lifecycleLock)
            {
                if (_core == IntPtr.Zero || worker == null)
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

                var innerLogger = new DatadogDesktopLogger(options.RemoteLogThreshold, options.RemoteSampleRate, logger, _lifecycleLock);
                return new DdWorkerProxyLogger(worker, innerLogger);
            }
        }

        public IDdRumInternal InitRum(DatadogConfigurationOptions options)
        {
            lock (_lifecycleLock)
            {
                if (_rum != null)
                {
                    return _rum;
                }

                return new DdNoOpRum();
            }
        }

        public IRumContextProvider CreateRumContextProvider()
        {
            lock (_lifecycleLock)
            {
                if (_rum != null)
                {
                    return _rum.ContextProvider;
                }

                return NoOpRumContextProvider.Instance;
            }
        }

        public string GetNativeStack(Exception error) => string.Empty;

        public void SetVerbosity(CoreLoggerLevel logLevel)
        {
        }

        public void AddLogsAttributes(Dictionary<string, object> attributes)
        {
            if (attributes == null)
            {
                return;
            }

            var nativeAttributes = new List<(string Key, DatadogNativeAttribute Value)>(attributes.Count);
            try
            {
                // Conversion can invoke caller code; finish it before taking the lifecycle lock.
                foreach (var attribute in attributes)
                {
                    nativeAttributes.Add((attribute.Key, new DatadogNativeAttribute(attribute.Value)));
                }

                lock (_lifecycleLock)
                {
                    if (_logging == IntPtr.Zero)
                    {
                        return;
                    }

                    foreach (var attribute in nativeAttributes)
                    {
                        var value = attribute.Value;
                        DatadogNative.AddLogsAttribute(_logging, attribute.Key, ref value.Value);
                    }
                }
            }
            finally
            {
                foreach (var attribute in nativeAttributes)
                {
                    attribute.Value.Dispose();
                }
            }
        }

        public void RemoveLogsAttribute(string key)
        {
            lock (_lifecycleLock)
            {
                DatadogNative.RemoveLogsAttribute(_logging, key);
            }
        }

        public void SetUserInfo(string id, string name, string email, Dictionary<string, object> extraInfo)
        {
            using var nativeExtraInfo = new DatadogNativeAttribute(extraInfo);
            lock (_lifecycleLock)
            {
                if (_core == IntPtr.Zero)
                {
                    return;
                }

                DatadogNative.SetUserInfo(_core, id, name, email, ref nativeExtraInfo.Value);
            }
        }

        public void ClearUserInfo()
        {
            lock (_lifecycleLock)
            {
                DatadogNative.ClearUserInfo(_core);
            }
        }

        public void AddUserExtraInfo(Dictionary<string, object> extraInfo)
        {
            if (extraInfo == null)
            {
                return;
            }

            using var nativeExtraInfo = new DatadogNativeAttribute(extraInfo);
            lock (_lifecycleLock)
            {
                if (_core == IntPtr.Zero)
                {
                    return;
                }

                DatadogNative.AddUserExtraInfo(_core, ref nativeExtraInfo.Value);
            }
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
            // TODO(RUM-20809): Wire clear-all-data after the native C++ API is released.
        }
    }
}
