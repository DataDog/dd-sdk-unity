// Unless explicitly stated otherwise all files in this repository are licensed under the Apache License Version 2.0.
// This product includes software developed at Datadog (https://www.datadoghq.com/).
// Copyright 2023-Present Datadog, Inc.

using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace Datadog.Unity.Tests.Integration.Logs
{
    public class LogDecoder
    {
        private readonly JObject _attributes;

        private LogDecoder(JObject attributes)
        {
            _attributes = attributes;
        }

        public string Status
        {
            get { return GetAttribute<string>("status"); }
        }

        public string Message
        {
            get { return GetAttribute<string>("message"); }
        }

        public string ServiceName
        {
            get { return GetAttribute<string>("service"); }
        }

        public string[] Tags
        {
            get { return GetAttribute<string>("ddtags").Split(','); }
        }

        public string ApplicationVersion
        {
            get
            {
#if UNITY_IOS
                return GetAttribute<string>("version");
#else
                var tag = Tags.FirstOrDefault(e => e.StartsWith("version:"));
                return tag == null ? string.Empty : tag.Split(":")[1];
#endif
            }
        }

        public string LoggerName
        {
            get { return GetAttribute<string>("logger.name"); }
        }

        public string SdkVersion
        {
            get
            {
#if UNITY_WEBGL
                const string prefix = "sdk_version:";
                var tag = Tags.FirstOrDefault(value => value.StartsWith(prefix));
                return tag?.Substring(prefix.Length);
#else
                return GetAttribute<string>("logger.version");
#endif
            }
        }

        public string ErrorKind
        {
            get { return GetAttribute<string>("error.kind"); }
        }

        public string ErrorMessage
        {
            get { return GetAttribute<string>("error.message"); }
        }

        public string ErrorStack
        {
            get { return GetAttribute<string>("error.stack"); }
        }

        public string UserId
        {
            get { return GetAttribute<string>("usr.id"); }
        }

        public string UserName
        {
            get { return GetAttribute<string>("usr.name"); }
        }

        public string UserEmail
        {
            get { return GetAttribute<string>("usr.email"); }
        }

        public Dictionary<string, object> UserExtraInfo
        {
            get
            {
                if (_attributes.TryGetValue("usr", out var value))
                {
                    return ((JObject)value).ToObject<Dictionary<string, object>>();
                }

                return _attributes.Properties().Where(property => property.Name.StartsWith("usr."))
                    .ToDictionary(property => property.Name.Substring(4), property => property.Value.ToObject<object>());
            }
        }

        internal static List<LogDecoder> LogsFromMockServer(List<MockServerLog> mockServerLogs)
        {
            var logs = new List<LogDecoder>();
            foreach (var mockLog in mockServerLogs)
            {
                if (mockLog.Endpoint.Contains("/logs"))
                {
                    mockLog.Requests.ForEach((e) => e.Schemas.ForEach((schema) =>
                    {
                        var json = schema.ParseDecompressedJsonData<JObject>();
                        foreach (var jsonLog in json)
                        {
                            logs.Add(new LogDecoder(jsonLog));
                        }
                    }));
                }
            }

            return logs;
        }

        // Reads a literal dotted key or nested property from the log event root.
        public T GetAttribute<T>(string key)
        {
            var value = _attributes[key] ?? _attributes.SelectToken(key);
            return value == null ? default : value.Value<T>();
        }
    }
}
