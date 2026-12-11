// Unless explicitly stated otherwise all files in this repository are licensed under the Apache License Version 2.0.
// This product includes software developed at Datadog (https://www.datadoghq.com/).
// Copyright 2026-Present Datadog, Inc.

using System;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;

public static class BuildFlagsProbe
{
    public static void Build()
    {
        var target = NamedBuildTarget.Standalone;
        PlayerSettings.SetScriptingBackend(target,
            Environment.GetEnvironmentVariable("FLAGS_PROBE_BACKEND") == "il2cpp"
                ? ScriptingImplementation.IL2CPP : ScriptingImplementation.Mono2x);
        var stripping = Environment.GetEnvironmentVariable("FLAGS_PROBE_STRIPPING");
        PlayerSettings.SetManagedStrippingLevel(target, stripping == "disabled"
            ? ManagedStrippingLevel.Disabled : ManagedStrippingLevel.High);
        PlayerSettings.insecureHttpOption = InsecureHttpOption.AlwaysAllowed;
        PlayerSettings.runInBackground = true;
        EditorUserBuildSettings.standaloneBuildSubtarget = StandaloneBuildSubtarget.Player;
        PlayerSettings.SetArchitecture(BuildTargetGroup.Standalone, 1);
        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene);
        EditorSceneManager.SaveScene(scene, "Assets/Probe.unity");
        var result = BuildPipeline.BuildPlayer(new BuildPlayerOptions
        {
            scenes = new[] { "Assets/Probe.unity" },
            locationPathName = Environment.GetEnvironmentVariable("FLAGS_PROBE_BUILD"),
            target = BuildTarget.StandaloneOSX,
            options = BuildOptions.None,
        });
        if (result.summary.result != BuildResult.Succeeded)
            throw new Exception("Flags probe build failed: " + result.summary.result);
    }
}
