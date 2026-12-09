// Unless explicitly stated otherwise all files in this repository are licensed under the Apache License Version 2.0.
// This product includes software developed at Datadog (https://www.datadoghq.com/).
// Copyright 2026-Present Datadog, Inc.

using System;
using System.Runtime.InteropServices;

namespace Datadog.Unity.Desktop
{
    internal static partial class DatadogNative
    {
        [DllImport("ddsdkcpp", EntryPoint = "dd_rum_config_create", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern IntPtr CreateRumConfiguration([MarshalAs(UnmanagedType.LPUTF8Str)] string applicationId);

        [DllImport("ddsdkcpp", EntryPoint = "dd_rum_config_destroy", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern void DestroyRumConfiguration(IntPtr configuration);

        [DllImport("ddsdkcpp", EntryPoint = "dd_rum_config_set_session_sample_rate", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern void SetRumSessionSampleRate(IntPtr configuration, float sampleRate);

        [DllImport("ddsdkcpp", EntryPoint = "dd_rum_config_set_context_receiver", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern void SetRumContextReceiver(IntPtr configuration, RumContextReceiver receiver);

        [DllImport("ddsdkcpp", EntryPoint = "dd_rum_config_set_context_receiver_userdata", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern void SetRumContextReceiverUserdata(IntPtr configuration, IntPtr userdata);

        [DllImport("ddsdkcpp", EntryPoint = "dd_rum_init", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern IntPtr InitRum(IntPtr core, IntPtr configuration);

        [DllImport("ddsdkcpp", EntryPoint = "dd_rum_destroy", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern void DestroyRum(IntPtr rum);

        [DllImport("ddsdkcpp", EntryPoint = "dd_rum_add_attribute", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern void AddRumAttribute(IntPtr rum, [MarshalAs(UnmanagedType.LPUTF8Str)] string key, ref Attribute value);

        [DllImport("ddsdkcpp", EntryPoint = "dd_rum_remove_attribute", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern void RemoveRumAttribute(IntPtr rum, [MarshalAs(UnmanagedType.LPUTF8Str)] string key);

        [DllImport("ddsdkcpp", EntryPoint = "dd_rum_add_feature_flag_evaluation", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern void AddRumFeatureFlagEvaluation(IntPtr rum, [MarshalAs(UnmanagedType.LPUTF8Str)] string key, ref Attribute value);

        [DllImport("ddsdkcpp", EntryPoint = "dd_rum_stop_session", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern void StopRumSession(IntPtr rum);

        [DllImport("ddsdkcpp", EntryPoint = "dd_rum_start_view", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern void StartRumView(IntPtr rum, [MarshalAs(UnmanagedType.LPUTF8Str)] string key,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string name, ref Attribute attributes);

        [DllImport("ddsdkcpp", EntryPoint = "dd_rum_stop_view", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern void StopRumView(IntPtr rum, [MarshalAs(UnmanagedType.LPUTF8Str)] string key, ref Attribute attributes);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        internal delegate void RumContextReceiver(IntPtr message, IntPtr userdata);
    }
}
