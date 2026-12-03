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
        private const string ClassName = "GeneratedDatadogConfigurationForEditorTest";
        private const string ScriptPath = Folder + "/" + ClassName + ".cs";
        private const string SettingsPath = Folder + "/DatadogSettings.asset";
        private const string ReservedAssetPath = Folder + "/" + ClassName + ".asset";
        private const string OwnsFolderKey = "Datadog.ConfigurationScriptCreatorTests.OwnsFolder";

        [UnityTest]
        public IEnumerator CreatesCompilesAndAssignsAssetWithoutOverwritingExistingFiles()
        {
            Assert.IsFalse(Directory.Exists(Folder), "The temporary test folder must not already exist.");
            AssetDatabase.CreateFolder("Assets", Path.GetFileName(Folder));
            SessionState.SetBool(OwnsFolderKey, true);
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
        }

        private static void VerifyCreatedAsset()
        {
            var reloadedSettings = AssetDatabase.LoadAssetAtPath<DatadogConfigurationOptions>(SettingsPath);
            Assert.IsNotNull(reloadedSettings);
            Assert.IsNotNull(reloadedSettings.ConfigurationScript);
            Assert.AreEqual(ClassName, reloadedSettings.ConfigurationScript.GetType().Name);
            var assignedAssetPath = AssetDatabase.GetAssetPath(reloadedSettings.ConfigurationScript);
            Assert.AreEqual(Folder, Path.GetDirectoryName(assignedAssetPath));
            Assert.AreNotEqual(ReservedAssetPath, assignedAssetPath);
            Assert.AreEqual("preserve-existing-asset", AssetDatabase.LoadAssetAtPath<DatadogConfigurationOptions>(ReservedAssetPath).Env);

            Resources.UnloadAsset(reloadedSettings);
            reloadedSettings = AssetDatabase.LoadAssetAtPath<DatadogConfigurationOptions>(SettingsPath);
            Assert.AreEqual(assignedAssetPath, AssetDatabase.GetAssetPath(reloadedSettings.ConfigurationScript));

            var source = File.ReadAllText(ScriptPath);
            Assert.Throws<IOException>(() => DatadogConfigurationScriptCreator.Create(reloadedSettings, ScriptPath));
            Assert.AreEqual(source, File.ReadAllText(ScriptPath));
            Assert.IsFalse(DatadogConfigurationScriptCreator.HasPendingCreation);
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
