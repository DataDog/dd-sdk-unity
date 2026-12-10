// Unless explicitly stated otherwise all files in this repository are licensed under the Apache License Version 2.0.
// This product includes software developed at Datadog (https://www.datadoghq.com/).
// Copyright 2026-Present Datadog, Inc.

using System;
using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Threading;
using AOT;
using Datadog.Unity.Rum;

namespace Datadog.Unity.Desktop
{
    internal sealed class DatadogDesktopRumContextProvider : IRumContextProvider
    {
        private static readonly ConcurrentDictionary<IntPtr, RumContextStore> Stores = new();
        private static readonly DatadogNative.RumContextReceiver Receiver = OnContextChanged;
        private static long _nextToken;

        private readonly RumContextStore _store = new();
        private readonly IntPtr _token;

        internal DatadogDesktopRumContextProvider()
        {
            // Tokens are never reused, so a late callback cannot reach a replacement SDK instance.
            _token = new IntPtr(Interlocked.Increment(ref _nextToken));
            Stores.TryAdd(_token, _store);
        }

        public RumSessionContext Current => _store.Current;

        internal void Configure(IntPtr configuration)
        {
            DatadogNative.SetRumContextReceiverUserdata(configuration, _token);
            DatadogNative.SetRumContextReceiver(configuration, Receiver);
        }

        public void Dispose()
        {
            Stores.TryRemove(_token, out _);
            _store.Dispose();
        }

        [MonoPInvokeCallback(typeof(DatadogNative.RumContextReceiver))]
        private static void OnContextChanged(IntPtr message, IntPtr userdata)
        {
            try
            {
                if (message == IntPtr.Zero || !Stores.TryGetValue(userdata, out var store))
                {
                    return;
                }

                // dd_rum_context_message_t starts with a UUID stored as 16 network-order bytes.
                var bytes = new byte[16];
                Marshal.Copy(message, bytes, 0, bytes.Length);
                var hex = BitConverter.ToString(bytes).Replace("-", string.Empty);
                store.Publish(hex);
            }
            catch (Exception)
            {
                // Exceptions must never cross the unmanaged callback boundary.
            }
        }
    }
}
