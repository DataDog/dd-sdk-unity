// Unless explicitly stated otherwise all files in this repository are licensed under the Apache License Version 2.0.
// This product includes software developed at Datadog (https://www.datadoghq.com/).
// Copyright 2023-Present Datadog, Inc.

using System;
using System.IO;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Datadog.Unity.Editor.Tests
{
    public class DatadogConfigurationOptionsTests
    {
        private string _assetPath;

        [SetUp]
        public void SetUp()
        {
            _assetPath = Path.Combine("Assets", Guid.NewGuid().ToString(), "DatadogSettings.asset");
        }

        [TearDown]
        public void TearDown()
        {
            AssetDatabase.DeleteAsset(Path.GetDirectoryName(_assetPath));
        }

        [Test]
        public void GetOrCreateCreatesAssetCreatesAsset()
        {
            Assert.IsFalse(File.Exists(_assetPath));

            DatadogSettingsAssetUtility.GetOrCreate(_assetPath);

            Assert.IsTrue(File.Exists(_assetPath));
        }

        [Test]
        public void GetOrCreateCreatesAssetCreatesOptionsWithProperDefaults()
        {
            Assert.IsFalse(File.Exists(_assetPath));

            var options = DatadogSettingsAssetUtility.GetOrCreate(_assetPath);

            // Base Config
            Assert.IsTrue(options.Enabled);
            Assert.IsTrue(options.AutomaticallyInitialize);
            Assert.IsNull(options.ConfigurationScript);
            Assert.AreEqual(options.SdkVerbosity, CoreLoggerLevel.Warn);
            Assert.IsFalse(options.OutputSymbols);
            Assert.IsTrue(options.PerformNativeStackMapping);
            Assert.IsEmpty(options.ClientToken);
            Assert.IsEmpty(options.Env);
            Assert.IsEmpty(options.ServiceName);
            Assert.AreEqual(DatadogSite.Us1, options.Site);
            Assert.IsEmpty(options.CustomEndpoint);
            Assert.AreEqual(BatchSize.Medium, options.BatchSize);
            Assert.AreEqual(UploadFrequency.Average, options.UploadFrequency);
            Assert.AreEqual(BatchProcessingLevel.Medium, options.BatchProcessingLevel);
            Assert.IsTrue(options.CrashReportingEnabled);

            // Logging
            Assert.IsFalse(options.ForwardUnityLogs);
            Assert.AreEqual(LogType.Log, options.RemoteLogThreshold);

            // RUM
            Assert.IsFalse(options.RumEnabled);
            Assert.IsEmpty(options.RumApplicationId);
            Assert.IsTrue(options.AutomaticSceneTracking);
            Assert.AreEqual(VitalsUpdateFrequency.Average, options.VitalsUpdateFrequency);
            Assert.AreEqual(100.0f, options.SessionSampleRate);
            Assert.AreEqual(100.0f, options.TraceSampleRate);
            Assert.AreEqual(TraceContextInjection.Sampled, options.TraceContextInjection);
            Assert.AreEqual(20.0f, options.TelemetrySampleRate);
            Assert.AreEqual(NonFatalAnrDetectionOption.Disabled, options.TrackNonFatalAnrs);
            Assert.AreEqual(false, options.TrackNonFatalAppHangs);
            Assert.AreEqual(0.25f, options.NonFatalAppHangThreshold);
            Assert.IsFalse(options.EnableTimeseries);
            Assert.AreEqual(TimeseriesTypes.Default, options.TimeseriesTypes);
            Assert.AreEqual(TrackResourceHeadersMode.Disabled, options.TrackResourceHeaders);
            Assert.IsEmpty(options.CustomResourceHeaders);
            Assert.IsFalse(options.IncludeDefaultHeaders);
        }

        [Test]
        public void SettingsAssetWithLegacyAssemblyNamePreservesSerializedValues()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_assetPath));
            File.WriteAllText(_assetPath, @"%YAML 1.1
%TAG !u! tag:unity3d.com,2011:
--- !u!114 &11400000
MonoBehaviour:
  m_ObjectHideFlags: 0
  m_CorrespondingSourceObject: {fileID: 0}
  m_PrefabInstance: {fileID: 0}
  m_PrefabAsset: {fileID: 0}
  m_GameObject: {fileID: 0}
  m_Enabled: 1
  m_EditorHideFlags: 0
  m_Script: {fileID: 11500000, guid: 31528199819cf497cbec19aabbb133a1, type: 3}
  m_Name: DatadogSettings
  m_EditorClassIdentifier: com.datadog.unity::Datadog.Unity.DatadogConfigurationOptions
  Enabled: 1
  ClientToken: legacy-token
  Env: legacy-environment
  Site: 5
  BatchSize: 0
  SessionSampleRate: 17
");
            AssetDatabase.ImportAsset(_assetPath, ImportAssetOptions.ForceSynchronousImport);

            var options = AssetDatabase.LoadAssetAtPath<DatadogConfigurationOptions>(_assetPath);

            Assert.IsNotNull(options);
            Assert.AreEqual("legacy-token", options.ClientToken);
            Assert.AreEqual("legacy-environment", options.Env);
            Assert.AreEqual(DatadogSite.Ap1, options.Site);
            Assert.AreEqual(BatchSize.Small, options.BatchSize);
            Assert.AreEqual(17, options.SessionSampleRate);
        }

        [Test]
        public void ExistingAssetWithoutAutomaticInitializationFieldDefaultsToEnabled()
        {
            var options = DatadogSettingsAssetUtility.GetOrCreate(_assetPath);
            options.AutomaticallyInitialize = false;
            EditorUtility.SetDirty(options);
            AssetDatabase.SaveAssets();
            var yaml = File.ReadAllText(_assetPath);
            yaml = System.Text.RegularExpressions.Regex.Replace(yaml, @"(?m)^  AutomaticallyInitialize:.*\r?\n", "");
            File.WriteAllText(_assetPath, yaml);
            Resources.UnloadAsset(options);
            AssetDatabase.ImportAsset(_assetPath, ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);

            Assert.IsTrue(AssetDatabase.LoadAssetAtPath<DatadogConfigurationOptions>(_assetPath).AutomaticallyInitialize);
        }
    }
}
