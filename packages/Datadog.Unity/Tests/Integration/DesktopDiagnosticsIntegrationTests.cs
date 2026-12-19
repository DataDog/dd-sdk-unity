// Unless explicitly stated otherwise all files in this repository are licensed under the Apache License Version 2.0.
// This product includes software developed at Datadog (https://www.datadoghq.com/).
// Copyright 2023-Present Datadog, Inc.

using System;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Datadog.Unity.Tests.Integration
{
    [UnityPlatform(include = new[] { RuntimePlatform.OSXPlayer, RuntimePlatform.WindowsPlayer, RuntimePlatform.LinuxPlayer })]
    public class DesktopDiagnosticsIntegrationTests : IntegrationTestBase
    {
        [Test]
        [Category("integration")]
        public async Task NativeInitializationErrorIsLoggedToUnity()
        {
            var options = ScriptableObject.CreateInstance<DatadogConfigurationOptions>();
            options.ClientToken = string.Empty;
            options.Env = "integration";
            options.ServiceName = "diagnostics-test";

            // The desktop assembly is only present in players, so resolve its registered type at runtime.
            var registered = typeof(DatadogSdk)
                .GetField("_registeredPlatform", BindingFlags.Static | BindingFlags.NonPublic)
                .GetValue(null);
            var platform = (IDatadogPlatform)Activator.CreateInstance(registered.GetType());
            try
            {
                LogAssert.Expect(
                    LogType.Error,
                    new Regex("Datadog: SDK initialization failed: .*'client_token'"));
                var exception = Assert.Throws<InvalidOperationException>(() => platform.Init(options));
                Assert.That(exception.Message, Is.EqualTo("Failed to create the native Datadog SDK core."));
                await Task.CompletedTask;
            }
            finally
            {
                ((IDisposable)platform).Dispose();
                UnityEngine.Object.Destroy(options);
            }
        }
    }
}
