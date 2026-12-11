// Unless explicitly stated otherwise all files in this repository are licensed under the Apache License Version 2.0.
// This product includes software developed at Datadog (https://www.datadoghq.com/).
// Copyright 2026-Present Datadog, Inc.

using System;
using System.Runtime.InteropServices;

namespace Datadog.Unity.Desktop
{
    internal static partial class DatadogNative
    {
        [DllImport("ddsdkcpp", EntryPoint = "dd_rum_add_action", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern void AddRumAction(IntPtr rum, RumActionType type,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string name, ref Attribute attributes);

        [DllImport("ddsdkcpp", EntryPoint = "dd_rum_start_action", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern void StartRumAction(IntPtr rum, RumActionType type,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string name, ref Attribute attributes);

        [DllImport("ddsdkcpp", EntryPoint = "dd_rum_stop_action", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern void StopRumAction(IntPtr rum, RumActionType type,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string name, ref Attribute attributes);

        internal enum RumActionType
        {
            Tap = 0,
            Click = 1,
            Scroll = 2,
            Swipe = 3,
            Custom = 4,
        }
    }
}
