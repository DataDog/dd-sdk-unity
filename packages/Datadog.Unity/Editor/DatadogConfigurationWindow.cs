// Unless explicitly stated otherwise all files in this repository are licensed under the Apache License Version 2.0.
// This product includes software developed at Datadog (https://www.datadoghq.com/).
// Copyright 2023-Present Datadog, Inc.

using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace Datadog.Unity.Editor
{
    internal class DatadogConfigurationWindow : SettingsProvider
    {
        private static readonly string[] InitializationChoices = { "Enabled", "Disabled" };

        private bool _showAdvancedOptions;
        private DatadogConfigurationOptions _options;
        private SerializedObject _serializedOptions;
        private SerializedProperty _automaticallyInitialize;
        private SerializedProperty _configurationScript;

        public DatadogConfigurationWindow(string path, SettingsScope scopes, IEnumerable<string> keywords = null)
            : base(path, scopes, keywords)
        {
        }

        [SettingsProvider]
        public static SettingsProvider CreateCustomSettingsProvider()
        {
            var provider = new DatadogConfigurationWindow("Project/Datadog", SettingsScope.Project, new string[] { "Datadog" });
            return provider;
        }

        /// <inheritdoc/>
        public override void OnActivate(string searchContext, VisualElement rootElement)
        {
            _options = DatadogSettingsAssetUtility.GetOrCreate();
            _serializedOptions = new SerializedObject(_options);
            _automaticallyInitialize = _serializedOptions.FindProperty(nameof(_options.AutomaticallyInitialize));
            _configurationScript = _serializedOptions.FindProperty(nameof(_options.ConfigurationScript));
        }

        public override void OnGUI(string searchContext)
        {
            EditorGUILayout.Space();
            GUILayout.Label("SDK Options", EditorStyles.boldLabel);

            _options.Enabled = EditorGUILayout.ToggleLeft(
                new GUIContent("Enable Datadog", DatadogHelpStrings.EnabledTooltip),
                _options.Enabled);
            _serializedOptions.Update();
            _automaticallyInitialize.boolValue = EditorGUILayout.Popup(
                new GUIContent("Automatically Initialize", "Disable to call DatadogSdk.Initialize after obtaining runtime settings."),
                _automaticallyInitialize.boolValue ? 0 : 1, InitializationChoices) == 0;
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.PropertyField(_configurationScript,
                new GUIContent("Configuration Asset", "An optional asset whose Configure method runs before SDK initialization."));
            bool createConfiguration;
            using (new EditorGUI.DisabledScope(EditorApplication.isCompiling || EditorApplication.isUpdating ||
                       DatadogConfigurationScriptCreator.HasPendingCreation))
            {
                createConfiguration = GUILayout.Button(
                    new GUIContent("New", "Create a configuration script and assign its asset."), GUILayout.Width(45));
            }
            EditorGUILayout.EndHorizontal();
            _serializedOptions.ApplyModifiedProperties();
            if (createConfiguration)
            {
                DatadogConfigurationScriptCreator.ShowCreateDialog(_options);
                GUIUtility.ExitGUI();
            }

            _options.OutputSymbols = EditorGUILayout.ToggleLeft(
                new GUIContent(
                    "Output Symbol Files",
                    DatadogHelpStrings.OutputSymbolsTooltip),
                _options.OutputSymbols);
            EditorGUI.BeginDisabledGroup(!_options.OutputSymbols);
            _options.PerformNativeStackMapping = EditorGUILayout.ToggleLeft(
                new GUIContent("Perform Native Stack Mapping", DatadogHelpStrings.PerformNativeStackMappingTooltip),
                _options.PerformNativeStackMapping);
            EditorGUI.EndDisabledGroup();

            _options.ClientToken = EditorGUILayout.TextField(new GUIContent("Client Token", DatadogHelpStrings.ClientTokenTooltip), _options.ClientToken);
            _options.Env = EditorGUILayout.TextField(new GUIContent("Env", DatadogHelpStrings.EnvTooltip), _options.Env);
            _options.ServiceName = EditorGUILayout.TextField(new GUIContent("Service Name", DatadogHelpStrings.ServiceNameTooltip), _options.ServiceName);
            _options.Site = (DatadogSite)EditorGUILayout.EnumPopup(new GUIContent("Datadog Site", DatadogHelpStrings.SiteTooltip), _options.Site);
            _options.BatchSize = (BatchSize)EditorGUILayout.EnumPopup(new GUIContent("Batch Size", DatadogHelpStrings.BatchSizeTooltip), _options.BatchSize);
            _options.UploadFrequency = (UploadFrequency)EditorGUILayout.EnumPopup(
                new GUIContent("Upload Frequency", DatadogHelpStrings.UploadFrequencyTooltip), _options.UploadFrequency);
            _options.BatchProcessingLevel = (BatchProcessingLevel)EditorGUILayout.EnumPopup(
                new GUIContent("Batch Processing Level", DatadogHelpStrings.BatchProcessingLevelTooltip), _options.BatchProcessingLevel);
            _options.CrashReportingEnabled = EditorGUILayout.ToggleLeft(
                new GUIContent("Enable Crash Reporting", DatadogHelpStrings.CrashReportingEnabledTooltip),
                _options.CrashReportingEnabled);

            EditorGUILayout.Space();
            GUILayout.Label("Logging", EditorStyles.boldLabel);
            _options.ForwardUnityLogs = EditorGUILayout.ToggleLeft(
                new GUIContent("Forward Unity Logs", DatadogHelpStrings.ForwardUnityLogsTooltip),
                _options.ForwardUnityLogs);
            _options.RemoteLogThreshold = (LogType)EditorGUILayout.EnumPopup(
                new GUIContent("Remote Log Threshold", DatadogHelpStrings.RemoteLogThresholdTooltip), _options.RemoteLogThreshold);

            EditorGUILayout.Space();
            GUILayout.Label("RUM Options", EditorStyles.boldLabel);
            _options.RumEnabled = EditorGUILayout.ToggleLeft(
                new GUIContent("Enable RUM", DatadogHelpStrings.EnableRumTooltip),
                _options.RumEnabled);
            EditorGUI.BeginDisabledGroup(!_options.RumEnabled);
            _options.RumApplicationId = EditorGUILayout.TextField(
                new GUIContent("RUM Application Id",DatadogHelpStrings.RUMApplicationIdTooltip), _options.RumApplicationId);
            _options.AutomaticSceneTracking = EditorGUILayout.ToggleLeft(
                new GUIContent("Enable Automatic Scene Tracking", DatadogHelpStrings.EnableSceneTrackingTooltip),
                _options.AutomaticSceneTracking);
            _options.SessionSampleRate = EditorGUILayout.FloatField(
                new GUIContent("Session Sample Rate", DatadogHelpStrings.SessionSampleRateTooltip),
                _options.SessionSampleRate);
            _options.SessionSampleRate = Math.Clamp(_options.SessionSampleRate, 0.0f, 100.0f);
            _options.TraceSampleRate = EditorGUILayout.FloatField(
                new GUIContent("Trace Sample Rate", DatadogHelpStrings.TraceSampleRateTooltip),
                _options.TraceSampleRate);
            _options.VitalsUpdateFrequency = (VitalsUpdateFrequency)EditorGUILayout.EnumPopup(
                new GUIContent("Vitals Update Frequency", DatadogHelpStrings.VitalsUpdateFrequencyTooltip),
                _options.VitalsUpdateFrequency);
            _options.TraceContextInjection = (TraceContextInjection)EditorGUILayout.EnumPopup(
                new GUIContent("Trace Context Injection", DatadogHelpStrings.TraceContextInjectionTooltip),
                _options.TraceContextInjection);
            _options.TraceSampleRate = Math.Clamp(_options.TraceSampleRate, 0.0f, 100.0f);
            _options.TrackNonFatalAnrs = (NonFatalAnrDetectionOption)EditorGUILayout.EnumPopup(
                new GUIContent("Track Non-Fatal ANRs", DatadogHelpStrings.TrackNonFatalAnrsTooltip),
                _options.TrackNonFatalAnrs);
            EditorGUILayout.BeginHorizontal();
            _options.TrackNonFatalAppHangs = EditorGUILayout.ToggleLeft(
                new GUIContent("Track Non-Fatal App Hangs", DatadogHelpStrings.TrackNonFatalAppHangsTooltip),
                _options.TrackNonFatalAppHangs);
            EditorGUI.BeginDisabledGroup(!_options.TrackNonFatalAppHangs);
            _options.NonFatalAppHangThreshold = EditorGUILayout.FloatField(
                new GUIContent("Threshold", DatadogHelpStrings.NonFatalAppHangThresholdTooltip),
                _options.NonFatalAppHangThreshold);
            EditorGUI.EndDisabledGroup();
            GUILayout.FlexibleSpace();
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.BeginHorizontal();
            _options.EnableTimeseries = EditorGUILayout.ToggleLeft(
                new GUIContent("Enable Timeseries (Experimental)", DatadogHelpStrings.EnableTimeseriesTooltip),
                _options.EnableTimeseries);
            EditorGUI.BeginDisabledGroup(!_options.EnableTimeseries);
            _options.TimeseriesTypes = (TimeseriesTypes)EditorGUILayout.EnumFlagsField(
                new GUIContent("Collect Types", DatadogHelpStrings.TimeseriesTypesTooltip),
                _options.TimeseriesTypes);
            EditorGUI.EndDisabledGroup();
            GUILayout.FlexibleSpace();
            EditorGUILayout.EndHorizontal();

            GUILayout.Space(12.0f);

            GUILayout.Label(new GUIContent("First Party Hosts", DatadogHelpStrings.FirstPartyHostsTooltip), EditorStyles.boldLabel);
            int toRemove = -1;
            for (int i = 0; i < _options.FirstPartyHosts.Count; ++i)
            {
                EditorGUILayout.BeginHorizontal();
                var hostOption = _options.FirstPartyHosts[i];
                hostOption.Host = EditorGUILayout.TextField(hostOption.Host);
                hostOption.TracingHeaderType = (TracingHeaderType)EditorGUILayout.EnumFlagsField(hostOption.TracingHeaderType);
                if (GUILayout.Button("X", GUILayout.ExpandWidth(false)))
                {
                    toRemove = i;
                }

                EditorGUILayout.EndHorizontal();
            }

            if (toRemove >= 0)
            {
                _options.FirstPartyHosts.RemoveAt(toRemove);
            }

            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("Add Host", GUILayout.ExpandWidth(false)))
            {
                _options.FirstPartyHosts.Add(new FirstPartyHostOption());
            }

            EditorGUILayout.EndHorizontal();

            GUILayout.Space(12.0f);

            _options.TrackResourceHeaders = (TrackResourceHeadersMode)EditorGUILayout.EnumPopup(
                new GUIContent("Track Resource Headers", DatadogHelpStrings.TrackResourceHeadersTooltip),
                _options.TrackResourceHeaders);
            if (_options.TrackResourceHeaders == TrackResourceHeadersMode.Custom)
            {
                _options.IncludeDefaultHeaders = EditorGUILayout.Toggle(
                    new GUIContent("Include Default Headers", DatadogHelpStrings.IncludeDefaultHeadersTooltip),
                    _options.IncludeDefaultHeaders);
                GUILayout.Label(new GUIContent("Custom Resource Headers", DatadogHelpStrings.CustomResourceHeadersTooltip), EditorStyles.boldLabel);
                int headerToRemove = -1;
                for (int i = 0; i < _options.CustomResourceHeaders.Count; ++i)
                {
                    EditorGUILayout.BeginHorizontal();
                    _options.CustomResourceHeaders[i] = EditorGUILayout.TextField(_options.CustomResourceHeaders[i]);
                    if (GUILayout.Button("X", GUILayout.ExpandWidth(false)))
                    {
                        headerToRemove = i;
                    }

                    EditorGUILayout.EndHorizontal();
                }

                if (headerToRemove >= 0)
                {
                    _options.CustomResourceHeaders.RemoveAt(headerToRemove);
                }

                EditorGUILayout.BeginHorizontal();
                if (GUILayout.Button("Add Header", GUILayout.ExpandWidth(false)))
                {
                    _options.CustomResourceHeaders.Add(string.Empty);
                }

                EditorGUILayout.EndHorizontal();
            }

            EditorGUI.EndDisabledGroup();

            EditorGUILayout.Space();
            _showAdvancedOptions = EditorGUILayout.BeginFoldoutHeaderGroup(_showAdvancedOptions, "Advanced Options");
            if (_showAdvancedOptions)
            {
                _options.CustomEndpoint = EditorGUILayout.TextField(
                    new GUIContent("Custom Endpoint", DatadogHelpStrings.CustomEndpointTooltip), _options.CustomEndpoint);
                _options.SdkVerbosity = (CoreLoggerLevel)EditorGUILayout.EnumPopup(
                    new GUIContent("SDK Verbosity", DatadogHelpStrings.SdkVerbosityTooltip), _options.SdkVerbosity);
                _options.TelemetrySampleRate = EditorGUILayout.FloatField(
                    new GUIContent("Telemetry Sample Rate", DatadogHelpStrings.TelemetrySampleRateTooltip), _options.TelemetrySampleRate);
                _options.TelemetrySampleRate = Math.Clamp(_options.TelemetrySampleRate, 0.0f, 100.0f);
            }

            EditorGUILayout.EndFoldoutHeaderGroup();
        }

        public override void OnDeactivate()
        {
            if (_options != null)
            {
                EditorUtility.SetDirty(_options);
                AssetDatabase.SaveAssets();
            }
        }
    }
}
