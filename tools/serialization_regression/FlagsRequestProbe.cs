// Unless explicitly stated otherwise all files in this repository are licensed under the Apache License Version 2.0.
// This product includes software developed at Datadog (https://www.datadoghq.com/).
// Copyright 2026-Present Datadog, Inc.

using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

// Include this assembly in the minimal scene without preserving its DTO members.
[assembly: UnityEngine.Scripting.AlwaysLinkAssembly]

namespace Datadog.Unity.Flags
{
    // This probe never accesses a transport DTO or reflects over one: doing so could
    // preserve the members whose removal this integration test is intended to detect.
    internal sealed class FlagsRequestProbe : MonoBehaviour
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void StartProbe()
        {
            new GameObject("FlagsRequestProbe").AddComponent<FlagsRequestProbe>();
        }

        private IEnumerator Start()
        {
            foreach (var withAttributes in new[] { false, true })
            {
                bool completed = false;
                string path = withAttributes ? "attributes" : "empty-attributes";
                var fetcher = new PrecomputeAssignmentsFetcher(
                    Environment.GetEnvironmentVariable("FLAGS_PROBE_URL") + "/" + path,
                    "synthetic-client-token", "synthetic-application-id", "integration-test", null);
                var attributes = withAttributes
                    ? new Dictionary<string, object> { { "plan", "premium" } }
                    : null;
                fetcher.Fetch(new FlagsEvaluationContext("synthetic-subject", attributes), flags =>
                {
                    Debug.Log("Flags request completed: " + path + "; parsed=" + (flags != null));
                    completed = true;
                });
                float deadline = Time.realtimeSinceStartup + 40;
                while (!completed && Time.realtimeSinceStartup < deadline)
                    yield return null;
                if (!completed)
                {
                    Debug.LogError("Flags request timed out: " + path);
                    Application.Quit(2);
                    yield break;
                }
            }
            Application.Quit(0);
        }
    }
}
