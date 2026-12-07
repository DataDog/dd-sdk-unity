// Unless explicitly stated otherwise all files in this repository are licensed under the Apache License Version 2.0.
// This product includes software developed at Datadog (https://www.datadoghq.com/).
// Copyright 2026-Present Datadog, Inc.

#if !UNITY_EDITOR
using UnityEngine;

[assembly: UnityEngine.Scripting.AlwaysLinkAssembly]

namespace Datadog.Unity
{
    internal static class DatadogInitialization
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterAssembliesLoaded)]
        private static void Initialize()
        {
            var settings = DatadogConfigurationOptions.Load();
            if (settings != null && settings.Enabled && settings.AutomaticallyInitialize)
            {
                DatadogSdk.Initialize();
            }
        }
    }
}
#endif
