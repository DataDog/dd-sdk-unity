// Unless explicitly stated otherwise all files in this repository are licensed under the Apache License Version 2.0.
// This product includes software developed at Datadog (https://www.datadoghq.com/).
// Copyright 2023-Present Datadog, Inc.

using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace Datadog.Unity.Tests.Integration.Rum.Decoders
{
    public class RumEventDecoder
    {
        internal readonly JObject rumEvent;

        public string EventType
        {
            get => rumEvent.Value<string>("type");
        }

        public string Session
        {
            get => GetAttribute<string>(rumEvent, "session.id");
        }

        public long Date
        {
            get => GetAttribute<long>(rumEvent, "date");
        }

        public Dictionary<string, string> ddtags
        {
            get
            {
                var tagMap = new Dictionary<string, string>();
                var rawTags = rumEvent["ddtags"]?.Value<string>();
                if (rawTags == null)
                {
                    return tagMap;
                }

                foreach (var tag in rawTags.Split(","))
                {
                    var colon = tag.IndexOf(":");
                    if (colon == -1)
                    {
                        tagMap[tag] = string.Empty;
                    }
                    else
                    {
                        tagMap[tag.Substring(0, colon)] = tag.Substring(colon + 1);
                    }
                }

                return tagMap;
            }
        }

        public JObject Attributes => rumEvent["context"] as JObject;

        public JObject FeatureFlags => rumEvent["feature_flags"] as JObject;

        // Reads a literal dotted key or nested property from the event root, then from context.
        public T GetAttribute<T>(string key)
        {
            return GetAttribute<T>(rumEvent, key, Attributes);
        }

        public string UserName => GetAttribute<string>(rumEvent, "usr.name");

        public string UserId => GetAttribute<string>(rumEvent, "usr.id");

        public string UserEmail => GetAttribute<string>(rumEvent, "usr.email");

        public JObject UserAttributes => rumEvent["usr"] as JObject;

        protected RumEventDecoder(JObject rawJson)
        {
            rumEvent = rawJson;
        }

        internal static RumEventDecoder FromJson(JObject eventJson)
        {
            var type = eventJson.Value<string>("type");
            switch (type)
            {
                case "view": return new RumViewEventDecoder(eventJson);
                case "action": return new RumActionEventDecoder(eventJson);
                case "error": return new RumErrorEventDecoder(eventJson);
                case "resource": return new RumResourceEventDecoder(eventJson);
                case "telemetry": return new RumTelemetryEventDecoder(eventJson);
                case "long_task": return new RumEventDecoder(eventJson);
                default:
                    Debug.Log($"Unknown RUM event type: {type}");
                    break;
            }

            return null;
        }

        // Reads a literal dotted key or nested property from the supplied JSON.
        internal static T GetAttribute<T>(JObject source, string key, JObject fallback = null)
        {
            var value = FindAttribute(source, key) ?? FindAttribute(fallback, key);
            return value == null ? default : value.Value<T>();
        }

        private static JToken FindAttribute(JObject source, string key)
        {
            if (source == null)
            {
                return null;
            }

            var value = source[key];
            if (value != null)
            {
                return value;
            }

            JToken current = source;
            foreach (var part in key.Split('.'))
            {
                if (current is not JObject currentObject)
                {
                    return null;
                }

                current = currentObject[part];
                if (current == null)
                {
                    return null;
                }
            }

            return current;
        }
    }
}
