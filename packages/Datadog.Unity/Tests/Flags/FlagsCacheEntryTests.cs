// Unless explicitly stated otherwise all files in this repository are licensed under the Apache License Version 2.0.
// This product includes software developed at Datadog (https://www.datadoghq.com/).
// Copyright 2026-Present Datadog, Inc.

using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace Datadog.Unity.Flags.Tests
{
    public class FlagsCacheEntryTests
    {
        private static readonly FlagsCacheKey Key = new FlagsCacheKey("scope", "context", "selection");

        [Test]
        [TestCase("BOOLEAN", "true")]
        [TestCase("STRING", "\"red \\\"é😀\\\" \\n\"")]
        [TestCase("STRING", "\"2026-12-22T10:00:00.1234567+02:00\"")]
        [TestCase("STRING", "\"\"")]
        [TestCase("INTEGER", "9007199254740993")]
        [TestCase("INTEGER", "-1")]
        [TestCase("NUMERIC", "3.14")]
        [TestCase("NUMERIC", "1.0")]
        [TestCase("JSON", "{\"nested\":{\"when\":\"2026-12-22T10:00:00Z\",\"list\":[1,2.5,null,\"x\"]}}")]
        [TestCase("JSON", "null")]
        public void FlagsParseTheSameFromTheEntryAsFromTheNetwork(string type, string value)
        {
            var body = Body("{\"flag\":{\"variationType\":\"" + type + "\",\"variationValue\":" + value +
                ",\"doLog\":true,\"allocationKey\":\"alloc\",\"variationKey\":\"on\",\"reason\":\"SPLIT\"}}");

            var restored = FlagsCacheEntry.Deserialize(FlagsCacheEntry.FromResponse(Key, 5, body).Serialize());

            Assert.IsTrue(PrecomputeAssignmentsFetcher.TryParseResponse(body, out var expected));
            Assert.IsTrue(PrecomputeAssignmentsFetcher.TryParseResponse(restored.Response, out var actual));
            Assert.AreEqual(Describe(expected), Describe(actual));
            StringAssert.Contains(value, restored.Response);
        }

        [Test]
        public void KeyAndTimeSurviveARoundTrip([Values(null, "selection")] string selection)
        {
            var key = new FlagsCacheKey("scope", "context", selection);

            var restored = FlagsCacheEntry.Deserialize(
                FlagsCacheEntry.FromResponse(key, 1798000000000, Body("{}")).Serialize());

            Assert.AreEqual(key, restored.Key);
            Assert.AreEqual(1798000000000, restored.FetchedAt);
        }

        [Test]
        public void OnlyTheFlagsOfTheResponseAreStored()
        {
            var body = "{\"data\":{\"id\":\"user-secret\",\"attributes\":{\"flags\":{},\"subject\":\"user-secret\"}}}";

            StringAssert.DoesNotContain("user-secret", FlagsCacheEntry.FromResponse(Key, 5, body).Serialize());
        }

        [Test]
        [TestCase(null)]
        [TestCase("")]
        [TestCase("not json")]
        [TestCase("[]")]
        [TestCase("{\"data\":{}}")]
        [TestCase("{\"data\":{\"attributes\":{\"flags\":null}}}")]
        [TestCase("{\"data\":{\"attributes\":{\"flags\":[]}}}")]
        public void ResponseWithoutAFlagsObjectHasNoEntry(string body)
        {
            Assert.IsNull(FlagsCacheEntry.FromResponse(Key, 5, body));
        }

        [Test]
        public void AnotherFormatVersionIsIgnored([Values(0, 2)] int version)
        {
            Assert.IsNull(FlagsCacheEntry.Deserialize("{\"formatVersion\":" + version + "}"));
        }

        [Test]
        public void MissingFieldIsInvalid(
            [Values("formatVersion", "scope", "context", "flagSelection", "fetchedAt", "response")] string field)
        {
            var file = JObject.Parse(FlagsCacheEntry.FromResponse(Key, 5, Body("{}")).Serialize());
            file.Remove(field);

            Assert.Catch<JsonException>(() => FlagsCacheEntry.Deserialize(file.ToString()));
        }

        [Test]
        public void ApplicationJsonSettingsDoNotChangeTheEntry()
        {
            var expected = FlagsCacheEntry.FromResponse(Key, 5, Body("{\"a\":{\"variationValue\":1.5}}")).Serialize();
            var previous = JsonConvert.DefaultSettings;
            try
            {
                JsonConvert.DefaultSettings = () => new JsonSerializerSettings
                {
                    Formatting = Formatting.Indented,
                    FloatParseHandling = FloatParseHandling.Decimal,
                    DefaultValueHandling = DefaultValueHandling.Ignore,
                };

                var actual = FlagsCacheEntry.FromResponse(Key, 5, Body("{\"a\":{\"variationValue\":1.5}}")).Serialize();
                Assert.AreEqual(expected, actual);
                Assert.AreEqual(Key, FlagsCacheEntry.Deserialize(actual).Key);
            }
            finally
            {
                JsonConvert.DefaultSettings = previous;
            }
        }

        private static string Body(string flags) => "{\"data\":{\"id\":\"user\",\"attributes\":{\"flags\":" + flags + "}}}";

        private static string Describe(Dictionary<string, FlagAssignment> flags) => string.Join(";", flags.Select(f =>
            $"{f.Key}|{f.Value.VariationType}|{Describe(f.Value.VariationValue)}|{f.Value.DoLog}|" +
            $"{f.Value.AllocationKey}|{f.Value.VariationKey}|{f.Value.Reason}"));

        private static string Describe(object value) => $"{value?.GetType().Name}:{JsonConvert.SerializeObject(value)}";
    }
}
