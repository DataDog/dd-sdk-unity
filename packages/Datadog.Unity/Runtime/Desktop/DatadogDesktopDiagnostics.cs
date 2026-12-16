// Unless explicitly stated otherwise all files in this repository are licensed under the Apache License Version 2.0.
// This product includes software developed at Datadog (https://www.datadoghq.com/).
// Copyright 2023-Present Datadog, Inc.

using System;
using System.Runtime.InteropServices;
using AOT;
using Datadog.Unity.Logs;

namespace Datadog.Unity.Desktop
{
    internal static class DatadogDesktopDiagnostics
    {
        // Native SDK threads can invoke this delegate until core destruction completes.
        internal static readonly DatadogNative.DiagnosticHandler Handler = OnDiagnosticMessage;

        [MonoPInvokeCallback(typeof(DatadogNative.DiagnosticHandler))]
        private static void OnDiagnosticMessage(IntPtr message, IntPtr userdata)
        {
            try
            {
                if (message == IntPtr.Zero)
                {
                    return;
                }

                var diagnostic = Marshal.PtrToStructure<DatadogNative.DiagnosticMessage>(message);

                // Native text is UTF-8 and is only valid for the duration of this callback.
                var text = Marshal.PtrToStringUTF8(diagnostic.Text);
                var level = diagnostic.Level switch
                {
                    DatadogNative.DiagnosticLevel.Debug => DdLogLevel.Debug,
                    DatadogNative.DiagnosticLevel.Status => DdLogLevel.Info,
                    DatadogNative.DiagnosticLevel.Warning => DdLogLevel.Warn,
                    _ => DdLogLevel.Error,
                };
                DatadogSdk.Instance.InternalLogger.Log(level, text);
            }
            catch (Exception)
            {
                // Exceptions must never cross the unmanaged callback boundary.
            }
        }
    }
}
