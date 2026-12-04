// Unless explicitly stated otherwise all files in this repository are licensed under the Apache License Version 2.0.
// This product includes software developed at Datadog (https://www.datadoghq.com/).
// Copyright 2023-Present Datadog, Inc.

using System.IO;
using UnityEditor;
using UnityEngine;

namespace Datadog.Unity.Editor
{
    internal static class DatadogSettingsAssetUtility
    {
        internal static DatadogConfigurationOptions GetOrCreate(string settingsPath = null)
        {
            settingsPath ??= DatadogConfigurationOptions.DefaultDatadogSettingsPath;
            var options = AssetDatabase.LoadAssetAtPath<DatadogConfigurationOptions>(settingsPath);
            if (options == null)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(settingsPath));

                options = ScriptableObject.CreateInstance<DatadogConfigurationOptions>();

                AssetDatabase.CreateAsset(options, settingsPath);
                AssetDatabase.SaveAssets();
            }

            return options;
        }
    }
}
