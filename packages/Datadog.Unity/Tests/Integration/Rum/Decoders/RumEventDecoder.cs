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
        public readonly JObject rumEvent;

        public string EventType
        {
            get => rumEvent.Value<string>("type");
        }

        public string Session
        {
            get => jsonGetProp<string>(rumEvent, "session.id");
        }

        public long Date
        {
            get => jsonGetProp<long>(rumEvent, "date");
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

        public T GetAttribute<T>(string key)
        {
            var value = JsonGetToken(rumEvent, key) ?? JsonGetToken(Attributes, key);
            return value == null ? default : value.Value<T>();
        }

        public string UserName => jsonGetProp<string>(rumEvent, "usr.name");

        public string UserId => jsonGetProp<string>(rumEvent, "usr.id");

        public string UserEmail => jsonGetProp<string>(rumEvent, "usr.email");

        public JObject UserAttributes => rumEvent["usr"] as JObject;

        protected RumEventDecoder(JObject rawJson)
        {
            rumEvent = rawJson;
        }

        public static RumEventDecoder fromJson(JObject eventJson)
        {
            var type = eventJson.Value<string>("type");
            switch (type)
            {
                case "view": return new RumViewEventDecoder(eventJson);
                case "action": return new RumActionEventDecoder(eventJson);
                case "error": return new RumErrorEventDecoder(eventJson);
                case "resource": return new RumResourceEventDecoder(eventJson);
                case "telemetry": return new RumTelemetryEventDecoder(eventJson);
                case "long_task": return new RumLongTaskEventDecoder(eventJson);
                default:
                    Debug.Log($"Unknown RUM event type: {type}");
                    break;
            }

            return null;
        }

        // Read a nested property or a literal dotted key.
        public static T jsonGetProp<T>(JObject eventJson, string key)
        {
            var value = JsonGetToken(eventJson, key);
            return value == null ? default : value.Value<T>();
        }

        private static JToken JsonGetToken(JObject eventJson, string key)
        {
            if (eventJson == null)
            {
                return null;
            }

            var value = eventJson[key];
            if (value != null)
            {
                return value;
            }

            JToken current = eventJson;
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
