// Unless explicitly stated otherwise all files in this repository are licensed under the Apache License Version 2.0.
// This product includes software developed at Datadog (https://www.datadoghq.com/).
// Copyright 2026-Present Datadog, Inc.

using System;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.Callbacks;
using UnityEngine;

namespace Datadog.Unity.Editor
{
    internal static class DatadogConfigurationScriptCreator
    {
        internal const string PendingCreationKey = "Datadog.Unity.PendingConfigurationCreation";

        internal static bool HasPendingCreation => !string.IsNullOrEmpty(SessionState.GetString(PendingCreationKey, string.Empty));

        internal static void ShowCreateDialog(DatadogConfigurationOptions settings)
        {
            const string scriptsFolder = "Assets/Scripts";
            if (!AssetDatabase.IsValidFolder(scriptsFolder))
            {
                AssetDatabase.CreateFolder("Assets", "Scripts");
            }

            var path = EditorUtility.SaveFilePanelInProject(
                "Create Datadog configuration", "GameDatadogConfiguration", "cs",
                "Choose a C# class name and a runtime scripts folder. The asset will be created beside Datadog settings.", scriptsFolder);
            if (string.IsNullOrEmpty(path))
            {
                return;
            }

            try
            {
                Create(settings, path);
            }
            catch (Exception exception)
            {
                EditorUtility.DisplayDialog("Could not create Datadog configuration", exception.Message, "OK");
            }
        }

        internal static void Create(DatadogConfigurationOptions settings, string scriptPath)
        {
            if (HasPendingCreation)
            {
                throw new InvalidOperationException("A configuration script is already being created.");
            }

            var className = Path.GetFileNameWithoutExtension(scriptPath);
            var settingsGuid = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(settings));
            if (string.IsNullOrEmpty(settingsGuid))
            {
                throw new ArgumentException("Save the Datadog settings asset before creating a configuration script.");
            }

            EditorUtility.SetDirty(settings);
            AssetDatabase.SaveAssetIfDirty(settings);
            var source = CreateSource(className);
            var unchanged = File.Exists(scriptPath) && File.ReadAllText(scriptPath) == source;
            if (!unchanged)
            {
                File.WriteAllText(scriptPath, source, new UTF8Encoding(false));
            }

            var pending = new PendingCreation { ScriptPath = scriptPath, SettingsGuid = settingsGuid };
            SessionState.SetString(PendingCreationKey, JsonUtility.ToJson(pending));
            try
            {
                if (unchanged && AssetDatabase.LoadAssetAtPath<MonoScript>(scriptPath)?.GetClass() != null)
                {
                    EditorApplication.delayCall += CompletePendingCreation;
                }
                else
                {
                    AssetDatabase.ImportAsset(scriptPath, ImportAssetOptions.ForceSynchronousImport);
                }
            }
            catch
            {
                SessionState.EraseString(PendingCreationKey);
                throw;
            }
        }

        [DidReloadScripts]
        private static void OnScriptsReloaded()
        {
            if (HasPendingCreation)
            {
                EditorApplication.delayCall += CompletePendingCreation;
            }
        }

        private static void CompletePendingCreation()
        {
            if (!HasPendingCreation)
            {
                return;
            }

            if (EditorApplication.isCompiling || EditorApplication.isUpdating)
            {
                EditorApplication.delayCall += CompletePendingCreation;
                return;
            }

            var pending = JsonUtility.FromJson<PendingCreation>(SessionState.GetString(PendingCreationKey, string.Empty));
            SessionState.EraseString(PendingCreationKey);
            try
            {
                var settingsPath = AssetDatabase.GUIDToAssetPath(pending.SettingsGuid);
                var settings = AssetDatabase.LoadAssetAtPath<DatadogConfigurationOptions>(settingsPath);
                var script = AssetDatabase.LoadAssetAtPath<MonoScript>(pending.ScriptPath);
                var type = script != null ? script.GetClass() : null;
                if (settings == null || type == null || type.IsAbstract || !typeof(DatadogOptionsConfiguration).IsAssignableFrom(type))
                {
                    throw new InvalidOperationException("The generated configuration script or its Datadog settings asset could not be loaded.");
                }

                var assetPath = Path.Combine(Path.GetDirectoryName(settingsPath), type.Name + ".asset").Replace('\\', '/');
                var configuration = settings.ConfigurationScript;
                if (configuration == null || configuration.GetType() != type)
                {
                    configuration = AssetDatabase.LoadAssetAtPath<DatadogOptionsConfiguration>(assetPath);
                }

                if (configuration == null || configuration.GetType() != type)
                {
                    assetPath = AssetDatabase.GenerateUniqueAssetPath(assetPath);
                    configuration = (DatadogOptionsConfiguration)ScriptableObject.CreateInstance(type);
                    AssetDatabase.CreateAsset(configuration, assetPath);
                }

                Undo.RecordObject(settings, "Assign Datadog configuration");
                settings.ConfigurationScript = configuration;
                EditorUtility.SetDirty(settings);
                AssetDatabase.SaveAssetIfDirty(settings);
                Selection.activeObject = configuration;
                EditorGUIUtility.PingObject(configuration);
            }
            catch (Exception exception)
            {
                Debug.LogError($"Could not create the Datadog configuration asset: {exception.Message}");
            }
        }

        private static string CreateSource(string className)
        {
            return $@"using Datadog.Unity;

public class {className} : DatadogOptionsConfiguration
{{
    public override void Configure(DatadogConfigurationOptions options)
    {{
        // Set runtime SDK options here.
    }}
}}
";
        }

        [Serializable]
        private class PendingCreation
        {
            public string ScriptPath;
            public string SettingsGuid;
        }
    }
}
