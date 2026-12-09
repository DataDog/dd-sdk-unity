// Unless explicitly stated otherwise all files in this repository are licensed under the Apache License Version 2.0.
// This product includes software developed at Datadog (https://www.datadoghq.com/).
// Copyright 2026-Present Datadog, Inc.

using System;
using System.Collections.Generic;
using Datadog.Unity.Rum;

namespace Datadog.Unity.Desktop
{
    internal sealed class DatadogDesktopRum : IDdRumInternal, IDisposable
    {
        private readonly object _lock = new();
        private IntPtr _rum;

        internal DatadogDesktopRumContextProvider ContextProvider { get; }

        internal DatadogDesktopRum(IntPtr core, DatadogConfigurationOptions options)
        {
            ContextProvider = new DatadogDesktopRumContextProvider();
            var configuration = IntPtr.Zero;
            try
            {
                configuration = DatadogNative.CreateRumConfiguration(options.RumApplicationId);
                if (configuration == IntPtr.Zero)
                {
                    throw new InvalidOperationException("Failed to create the native Datadog RUM configuration.");
                }

                DatadogNative.SetRumSessionSampleRate(configuration, options.SessionSampleRate);
                ContextProvider.Configure(configuration);
                _rum = DatadogNative.InitRum(core, configuration);
                if (_rum == IntPtr.Zero)
                {
                    throw new InvalidOperationException("Failed to register the native Datadog RUM feature.");
                }
            }
            catch
            {
                ContextProvider.Dispose();
                throw;
            }
            finally
            {
                if (configuration != IntPtr.Zero)
                {
                    DatadogNative.DestroyRumConfiguration(configuration);
                }
            }
        }

        public void StartView(string key, string name = null, Dictionary<string, object> attributes = null)
        {
            using var nativeAttributes = CreateEventAttributes(attributes);
            lock (_lock)
            {
                DatadogNative.StartRumView(_rum, key, name ?? key, ref nativeAttributes.Value);
            }
        }

        public void StopView(string key, Dictionary<string, object> attributes = null)
        {
            using var nativeAttributes = CreateEventAttributes(attributes);
            lock (_lock)
            {
                DatadogNative.StopRumView(_rum, key, ref nativeAttributes.Value);
            }
        }

        public void AddAttribute(string key, object value)
        {
            using var nativeValue = new DatadogNativeAttribute(value);
            lock (_lock)
            {
                DatadogNative.AddRumAttribute(_rum, key, ref nativeValue.Value);
            }
        }

        public void RemoveAttribute(string key)
        {
            lock (_lock)
            {
                DatadogNative.RemoveRumAttribute(_rum, key);
            }
        }

        public void AddFeatureFlagEvaluation(string key, object value)
        {
            using var nativeValue = new DatadogNativeAttribute(value);
            lock (_lock)
            {
                DatadogNative.AddRumFeatureFlagEvaluation(_rum, key, ref nativeValue.Value);
            }
        }

        public void StopSession()
        {
            lock (_lock)
            {
                DatadogNative.StopRumSession(_rum);
            }
        }

        public void AddAction(RumUserActionType type, string name, Dictionary<string, object> attributes = null)
        {
        }

        public void StartAction(RumUserActionType type, string name, Dictionary<string, object> attributes = null)
        {
        }

        public void StopAction(RumUserActionType type, string name, Dictionary<string, object> attributes = null)
        {
        }

        public void AddError(ErrorInfo error, RumErrorSource source, Dictionary<string, object> attributes = null)
        {
        }

        public void StartResource(string key, RumHttpMethod httpMethod, string url,
            Dictionary<string, object> attributes = null)
        {
        }

        public void StopResource(string key, RumResourceType kind, int? statusCode = null, long? size = null,
            Dictionary<string, object> attributes = null)
        {
        }

        public void StopResourceWithError(string key, string errorType, string errorMessage, Dictionary<string, object> attributes = null)
        {
        }

        public void StopResourceWithError(string key, ErrorInfo error, Dictionary<string, object> attributes = null)
        {
        }

        private static DatadogNativeAttribute CreateEventAttributes(Dictionary<string, object> attributes)
        {
            if (attributes == null || !attributes.ContainsKey(DdRumProcessor.DdRumTimestampAttribute))
            {
                return new DatadogNativeAttribute(attributes);
            }

            // The passthrough worker calls native synchronously; C++ records its own event time.
            var eventAttributes = new Dictionary<string, object>(attributes);
            eventAttributes.Remove(DdRumProcessor.DdRumTimestampAttribute);
            return new DatadogNativeAttribute(eventAttributes);
        }

        public void UpdateExternalRefreshRate(double frameTimeSeconds)
        {
            // C++ 0.11 has no API for external frame-time samples.
        }

        public void Dispose()
        {
            lock (_lock)
            {
                DatadogNative.DestroyRum(_rum);
                _rum = IntPtr.Zero;
                ContextProvider.Dispose();
            }
        }
    }
}
