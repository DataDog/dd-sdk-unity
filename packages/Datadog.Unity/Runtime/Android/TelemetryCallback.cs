// Unless explicitly stated otherwise all files in this repository are licensed under the Apache License Version 2.0.
// This product includes software developed at Datadog (https://www.datadoghq.com/).
// Copyright 2024-Present Datadog, Inc.
using System;
using Datadog.Unity.Rum;
using UnityEngine;
using UnityEngine.Scripting;

namespace Datadog.Unity.Android
{
    internal class TelemetryCallback : AndroidJavaProxy
    {
        //private AndroidJavaObject _javaObject;

        private readonly string _trackResourceHeaders;

        public TelemetryCallback(TrackResourceHeadersMode trackResourceHeaders) : base("com.datadog.android.event.EventMapper")
        {
            _trackResourceHeaders = ResourceHeaderFilter.ToTelemetryValue(trackResourceHeaders);
        }

        public AndroidJavaObject map(AndroidJavaObject rumEvent)
        {
            var configuration = rumEvent.Call<AndroidJavaObject>("getTelemetry")?.Call<AndroidJavaObject>("getConfiguration");
            configuration?.Call("setUnityVersion", Application.unityVersion);

            if (configuration != null && _trackResourceHeaders != null)
            {
                using var trackResourceHeadersClass = new AndroidJavaClass(
                    "com.datadog.android.telemetry.model.TelemetryConfigurationEvent$TrackResourceHeaders");
                using var trackResourceHeaders = trackResourceHeadersClass.CallStatic<AndroidJavaObject>("fromJson", _trackResourceHeaders);
                configuration.Call("setTrackResourceHeaders", trackResourceHeaders);
            }

            return rumEvent;
        }
    }
}
