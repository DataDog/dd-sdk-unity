// Unless explicitly stated otherwise all files in this repository are licensed under the Apache License Version 2.0.
// This product includes software developed at Datadog (https://www.datadoghq.com/).
// Copyright 2026-Present Datadog, Inc.

using System;
using System.Runtime.InteropServices;

namespace Datadog.Unity.Desktop
{
    internal static partial class DatadogNative
    {
        [DllImport("ddsdkcpp", EntryPoint = "dd_rum_add_error", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern void AddRumError(IntPtr rum, RumErrorSource source,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string message,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string type,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string stack, ref Attribute attributes);

        internal enum RumErrorSource
        {
            Network = 0,
            Source = 1,
            Console = 2,
            Logger = 3,
            Agent = 4,
            WebView = 5,
            Custom = 6,
            Report = 7,
        }
    }
}
