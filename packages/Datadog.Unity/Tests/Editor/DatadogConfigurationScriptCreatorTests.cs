// Unless explicitly stated otherwise all files in this repository are licensed under the Apache License Version 2.0.
// This product includes software developed at Datadog (https://www.datadoghq.com/).
// Copyright 2026-Present Datadog, Inc.

using System.Collections;
using System.IO;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;

namespace Datadog.Unity.Editor.Tests
{
    public class DatadogConfigurationScriptCreatorTests
    {
        private const string Folder = "Assets/DatadogConfigurationScriptCreatorTests";
        private const string ScriptsFolder = Folder + "/Scripts";
        private const string SettingsFolder = Folder + "/Resources";
        private const string ClassName = "GeneratedDatadogConfigurationForEditorTest";
        private const string ScriptPath = ScriptsFolder + "/" + ClassName + ".cs";
        private const string SettingsPath = SettingsFolder + "/DatadogSettings.asset";
        private const string ReservedAssetPath = SettingsFolder + "/" + ClassName + ".asset";
        private const string OwnsFolderKey = "Datadog.ConfigurationScriptCreatorTests.OwnsFolder";
        private const string ConfigurationGuidKey = "Datadog.ConfigurationScriptCreatorTests.ConfigurationGuid";

        [UnityTest]
        public IEnumerator CreatesCompilesAndAssignsAssetAndReplacesExistingScript()
        {
            Assert.IsFalse(Directory.Exists(Folder), "The temporary test folder must not already exist.");
            AssetDatabase.CreateFolder("Assets", Path.GetFileName(Folder));
            SessionState.SetBool(OwnsFolderKey, true);
            AssetDatabase.CreateFolder(Folder, "Scripts");
            AssetDatabase.CreateFolder(Folder, "Resources");
            var settings = DatadogSettingsAssetUtility.GetOrCreate(SettingsPath);
            var reserved = ScriptableObject.CreateInstance<DatadogConfigurationOptions>();
            reserved.Env = "preserve-existing-asset";
            AssetDatabase.CreateAsset(reserved, ReservedAssetPath);

            DatadogConfigurationScriptCreator.Create(settings, ScriptPath);
            Assert.IsTrue(DatadogConfigurationScriptCreator.HasPendingCreation);
            yield return new RecompileScripts();

            var deadline = EditorApplication.timeSinceStartup + 10;
            while (DatadogConfigurationScriptCreator.HasPendingCreation && EditorApplication.timeSinceStartup < deadline)
            {
                yield return null;
            }

            Assert.IsFalse(DatadogConfigurationScriptCreator.HasPendingCreation);
            VerifyCreatedAsset();

            var source = File.ReadAllText(ScriptPath);
            var scriptGuid = AssetDatabase.AssetPathToGUID(ScriptPath);
            var reloadedSettings = AssetDatabase.LoadAssetAtPath<DatadogConfigurationOptions>(SettingsPath);
            SessionState.SetString(ConfigurationGuidKey, AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(reloadedSettings.ConfigurationScript)));
            reloadedSettings.ConfigurationScript.name = "Preserved configuration";
            EditorUtility.SetDirty(reloadedSettings.ConfigurationScript);
            AssetDatabase.SaveAssetIfDirty(reloadedSettings.ConfigurationScript);
            File.AppendAllText(ScriptPath, "\n// Replace this content.\n");
            DatadogConfigurationScriptCreator.Create(reloadedSettings, ScriptPath);
            Assert.AreEqual(source, File.ReadAllText(ScriptPath));
            Assert.AreEqual(scriptGuid, AssetDatabase.AssetPathToGUID(ScriptPath));
            yield return new RecompileScripts();

            deadline = EditorApplication.timeSinceStartup + 10;
            while (DatadogConfigurationScriptCreator.HasPendingCreation && EditorApplication.timeSinceStartup < deadline)
            {
                yield return null;
            }

            Assert.IsFalse(DatadogConfigurationScriptCreator.HasPendingCreation);
            VerifyCreatedAsset();
            reloadedSettings = AssetDatabase.LoadAssetAtPath<DatadogConfigurationOptions>(SettingsPath);
            var configurationGuid = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(reloadedSettings.ConfigurationScript));
            Assert.AreEqual(SessionState.GetString(ConfigurationGuidKey, string.Empty), configurationGuid);
            Assert.AreEqual("Preserved configuration", reloadedSettings.ConfigurationScript.name);
            Assert.AreEqual(2, Directory.GetFiles(SettingsFolder, ClassName + "*.asset").Length);

            var lastWriteTime = File.GetLastWriteTimeUtc(ScriptPath);
            Selection.activeObject = null;
            DatadogConfigurationScriptCreator.Create(reloadedSettings, ScriptPath);

            deadline = EditorApplication.timeSinceStartup + 10;
            while (DatadogConfigurationScriptCreator.HasPendingCreation && EditorApplication.timeSinceStartup < deadline)
            {
                yield return null;
            }

            Assert.IsFalse(DatadogConfigurationScriptCreator.HasPendingCreation);
            Assert.AreEqual(lastWriteTime, File.GetLastWriteTimeUtc(ScriptPath));
            VerifyCreatedAsset();
            reloadedSettings = AssetDatabase.LoadAssetAtPath<DatadogConfigurationOptions>(SettingsPath);
            configurationGuid = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(reloadedSettings.ConfigurationScript));
            Assert.AreEqual(SessionState.GetString(ConfigurationGuidKey, string.Empty), configurationGuid);
            Assert.AreSame(reloadedSettings.ConfigurationScript, Selection.activeObject);
            Assert.AreEqual("Preserved configuration", reloadedSettings.ConfigurationScript.name);
            Assert.AreEqual(2, Directory.GetFiles(SettingsFolder, ClassName + "*.asset").Length);
        }

        private static void VerifyCreatedAsset()
        {
            var reloadedSettings = AssetDatabase.LoadAssetAtPath<DatadogConfigurationOptions>(SettingsPath);
            Assert.IsNotNull(reloadedSettings);
            Assert.IsNotNull(reloadedSettings.ConfigurationScript);
            Assert.AreEqual(ClassName, reloadedSettings.ConfigurationScript.GetType().Name);
            var assignedAssetPath = AssetDatabase.GetAssetPath(reloadedSettings.ConfigurationScript);
            Assert.AreEqual(SettingsFolder, Path.GetDirectoryName(assignedAssetPath));
            Assert.IsFalse(File.Exists(Path.ChangeExtension(ScriptPath, ".asset")));
            Assert.AreNotEqual(ReservedAssetPath, assignedAssetPath);
            Assert.AreEqual("preserve-existing-asset", AssetDatabase.LoadAssetAtPath<DatadogConfigurationOptions>(ReservedAssetPath).Env);

            Resources.UnloadAsset(reloadedSettings);
            reloadedSettings = AssetDatabase.LoadAssetAtPath<DatadogConfigurationOptions>(SettingsPath);
            Assert.AreEqual(assignedAssetPath, AssetDatabase.GetAssetPath(reloadedSettings.ConfigurationScript));
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            if (!SessionState.GetBool(OwnsFolderKey, false))
            {
                yield break;
            }

            var compiledScript = AssetDatabase.LoadAssetAtPath<MonoScript>(ScriptPath) != null;
            SessionState.EraseBool(OwnsFolderKey);
            SessionState.EraseString(ConfigurationGuidKey);
            SessionState.EraseString(DatadogConfigurationScriptCreator.PendingCreationKey);
            Selection.activeObject = null;
            AssetDatabase.DeleteAsset(Folder);
            if (compiledScript)
            {
                yield return new RecompileScripts();
            }
        }
    }
}
