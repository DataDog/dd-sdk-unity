// Unless explicitly stated otherwise all files in this repository are licensed under the Apache License Version 2.0.
// This product includes software developed at Datadog (https://www.datadoghq.com/).
// Copyright 2026-Present Datadog, Inc.

using System;
using System.Collections.Generic;
using Datadog.Unity.Core;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json.Serialization;
using NUnit.Framework;

namespace Datadog.Unity.Tests
{
    public class DatadogJsonTests
    {
        private Func<JsonSerializerSettings> _originalSettings;
        private Func<JsonSerializerSettings> _applicationSettings;

        [SetUp]
        public void SetUp()
        {
            _originalSettings = JsonConvert.DefaultSettings;
            _applicationSettings = () => new JsonSerializerSettings
            {
                ContractResolver = new CamelCasePropertyNamesContractResolver(),
                Converters = { new StringEnumConverter { AllowIntegerValues = false } },
                DefaultValueHandling = DefaultValueHandling.Ignore,
                NullValueHandling = NullValueHandling.Ignore,
                Formatting = Formatting.Indented,
                MissingMemberHandling = MissingMemberHandling.Error,
            };
            JsonConvert.DefaultSettings = _applicationSettings;
        }

        [TearDown]
        public void TearDown()
        {
            JsonConvert.DefaultSettings = _originalSettings;
        }

        [Test]
        public void SerializeIgnoresApplicationDefaults()
        {
            var json = DatadogJson.Serialize(new TestPayload());
            var payload = JObject.Parse(json);

            Assert.AreEqual(0, (int)payload["Count"]);
            Assert.AreEqual(JTokenType.Integer, payload["Mode"].Type);
            Assert.AreEqual(0, (int)payload["Mode"]);
            Assert.AreEqual(JTokenType.Null, payload["Optional"].Type);
            Assert.IsFalse(payload.ContainsKey("count"));
            Assert.IsFalse(json.Contains("\n"));
            Assert.AreSame(_applicationSettings, JsonConvert.DefaultSettings);
        }

        [Test]
        public void SerializePreservesDictionaryKeysAndEscapesNewlines()
        {
            var json = DatadogJson.Serialize(new Dictionary<string, object>
            {
                { "PascalCaseKey", false },
                { "NullValue", null },
                { "Message", "first\nsecond" },
            });

            Assert.AreEqual("{\"PascalCaseKey\":false,\"NullValue\":null,\"Message\":\"first\\nsecond\"}", json);
        }

        [Test]
        public void SerializeHonorsModelAttributes()
        {
            var json = DatadogJson.Serialize(new AttributedPayload());

            Assert.AreEqual("{\"wire_name\":0}", json);
        }

        [Test]
        public void DeserializeIgnoresApplicationConvertersAndUnknownMemberPolicy()
        {
            var value = DatadogJson.Deserialize<TestPayload>("{\"Count\":5,\"Mode\":1,\"unknown\":true}");

            Assert.AreEqual(5, value.Count);
            Assert.AreEqual(TestMode.Second, value.Mode);
        }

        [Test]
        public void ToObjectIgnoresApplicationConvertersAndUnknownMemberPolicy()
        {
            var token = JObject.Parse("{\"Count\":5,\"Mode\":1,\"unknown\":true}");

            var value = DatadogJson.ToObject<TestPayload>(token);

            Assert.AreEqual(5, value.Count);
            Assert.AreEqual(TestMode.Second, value.Mode);
        }

        [Test]
        public void JsonOperationsDoNotInvokeOrReplaceApplicationSettingsFactory()
        {
            Func<JsonSerializerSettings> factory = () => throw new InvalidOperationException("Application settings");
            JsonConvert.DefaultSettings = factory;

            Assert.AreEqual("0", DatadogJson.Serialize(0));
            Assert.AreEqual(0, DatadogJson.Deserialize<int>("0"));
            Assert.AreEqual(0, DatadogJson.ToObject<int>(new JValue(0)));
            Assert.AreSame(factory, JsonConvert.DefaultSettings);
        }

        [Test]
        public void DeserializeRejectsAdditionalContent()
        {
            Assert.Throws<JsonReaderException>(() => DatadogJson.Deserialize<object>("{} {}"));
        }

        public enum TestMode
        {
            First,
            Second,
        }

        private class TestPayload
        {
            public int Count { get; set; }
            public TestMode Mode { get; set; }
            public string Optional { get; set; }
        }

        private class AttributedPayload
        {
            [JsonProperty("wire_name")]
            public int RenamedValue { get; set; }

            [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
            public string OmittedValue { get; set; }
        }
    }
}
