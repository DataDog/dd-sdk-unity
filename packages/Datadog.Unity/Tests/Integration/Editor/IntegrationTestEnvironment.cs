// Unless explicitly stated otherwise all files in this repository are licensed under the Apache License Version 2.0.
// This product includes software developed at Datadog (https://www.datadoghq.com/).
// Copyright 2026-Present Datadog, Inc.

using System;
using System.IO;
using System.Net.Http;
using Newtonsoft.Json;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;

namespace Datadog.Unity.Tests.Integration
{
    // Ensure the mock server is running, then apply and restore SDK settings.
    [InitializeOnLoad]
    public class IntegrationTestEnvironment : IPrebuildSetup, IPostBuildCleanup
    {
        private static bool settingsApplied;

        private static string ProjectPath => Directory.GetParent(Application.dataPath).FullName;

        private static IntegrationTestSettings Settings => new IntegrationTestSettings(
            DatadogConfigurationOptions.DefaultDatadogSettingsPath,
            Path.Combine(ProjectPath, "Library/DatadogIntegrationTests/DatadogSettings.original"));

        static IntegrationTestEnvironment()
        {
            EditorApplication.delayCall += () =>
            {
                if (!settingsApplied && !EditorApplication.isPlayingOrWillChangePlaymode)
                {
                    Settings.Restore(); // Recover the asset after a previous Editor crash.
                }
            };
        }

        [MenuItem("Datadog/Mock Server/Start")]
        public static void StartMockServer()
        {
            RunMockServer("start");
        }

        [MenuItem("Datadog/Mock Server/Inspect Requests")]
        public static void InspectMockServer()
        {
            try
            {
                var serverState = RunMockServer("status");
                Application.OpenURL($"{serverState.Endpoint}/inspect/");
            }
            catch (Exception exception)
            {
                if (Application.isBatchMode)
                {
                    throw;
                }

                EditorUtility.DisplayDialog(
                    "Datadog Mock Server",
                    $"Could not inspect the mock server. Make sure it is running.\n\n{exception.Message}",
                    "OK");
            }
        }

        [MenuItem("Datadog/Mock Server/Stop")]
        public static void StopMockServer()
        {
            PythonScriptUtils.Run("dd-unity-integration-test-setup", $"stop --project \"{ProjectPath}\"");
        }

        public void Setup()
        {
            settingsApplied = true;
            Settings.Restore();
            var serverState = RunMockServer("start");
            Settings.Apply(serverState.Endpoint);
            // Contact the local test server directly, including behind a CI proxy.
            using var client = new HttpClient(new HttpClientHandler { UseProxy = false })
            {
                Timeout = TimeSpan.FromSeconds(10),
            };
            client.GetStringAsync($"{serverState.Endpoint}/reset").GetAwaiter().GetResult();
        }

        public void Cleanup()
        {
            // The player contains the test configuration now. It still needs the
            // server during execution, so post-build cleanup only restores settings.
            try
            {
                Settings.Restore();
            }
            finally
            {
                settingsApplied = false;
            }
        }

        private static ServerState RunMockServer(string action)
        {
            var json = PythonScriptUtils.Run("dd-unity-integration-test-setup", $"{action} --project \"{ProjectPath}\"");
            var serverState = JsonConvert.DeserializeObject<ServerState>(json);
            if (string.IsNullOrEmpty(serverState?.Endpoint))
            {
                throw new InvalidDataException("The mock server command did not return an endpoint.");
            }

            return serverState;
        }

        private class ServerState
        {
            [JsonProperty("endpoint")]
            public string Endpoint { get; set; }
        }
    }
}
