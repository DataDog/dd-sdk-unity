// Unless explicitly stated otherwise all files in this repository are licensed under the Apache License Version 2.0.
// This product includes software developed at Datadog (https://www.datadoghq.com/).
// Copyright 2023-Present Datadog, Inc.
#if UNITY_IOS
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.iOS.Xcode;
using UnityEngine;

namespace Datadog.Unity.Editor.iOS
{
    internal class PostBuildProcess : IPostprocessBuildWithReport
    {
        private const string DatadogBlockStart = "// > Datadog Generated Block";
        private const string DatadogBlockEnd = "// < End Datadog Generated Block";

        public int callbackOrder => 1;

        public void OnPostprocessBuild(BuildReport report)
        {
            var target = report.summary.platform;
            if (target != BuildTarget.iOS)
            {
                return;
            }

            var pathToProject = report.summary.outputPath;
            Debug.Log("DatadogBuild: OnPostProcessBuild");

            try
            {
                string projectPath = PBXProject.GetPBXProjectPath(pathToProject);
                var pbxProject = new PBXProject();
                pbxProject.ReadFromFile(projectPath);

                var mainTarget = pbxProject.GetUnityMainTargetGuid();
                var frameworkTarget = pbxProject.GetUnityFrameworkTargetGuid();

                RemoveLegacyInitialization(pbxProject, pathToProject);
                var datadogOptions = DatadogConfigurationOptionsExtensions.GetOrCreate();
                var swiftVersion = pbxProject.GetBuildPropertyForAnyConfig(mainTarget, "SWIFT_VERSION");
                if (string.IsNullOrEmpty(swiftVersion))
                {
                    pbxProject.AddBuildProperty(mainTarget, "SWIFT_VERSION", "5");
                }

                if (datadogOptions.Enabled && datadogOptions.OutputSymbols)
                {
                    AddSymbolGenAndCopyToProject(pbxProject, SymbolAssemblyBuildProcess.IosDatadogSymbolsDir);
                }

                // disable embed swift libs - prevents "UnityFramework.framework contains disallowed file 'Frameworks'."
                pbxProject.SetBuildProperty(frameworkTarget, "ALWAYS_EMBED_SWIFT_STANDARD_LIBRARIES", "NO");

                var projectInString = pbxProject.WriteToString();

                // Remove Bitcode. It's deprecated by Apple and Datadog doesn't support it.
                projectInString = projectInString.Replace("ENABLE_BITCODE = YES;", "ENABLE_BITCODE = NO;");

                File.WriteAllText(projectPath, projectInString);
            }
            catch (Exception e)
            {
                Debug.Log($"DatadogBuild: OnPostProcessBuild Failed: {e}");
            }
        }

        internal static void RemoveLegacyInitialization(PBXProject project, string pathToProject)
        {
            const string InitializationFile = "MainApp/DatadogInitialization.swift";
            var fileGuid = project.FindFileGuidByProjectPath(InitializationFile);
            if (!string.IsNullOrEmpty(fileGuid))
            {
                project.RemoveFileFromBuild(project.GetUnityFrameworkTargetGuid(), fileGuid);
                project.RemoveFile(fileGuid);
            }

            var initializationPath = Path.Combine(pathToProject, InitializationFile);
            if (File.Exists(initializationPath))
            {
                File.Delete(initializationPath);
            }

            var controllerPath = Path.Combine(pathToProject, "Classes/UnityAppController.mm");
            if (File.Exists(controllerPath))
            {
                File.WriteAllLines(controllerPath, RemoveDatadogBlocks(new List<string>(File.ReadAllLines(controllerPath))));
            }
        }

        internal static void AddSymbolGenAndCopyToProject(PBXProject pbxProject, string targetDir)
        {
            const string CopyPhaseName = "Copy dSYMs for Datadog";

            var mainTarget = pbxProject.GetUnityMainTargetGuid();
            var frameworkTarget = pbxProject.GetUnityFrameworkTargetGuid();

            pbxProject.SetBuildProperty(mainTarget, "DEBUG_INFORMATION_FORMAT", "dwarf-with-dsym");
            pbxProject.SetBuildProperty(frameworkTarget, "DEBUG_INFORMATION_FORMAT", "dwarf-with-dsym");

            var buildPhases = pbxProject.GetAllBuildPhasesForTarget(mainTarget);
            if (buildPhases.Any(buildPhase => pbxProject.GetBuildPhaseName(buildPhase) == CopyPhaseName))
            {
                return;
            }

            var copyDsymScript = new StringBuilder(@$"
cd ""$BUILT_PRODUCTS_DIR""
find . -type d -name '*.dSYM' -exec cp -r '{{}}' ""$PROJECT_DIR/{SymbolAssemblyBuildProcess.IosDatadogSymbolsDir}/"" ';'
");

            pbxProject.AddShellScriptBuildPhase(mainTarget, CopyPhaseName, "/bin/bash", copyDsymScript.ToString());
        }

        internal static List<string> RemoveDatadogBlocks(List<string> lines)
        {
            var newLines = new List<string>();
            bool inDatadogBlock = false;
            foreach (var line in lines)
            {
                if (line.Trim() == DatadogBlockStart)
                {
                    inDatadogBlock = true;
                }

                if (!inDatadogBlock)
                {
                    newLines.Add(line);
                }

                if (line.Trim() == DatadogBlockEnd)
                {
                    inDatadogBlock = false;
                }
            }

            return newLines;
        }
    }
}
#endif
