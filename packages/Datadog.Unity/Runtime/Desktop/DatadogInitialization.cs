// Unless explicitly stated otherwise all files in this repository are licensed under the Apache License Version 2.0.
// This product includes software developed at Datadog (https://www.datadoghq.com/).
// Copyright 2023-Present Datadog, Inc.

using UnityEngine;
using UnityEngine.Scripting;

[assembly: Preserve]
[assembly: AlwaysLinkAssembly]

namespace Datadog.Unity.Desktop
{
    [Preserve]
    public static class DatadogInitialization
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        public static void InitializeDatadog()
        {
#if UNITY_STANDALONE_WIN
            // TODO(RUM-20814): Enable Windows ARM64 when native SDK artifacts are available.
            var processArchitecture = System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture;
            if (processArchitecture != System.Runtime.InteropServices.Architecture.X64)
            {
                Debug.LogWarning($"[Datadog] Windows {processArchitecture} is not supported. " +
                    "The Datadog SDK is disabled; use a Windows x64 build to enable it.");
                return;
            }
#endif

            DatadogSdk.RegisterPlatform(new DatadogDesktopPlatform());
        }
    }
}
