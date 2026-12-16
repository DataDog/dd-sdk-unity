// Unless explicitly stated otherwise all files in this repository are licensed under the Apache License Version 2.0.
// This product includes software developed at Datadog (https://www.datadoghq.com/).
// Copyright 2026-Present Datadog, Inc.

using System;
using System.Runtime.InteropServices;

namespace Datadog.Unity.Desktop
{
    internal static partial class DatadogNative
    {
        [DllImport("ddsdkcpp", EntryPoint = "dd_rum_start_resource", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern void StartResource(IntPtr rum,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string key,
            ResourceMethod method,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string url,
            ref Attribute attributes);

        [DllImport("ddsdkcpp", EntryPoint = "dd_rum_stop_resource", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern void StopResource(IntPtr rum,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string key,
            int statusCode,
            long size,
            ResourceType type,
            ref Attribute attributes);

        [DllImport("ddsdkcpp", EntryPoint = "dd_rum_stop_resource_with_error", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern void StopResourceWithError(IntPtr rum,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string key,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string message,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string type,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string stack,
            [MarshalAs(UnmanagedType.I1)] bool isNetworkError,
            int statusCode,
            ref Attribute attributes);

        internal enum ResourceMethod
        {
            Get = 0,
            Head = 1,
            Post = 2,
            Put = 3,
            Delete = 4,
            Connect = 5,
            Options = 6,
            Trace = 7,
            Patch = 8,
        }

        internal enum ResourceType
        {
            Unknown = 0,
            Beacon = 1,
            Fetch = 2,
            Xhr = 3,
            Document = 4,
            Native = 5,
            Image = 6,
            Js = 7,
            Font = 8,
            Css = 9,
            Media = 10,
            Other = 11,
        }
    }
}
