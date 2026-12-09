// Unless explicitly stated otherwise all files in this repository are licensed under the Apache License Version 2.0.
// This product includes software developed at Datadog (https://www.datadoghq.com/).
// Copyright 2026-Present Datadog, Inc.

using System.Collections.Generic;
using Datadog.Unity.Rum;

namespace Datadog.Unity.Desktop
{
    internal sealed partial class DatadogDesktopRum
    {
        public new void AddAction(RumUserActionType type, string name, Dictionary<string, object> attributes = null)
        {
            using var nativeAttributes = CreateEventAttributes(attributes);
            lock (_lock)
            {
                DatadogNative.AddRumAction(_rum, ToNativeActionType(type), name, ref nativeAttributes.Value);
            }
        }

        public new void StartAction(RumUserActionType type, string name, Dictionary<string, object> attributes = null)
        {
            using var nativeAttributes = CreateEventAttributes(attributes);
            lock (_lock)
            {
                DatadogNative.StartRumAction(_rum, ToNativeActionType(type), name, ref nativeAttributes.Value);
            }
        }

        public new void StopAction(RumUserActionType type, string name, Dictionary<string, object> attributes = null)
        {
            using var nativeAttributes = CreateEventAttributes(attributes);
            lock (_lock)
            {
                DatadogNative.StopRumAction(_rum, ToNativeActionType(type), name, ref nativeAttributes.Value);
            }
        }

        private static DatadogNative.RumActionType ToNativeActionType(RumUserActionType type)
        {
            return type switch
            {
                RumUserActionType.Tap => DatadogNative.RumActionType.Tap,
                RumUserActionType.Scroll => DatadogNative.RumActionType.Scroll,
                RumUserActionType.Swipe => DatadogNative.RumActionType.Swipe,
                _ => DatadogNative.RumActionType.Custom,
            };
        }
    }
}
