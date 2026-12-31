// Unless explicitly stated otherwise all files in this repository are licensed under the Apache License Version 2.0.
// This product includes software developed at Datadog (https://www.datadoghq.com/).
// Copyright 2023-Present Datadog, Inc.

using Newtonsoft.Json.Linq;

namespace Datadog.Unity.Tests.Integration.Rum.Decoders
{
    public class RumTelemetryEventDecoder : RumEventDecoder
    {
        public string TelemetryType => GetAttribute<string>(rumEvent, "telemetry.type");

#if UNITY_WEBGL
        public string ConfigurationSource => GetAttribute<string>(rumEvent, "telemetry.configuration.source");

        public string ConfigurationSdkVersion => GetAttribute<string>(rumEvent, "telemetry.configuration.sdk_version");
#else
        public string ConfigurationSource => GetAttribute<string>(rumEvent, "source");

        public string ConfigurationSdkVersion => GetAttribute<string>(rumEvent, "version");
#endif

        public float TelemetrySampleRate => GetAttribute<float>(rumEvent, "telemetry.configuration.telemetry_sample_rate");

        public string TrackResourceHeaders => GetAttribute<string>(rumEvent, "telemetry.configuration.track_resource_headers");

        public string Message => GetAttribute<string>(rumEvent, "telemetry.message");

        public string Reason => GetAttribute<string>(rumEvent, "telemetry.reason");

        public string ErrorStack => GetAttribute<string>(rumEvent, "telemetry.error.stack");

        public string ErrorKind => GetAttribute<string>(rumEvent, "telemetry.error.kind");

        internal RumTelemetryEventDecoder(JObject rawJson)
            : base(rawJson)
        {
        }
    }
}
