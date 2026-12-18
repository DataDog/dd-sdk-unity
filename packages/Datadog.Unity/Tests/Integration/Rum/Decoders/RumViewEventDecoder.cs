// Unless explicitly stated otherwise all files in this repository are licensed under the Apache License Version 2.0.
// This product includes software developed at Datadog (https://www.datadoghq.com/).
// Copyright 2023-Present Datadog, Inc.

using Newtonsoft.Json.Linq;

namespace Datadog.Unity.Tests.Integration.Rum.Decoders
{
    public class RumViewEventDecoder : RumEventDecoder
    {
        public RumViewDecoder View { get; }

        internal RumViewEventDecoder(JObject rawJson)
            : base(rawJson)
        {
            View = new (rawJson.GetValue("view") as JObject);
        }
    }

    public class RumViewDecoder
    {
        private readonly JObject _viewData;

        public string Id { get => _viewData.Value<string>("id"); }

        public string Name { get => _viewData.Value<string>("name"); }

        public bool IsActive { get => _viewData.Value<bool>("is_active"); }

        public int ResourceCount { get => RumEventDecoder.GetAttribute<int>(_viewData, "resource.count"); }

        internal RumViewDecoder(JObject viewData)
        {
            _viewData = viewData;
        }
    }

    public class RumViewInfoDecoder
    {
        private readonly JObject _viewData;

        public string Id { get => _viewData["id"].Value<string>(); }

        public string Name { get => _viewData["name"].Value<string>(); }

        internal RumViewInfoDecoder(JObject viewData)
        {
            _viewData = viewData;
        }
    }
}
