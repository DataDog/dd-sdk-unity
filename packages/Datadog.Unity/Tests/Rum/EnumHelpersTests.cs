// Unless explicitly stated otherwise all files in this repository are licensed under the Apache License Version 2.0.
// This product includes software developed at Datadog (https://www.datadoghq.com/).
// Copyright 2026-Present Datadog, Inc.

using NUnit.Framework;

namespace Datadog.Unity.Rum.Tests
{
    public class EnumHelpersTests
    {
        [TestCase("POST", RumHttpMethod.Post)]
        [TestCase("GET", RumHttpMethod.Get)]
        [TestCase("HEAD", RumHttpMethod.Head)]
        [TestCase("PUT", RumHttpMethod.Put)]
        [TestCase("DELETE", RumHttpMethod.Delete)]
        [TestCase("PATCH", RumHttpMethod.Patch)]
        [TestCase("CONNECT", RumHttpMethod.Connect)]
        [TestCase("oPtIoNs", RumHttpMethod.Options)]
        [TestCase("TRACE", RumHttpMethod.Trace)]
        [TestCase(null, RumHttpMethod.Get)]
        [TestCase("", RumHttpMethod.Get)]
        [TestCase("unknown", RumHttpMethod.Get)]
        public void ParsesHttpMethodsAndDefaultsUnknownValuesToGet(string method, RumHttpMethod expected)
        {
            Assert.AreEqual(expected, EnumHelpers.HttpMethodFromString(method));
        }
    }
}
