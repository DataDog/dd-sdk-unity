// Unless explicitly stated otherwise all files in this repository are licensed under the Apache License Version 2.0.
// This product includes software developed at Datadog (https://www.datadoghq.com/).
// Copyright 2023-Present Datadog, Inc.

using System.Collections.Generic;
using System.Linq;

namespace Datadog.Unity.Tests.Integration.Rum.Decoders
{
    public class RumViewVisit
    {
        private readonly List<RumViewEventDecoder> _viewEvents;

        public string Id { get; }

        public string Name { get; }

        public List<RumActionEventDecoder> ActionEvents = new ();
        public List<RumErrorEventDecoder> ErrorEvents = new ();
        public List<RumResourceEventDecoder> ResourceEvents = new ();

        public RumViewEventDecoder FirstView => _viewEvents[0];

        public RumViewEventDecoder LatestView => _viewEvents
            .OrderBy(view => RumEventDecoder.GetAttribute<long>(view.rumEvent, "_dd.document_version"))
            .Last();

        internal RumViewVisit(List<RumViewEventDecoder> viewEvents)
        {
            _viewEvents = viewEvents;
            Id = FirstView.View.Id;
            Name = FirstView.View.Name;
        }
    }
}
