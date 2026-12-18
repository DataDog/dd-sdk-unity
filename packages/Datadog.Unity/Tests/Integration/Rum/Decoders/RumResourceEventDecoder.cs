// Unless explicitly stated otherwise all files in this repository are licensed under the Apache License Version 2.0.
// This product includes software developed at Datadog (https://www.datadoghq.com/).
// Copyright 2023-Present Datadog, Inc.

using Newtonsoft.Json.Linq;

namespace Datadog.Unity.Tests.Integration.Rum.Decoders
{
    public class RumResourceEventDecoder : RumEventDecoder
    {

        public RumViewInfoDecoder ViewInfo { get; private set; }

        public string Url => GetAttribute<string>(rumEvent, "resource.url");

        public int? StatusCode => GetAttribute<JToken>(rumEvent, "resource.status_code")?.Value<int>();

        public string ResourceType => GetAttribute<string>(rumEvent, "resource.type");

        public long Duration => GetAttribute<long>(rumEvent, "resource.duration");

        public string Method => GetAttribute<string>(rumEvent, "resource.method");

        public long? Size => GetAttribute<JToken>(rumEvent, "resource.size")?.Value<long>();

        public string TraceId => GetAttribute<string>(rumEvent, "_dd.trace_id");

        public string SpanId => GetAttribute<string>(rumEvent, "_dd.span_id");

        public float? RulePsr => GetAttribute<float?>(rumEvent, "_dd.rule_psr");

        public JObject RequestHeaders => GetAttribute<JObject>(rumEvent, "resource.request.headers");

        public JObject ResponseHeaders => GetAttribute<JObject>(rumEvent, "resource.response.headers");

        internal RumResourceEventDecoder(JObject rawJson)
            : base(rawJson)
        {
            ViewInfo = new RumViewInfoDecoder(rawJson["view"] as JObject);
        }
    }
}
