// Unless explicitly stated otherwise all files in this repository are licensed under the Apache License Version 2.0.
// This product includes software developed at Datadog (https://www.datadoghq.com/).
// Copyright 2026-Present Datadog, Inc.

using System.Collections.Generic;
using Datadog.Unity.Rum;

namespace Datadog.Unity.Desktop
{
    internal sealed partial class DatadogDesktopRum
    {
        public void AddError(ErrorInfo error, RumErrorSource source, Dictionary<string, object> attributes = null)
        {
            using var nativeAttributes = CreateEventAttributes(attributes);
            lock (_lock)
            {
                DatadogNative.AddRumError(_rum, ToNativeErrorSource(source), error?.Message,
                    error?.Type, error?.StackTrace, ref nativeAttributes.Value);
            }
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
    }
}
