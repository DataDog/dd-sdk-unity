// Unless explicitly stated otherwise all files in this repository are licensed under the Apache License Version 2.0.
// This product includes software developed at Datadog (https://www.datadoghq.com/).
// Copyright 2023-Present Datadog, Inc.

using System.Collections.Generic;
using Newtonsoft.Json.Linq;

namespace Datadog.Unity.Tests.Integration.Rum.Decoders
{
    public class RumErrorEventDecoder : RumEventDecoder
    {
        public RumViewInfoDecoder ViewInfo { get; private set; }

        public string ErrorType => GetAttribute<string>(rumEvent, "error.type");

        public string Message => GetAttribute<string>(rumEvent, "error.message");

        public string Stack => GetAttribute<string>(rumEvent, "error.stack");

        public string Source => GetAttribute<string>(rumEvent, "error.source");

        public string SourceType => GetAttribute<string>(rumEvent, "error.source_type");

        public string ResourceUrl => GetAttribute<string>(rumEvent, "error.resource.url");

        public string ResourceMethod => GetAttribute<string>(rumEvent, "error.resource.method");

        internal RumErrorEventDecoder(JObject rawJson)
            : base(rawJson)
        {
            ViewInfo = new RumViewInfoDecoder(rawJson["view"] as JObject);
        }
    }
}
