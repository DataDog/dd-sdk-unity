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
        private readonly object _lock;
        private IntPtr _rum;

        internal DatadogDesktopRum(IntPtr rum, object lifecycleLock)
        {
            _rum = rum;
            _lock = lifecycleLock;
        }

        ~DatadogDesktopRum()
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
            using var nativeAttributes = CreateEventAttributes(attributes);
            lock (_lock)
            {
                DatadogNative.AddRumAction(_rum, ToNativeActionType(type), name, ref nativeAttributes.Value);
            }
        }

        public void StartAction(RumUserActionType type, string name, Dictionary<string, object> attributes = null)
        {
            using var nativeAttributes = CreateEventAttributes(attributes);
            lock (_lock)
            {
                DatadogNative.StartRumAction(_rum, ToNativeActionType(type), name, ref nativeAttributes.Value);
            }
        }

        public void StopAction(RumUserActionType type, string name, Dictionary<string, object> attributes = null)
        {
            using var nativeAttributes = CreateEventAttributes(attributes);
            lock (_lock)
            {
                DatadogNative.StopRumAction(_rum, ToNativeActionType(type), name, ref nativeAttributes.Value);
            }
        }

        public void AddError(ErrorInfo error, RumErrorSource source, Dictionary<string, object> attributes = null)
        {
            using var nativeAttributes = CreateEventAttributes(attributes);
            lock (_lock)
            {
                DatadogNative.AddRumError(_rum, ToNativeErrorSource(source), error?.Message,
                    error?.Type, error?.StackTrace, ref nativeAttributes.Value);
            }
        }

        public void StartResource(string key, RumHttpMethod httpMethod, string url,
            Dictionary<string, object> attributes = null)
        {
            using var nativeAttributes = CreateEventAttributes(attributes);
            lock (_lock)
            {
                DatadogNative.StartResource(_rum, key, ToNativeHttpMethod(httpMethod), url, ref nativeAttributes.Value);
            }
        }

        public void StopResource(string key, RumResourceType kind, int? statusCode = null, long? size = null,
            Dictionary<string, object> attributes = null)
        {
            using var nativeAttributes = CreateEventAttributes(attributes);
            lock (_lock)
            {
                DatadogNative.StopResource(_rum, key, statusCode: statusCode ?? 0, size: size ?? -1,
                    type: ToNativeResourceType(kind), attributes: ref nativeAttributes.Value);
            }
        }

        public void StopResourceWithError(string key, string errorType, string errorMessage,
            Dictionary<string, object> attributes = null)
        {
            StopResourceWithError(key, new ErrorInfo(errorType, errorMessage), attributes);
        }

        public void StopResourceWithError(string key, ErrorInfo error, Dictionary<string, object> attributes = null)
        {
            using var nativeAttributes = CreateEventAttributes(attributes);
            lock (_lock)
            {
                DatadogNative.StopResourceWithError(_rum, key, error?.Message, error?.Type, error?.StackTrace,
                    isNetworkError: false, statusCode: 0, attributes: ref nativeAttributes.Value);
            }
        }

        private static DatadogNative.RumActionType ToNativeActionType(RumUserActionType type)
        {
            return type switch
            {
                RumUserActionType.Tap => DatadogNative.RumActionType.Tap,
                RumUserActionType.Click => DatadogNative.RumActionType.Click,
                RumUserActionType.Scroll => DatadogNative.RumActionType.Scroll,
                RumUserActionType.Swipe => DatadogNative.RumActionType.Swipe,
                _ => DatadogNative.RumActionType.Custom,
            };
        }

        private static DatadogNative.RumErrorSource ToNativeErrorSource(RumErrorSource source)
        {
            return source switch
            {
                RumErrorSource.Source => DatadogNative.RumErrorSource.Source,
                RumErrorSource.Network => DatadogNative.RumErrorSource.Network,
                RumErrorSource.WebView => DatadogNative.RumErrorSource.WebView,
                RumErrorSource.Console => DatadogNative.RumErrorSource.Console,
                RumErrorSource.Custom => DatadogNative.RumErrorSource.Custom,
                _ => DatadogNative.RumErrorSource.Custom,
            };
        }

        private static DatadogNative.ResourceMethod ToNativeHttpMethod(RumHttpMethod method)
        {
            return method switch
            {
                RumHttpMethod.Get => DatadogNative.ResourceMethod.Get,
                RumHttpMethod.Head => DatadogNative.ResourceMethod.Head,
                RumHttpMethod.Post => DatadogNative.ResourceMethod.Post,
                RumHttpMethod.Put => DatadogNative.ResourceMethod.Put,
                RumHttpMethod.Delete => DatadogNative.ResourceMethod.Delete,
                RumHttpMethod.Connect => DatadogNative.ResourceMethod.Connect,
                RumHttpMethod.Options => DatadogNative.ResourceMethod.Options,
                RumHttpMethod.Trace => DatadogNative.ResourceMethod.Trace,
                RumHttpMethod.Patch => DatadogNative.ResourceMethod.Patch,
                _ => DatadogNative.ResourceMethod.Get,
            };
        }

        private static DatadogNative.ResourceType ToNativeResourceType(RumResourceType kind)
        {
            return kind switch
            {
                RumResourceType.Document => DatadogNative.ResourceType.Document,
                RumResourceType.Image => DatadogNative.ResourceType.Image,
                RumResourceType.Xhr => DatadogNative.ResourceType.Xhr,
                RumResourceType.Beacon => DatadogNative.ResourceType.Beacon,
                RumResourceType.Css => DatadogNative.ResourceType.Css,
                RumResourceType.Fetch => DatadogNative.ResourceType.Fetch,
                RumResourceType.Font => DatadogNative.ResourceType.Font,
                RumResourceType.Js => DatadogNative.ResourceType.Js,
                RumResourceType.Media => DatadogNative.ResourceType.Media,
                RumResourceType.Other => DatadogNative.ResourceType.Other,
                RumResourceType.Native => DatadogNative.ResourceType.Native,
                _ => DatadogNative.ResourceType.Unknown,
            };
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
            }

            GC.SuppressFinalize(this);
        }
    }
}
