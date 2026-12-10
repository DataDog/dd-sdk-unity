// Unless explicitly stated otherwise all files in this repository are licensed under the Apache License Version 2.0.
// This product includes software developed at Datadog (https://www.datadoghq.com/).
// Copyright 2026-Present Datadog, Inc.

using System;
using System.Collections.Generic;
using Datadog.Unity.Rum;

namespace Datadog.Unity.Desktop
{
    internal sealed partial class DatadogDesktopRum
    {
        public void StartResource(string key, RumHttpMethod httpMethod, string url,
            Dictionary<string, object> attributes = null)
        {
            using var nativeAttributes = CreateEventAttributes(attributes);
            lock (_lock)
            {
                if (_rum != IntPtr.Zero)
                {
                    DatadogNative.StartResource(_rum, key, ToNativeHttpMethod(httpMethod), url, ref nativeAttributes.Value);
                }
            }
        }

        public void StopResource(string key, RumResourceType kind, int? statusCode = null, long? size = null,
            Dictionary<string, object> attributes = null)
        {
            using var nativeAttributes = CreateEventAttributes(attributes);
            lock (_lock)
            {
                if (_rum != IntPtr.Zero)
                {
                    DatadogNative.StopResource(_rum, key, statusCode ?? 0, size ?? -1,
                        ToNativeResourceType(kind), ref nativeAttributes.Value);
                }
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
                if (_rum != IntPtr.Zero)
                {
                    DatadogNative.StopResourceWithError(_rum, key, error?.Message, error?.Type, error?.StackTrace,
                        true, 0, ref nativeAttributes.Value);
                }
            }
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
                RumHttpMethod.Patch => DatadogNative.ResourceMethod.Patch,
                _ => throw new ArgumentOutOfRangeException(nameof(method), method, "Unsupported HTTP method."),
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
    }
}
