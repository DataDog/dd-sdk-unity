// Unless explicitly stated otherwise all files in this repository are licensed under the Apache License Version 2.0.
// This product includes software developed at Datadog (https://www.datadoghq.com/).
// Copyright 2026-Present Datadog, Inc.

using System.Globalization;
using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Datadog.Unity.Core
{
    // SDK transport contracts must be independent of JsonConvert.DefaultSettings.
    internal static class DatadogJson
    {
        internal static string Serialize(object value)
        {
            var serializer = JsonSerializer.Create();
            serializer.Formatting = Formatting.None;
            using (var writer = new StringWriter(CultureInfo.InvariantCulture))
            {
                serializer.Serialize(writer, value);
                return writer.ToString();
            }
        }

        internal static T Deserialize<T>(string json)
        {
            var serializer = JsonSerializer.Create();
            serializer.CheckAdditionalContent = true;
            using (var reader = new JsonTextReader(new StringReader(json)))
            {
                return serializer.Deserialize<T>(reader);
            }
        }

        internal static T ToObject<T>(JToken token)
        {
            return token.ToObject<T>(JsonSerializer.Create());
        }
    }
}
