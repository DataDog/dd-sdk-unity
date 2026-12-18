// Unless explicitly stated otherwise all files in this repository are licensed under the Apache License Version 2.0.
// This product includes software developed at Datadog (https://www.datadoghq.com/).
// Copyright 2023-Present Datadog, Inc.

using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Datadog.Unity.Tests.Integration.Rum.Decoders
{
    public class RumSessionDecoder
    {
        public readonly List<RumViewVisit> Visits;

        internal RumSessionDecoder(List<RumEventDecoder> events)
        {
            var orderedEvents = events.OrderBy(e => e.Date).ToList();
            var viewVisitsById = orderedEvents.OfType<RumViewEventDecoder>()
                .GroupBy(view => view.View.Id)
                .ToDictionary(group => group.Key, group => new RumViewVisit(group.ToList()));

            // Add other events to their view visits
            foreach (var rumEvent in orderedEvents.Where(e => e is not RumViewEventDecoder))
            {
                string viewId = rumEvent switch
                {
                    RumActionEventDecoder actionEvent => actionEvent.ViewInfo.Id,
                    RumErrorEventDecoder errorEvent => errorEvent.ViewInfo.Id,
                    RumResourceEventDecoder resourceEvent => resourceEvent.ViewInfo.Id,
                    _ => null
                };

                if (viewId != null && viewVisitsById.TryGetValue(viewId, out var visit))
                {
                    switch (rumEvent)
                    {
                        case RumActionEventDecoder actionEvent:
                            visit.ActionEvents.Add(actionEvent);
                            break;
                        case RumErrorEventDecoder errorEvent:
                            visit.ErrorEvents.Add(errorEvent);
                            break;
                        case RumResourceEventDecoder resourceEvent:
                            visit.ResourceEvents.Add(resourceEvent);
                            break;
                    }
                }
                else
                {
                    Debug.Log($"Could not find view for event {rumEvent} with viewId {viewId}! Skipping!");
                }
            }

            Visits = viewVisitsById.Values.Where(visit => visit.Name != "ApplicationLaunch").ToList();
        }
    }
}
