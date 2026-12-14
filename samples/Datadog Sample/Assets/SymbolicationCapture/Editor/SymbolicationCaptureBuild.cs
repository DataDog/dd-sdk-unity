// Unless explicitly stated otherwise all files in this repository are licensed under the Apache License Version 2.0.
// This product includes software developed at Datadog (https://www.datadoghq.com/).
// Copyright 2026-Present Datadog, Inc.

using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Security.Cryptography;
using System.Text;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Datadog.Unity.SymbolicationCapture.Editor
{
    public static class SymbolicationCaptureBuild
    {
        private const string ScenePath = "Assets/SymbolicationCapture/GeneratedProbe.unity";

        public static void Build()
        {
            if (!Application.isBatchMode)
            {
                throw new BuildFailedException("The capture builder requires an owned batch-mode Editor process.");
            }

            var specPath = Environment.GetEnvironmentVariable("DD_UNITY_CAPTURE_BUILD_SPEC");
            if (string.IsNullOrEmpty(specPath))
            {
                throw new BuildFailedException("Set DD_UNITY_CAPTURE_BUILD_SPEC to an absolute JSON specification path.");
            }

            var spec = new BuildSpec();
            JsonUtility.FromJsonOverwrite(File.ReadAllText(specPath), spec);
            if (spec == null || string.IsNullOrEmpty(spec.captureId) || !Path.IsPathRooted(spec.outputPath ?? ""))
            {
                throw new BuildFailedException("Build spec requires captureId and an absolute outputPath.");
            }

            if (!Enum.TryParse(spec.backend, out ScriptingImplementation backend)
                || (spec.backend != "Mono2x" && spec.backend != "CoreCLR" && spec.backend != "IL2CPP"))
            {
                throw new BuildFailedException("Requested scripting backend is unavailable in this Editor: " + spec.backend);
            }

            if (!Enum.TryParse(spec.target, out BuildTarget target)
                || (target != BuildTarget.StandaloneOSX && target != BuildTarget.StandaloneLinux64
                    && target != BuildTarget.iOS && target != BuildTarget.WebGL))
            {
                throw new BuildFailedException("The capture builder supports macOS, Linux, iOS Simulator and WebGL.");
            }

            if (EditorUserBuildSettings.activeBuildTarget != target)
            {
                throw new BuildFailedException("Start this Editor with -buildTarget " + spec.target + ".");
            }

            if (File.Exists(spec.outputPath) || Directory.Exists(spec.outputPath) || File.Exists(ScenePath))
            {
                throw new BuildFailedException("Use fresh output and generated-scene paths; existing files will not be overwritten.");
            }

            var captureSourceDirectory = Path.GetFullPath("Assets/SymbolicationCapture");
            var outputPath = Path.GetFullPath(spec.outputPath);
            if (outputPath.Equals(captureSourceDirectory, StringComparison.OrdinalIgnoreCase)
                || outputPath.StartsWith(captureSourceDirectory + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            {
                throw new BuildFailedException("Build output must be outside the capture source directory.");
            }

            if ((target == BuildTarget.StandaloneOSX && spec.architecture != "ARM64")
                || (target == BuildTarget.StandaloneLinux64 && spec.architecture != "x86_64")
                || (target == BuildTarget.iOS && (spec.architecture != "ARM64" || backend != ScriptingImplementation.IL2CPP
                    || spec.iosSdk != "SimulatorSDK"))
                || (target == BuildTarget.WebGL && (spec.architecture != "Wasm32" || backend != ScriptingImplementation.IL2CPP)))
            {
                throw new BuildFailedException("Capture requires macOS ARM64, Linux x86_64, iOS Simulator IL2CPP ARM64, or WebGL IL2CPP Wasm32.");
            }

            if (!Uri.TryCreate(spec.endpoint, UriKind.Absolute, out var endpoint) || !endpoint.IsLoopback
                || (endpoint.Scheme != "http" && endpoint.Scheme != "https") || !string.IsNullOrEmpty(endpoint.UserInfo))
            {
                throw new BuildFailedException("Capture endpoint must be an explicit loopback mock-server HTTP(S) URL.");
            }

            var evidenceDirectory = Path.GetDirectoryName(spec.outputPath);
            Directory.CreateDirectory(evidenceDirectory);
            var evidencePath = Path.Combine(evidenceDirectory, "build-evidence.json");
            if (File.Exists(evidencePath))
            {
                throw new BuildFailedException("Use a fresh evidence directory for each build.");
            }

            var namedTarget = NamedBuildTarget.FromBuildTargetGroup(BuildPipeline.GetBuildTargetGroup(target));
            var oldBackend = PlayerSettings.GetScriptingBackend(namedTarget);
            var oldApiCompatibility = PlayerSettings.GetApiCompatibilityLevel(namedTarget);
            var oldManagedStripping = PlayerSettings.GetManagedStrippingLevel(namedTarget);
            var oldDevelopment = EditorUserBuildSettings.development;
            var oldDebugging = EditorUserBuildSettings.allowDebugging;
            var oldProfiler = EditorUserBuildSettings.connectProfiler;
            var oldArchitecture = EditorUserBuildSettings.GetPlatformSettings("OSXUniversal", "Architecture");
            var oldIl2CppArgs = PlayerSettings.GetAdditionalIl2CppArgs();
            var oldIosSdk = PlayerSettings.iOS.sdkVersion;
            var oldIosArchitecture = PlayerSettings.iOS.simulatorSdkArchitecture;
            var oldInsecureHttp = PlayerSettings.insecureHttpOption;
            var oldBundleIdentifier = PlayerSettings.GetApplicationIdentifier(namedTarget);
            var oldCompanyName = PlayerSettings.companyName;
            var oldProductName = PlayerSettings.productName;
            var oldWebTemplate = PlayerSettings.WebGL.template;
            var oldWebCompression = PlayerSettings.WebGL.compressionFormat;
            var oldWebExceptions = PlayerSettings.WebGL.exceptionSupport;
            var oldWebDebugSymbols = PlayerSettings.WebGL.debugSymbolMode;
            var oldWebDecompressionFallback = PlayerSettings.WebGL.decompressionFallback;
            var oldStackTraces = new Dictionary<LogType, StackTraceLogType>();
            foreach (var logType in new[] { LogType.Exception, LogType.Error, LogType.Assert })
            {
                oldStackTraces[logType] = PlayerSettings.GetStackTraceLogType(logType);
            }
            var sceneSetup = EditorSceneManager.GetSceneManagerSetup();
            var settingsPath = DatadogConfigurationOptions.DefaultDatadogSettingsPath;
            var settingsBytes = File.Exists(settingsPath) ? File.ReadAllBytes(settingsPath) : null;
            var settingsMeta = File.Exists(settingsPath + ".meta") ? File.ReadAllBytes(settingsPath + ".meta") : null;
            var projectSettingsPath = "ProjectSettings/ProjectSettings.asset";
            var projectSettingsBytes = File.ReadAllBytes(projectSettingsPath);
            var evidence = new BuildEvidence
            {
                spec = spec,
                unityVersion = Application.unityVersion,
                editorPath = EditorApplication.applicationPath,
                sourceRevision = Environment.GetEnvironmentVariable("DD_UNITY_CAPTURE_REVISION") ?? "unrecorded",
                startedAtUtc = DateTime.UtcNow.ToString("O"),
                baselineDirectory = Path.Combine(evidenceDirectory, "baseline-settings"),
            };
            Directory.CreateDirectory(evidence.baselineDirectory);
            BackupFile(projectSettingsPath, "ProjectSettings.asset", evidence);
            BackupFile(settingsPath, "DatadogSettings.asset", evidence);
            BackupFile(settingsPath + ".meta", "DatadogSettings.asset.meta", evidence);
            BackupFile("Library/EditorUserBuildSettings.asset", "EditorUserBuildSettings.asset", evidence);
            var baselineSettings = new BaselineSettings
            {
                backend = oldBackend.ToString(),
                development = oldDevelopment,
                allowDebugging = oldDebugging,
                connectProfiler = oldProfiler,
                osxArchitecture = oldArchitecture,
                iosSdk = oldIosSdk.ToString(),
                iosArchitecture = oldIosArchitecture.ToString(),
                insecureHttp = oldInsecureHttp.ToString(),
                bundleIdentifier = oldBundleIdentifier,
                companyName = oldCompanyName,
                productName = oldProductName,
                additionalIl2CppArguments = oldIl2CppArgs,
                webTemplate = oldWebTemplate,
                webCompression = oldWebCompression.ToString(),
                webExceptions = oldWebExceptions.ToString(),
                webDebugSymbols = oldWebDebugSymbols.ToString(),
                webDecompressionFallback = oldWebDecompressionFallback,
            };
            foreach (var scene in sceneSetup)
            {
                baselineSettings.scenes.Add(new SceneRecord { path = scene.path, loaded = scene.isLoaded, active = scene.isActive });
            }

            foreach (var stackTrace in oldStackTraces)
            {
                baselineSettings.stackTraceSettings.Add(stackTrace.Key + "=" + stackTrace.Value);
            }

            File.WriteAllText(Path.Combine(evidence.baselineDirectory, "effective-settings.json"), JsonUtility.ToJson(baselineSettings, true));
            evidence.status = "baseline_archived";
            File.WriteAllText(evidencePath, JsonUtility.ToJson(evidence, true));
            Exception primaryFailure = null;
            try
            {
                var identitySuffix = CaptureIdentity(spec.captureId);
                PlayerSettings.companyName = "Datadog Symbolication Capture";
                PlayerSettings.productName = "SymbolicationCapture-" + identitySuffix;
                PlayerSettings.SetApplicationIdentifier(namedTarget, "com.datadog.unity.symbolicationcapture.c" + identitySuffix);
                evidence.companyName = PlayerSettings.companyName;
                evidence.productName = PlayerSettings.productName;
                evidence.bundleIdentifier = PlayerSettings.GetApplicationIdentifier(namedTarget);
                EditorUserBuildSettings.development = false;
                EditorUserBuildSettings.allowDebugging = false;
                EditorUserBuildSettings.connectProfiler = false;
                if (target == BuildTarget.StandaloneOSX)
                {
                    EditorUserBuildSettings.SetPlatformSettings("OSXUniversal", "Architecture", spec.architecture);
                }
                if (target == BuildTarget.iOS)
                {
                    PlayerSettings.iOS.sdkVersion = iOSSdkVersion.SimulatorSDK;
                    PlayerSettings.iOS.simulatorSdkArchitecture = AppleMobileArchitectureSimulator.ARM64;
                    PlayerSettings.insecureHttpOption = InsecureHttpOption.AlwaysAllowed;
                    evidence.iosSdk = PlayerSettings.iOS.sdkVersion.ToString();
                    evidence.iosArchitecture = PlayerSettings.iOS.simulatorSdkArchitecture.ToString();
                    evidence.insecureHttp = PlayerSettings.insecureHttpOption.ToString();
                }
                if (target == BuildTarget.WebGL)
                {
                    PlayerSettings.WebGL.template = "PROJECT:Datadog";
                    PlayerSettings.WebGL.compressionFormat = WebGLCompressionFormat.Disabled;
                    PlayerSettings.WebGL.exceptionSupport = WebGLExceptionSupport.FullWithStacktrace;
                    PlayerSettings.WebGL.debugSymbolMode = WebGLDebugSymbolMode.External;
                    PlayerSettings.WebGL.decompressionFallback = false;
                    PlayerSettings.insecureHttpOption = InsecureHttpOption.AlwaysAllowed;
                    evidence.webTemplate = PlayerSettings.WebGL.template;
                    evidence.webCompression = PlayerSettings.WebGL.compressionFormat.ToString();
                    evidence.webExceptions = PlayerSettings.WebGL.exceptionSupport.ToString();
                    evidence.webDebugSymbols = PlayerSettings.WebGL.debugSymbolMode.ToString();
                    evidence.webDecompressionFallback = PlayerSettings.WebGL.decompressionFallback;
                    evidence.insecureHttp = PlayerSettings.insecureHttpOption.ToString();
                }

                PlayerSettings.SetScriptingBackend(namedTarget, backend);
                evidence.effectiveBackend = PlayerSettings.GetScriptingBackend(namedTarget).ToString();
                evidence.managedStrippingLevel = PlayerSettings.GetManagedStrippingLevel(namedTarget).ToString();
                evidence.apiCompatibility = PlayerSettings.GetApiCompatibilityLevel(namedTarget).ToString();
                foreach (var logType in new[] { LogType.Exception, LogType.Error, LogType.Assert })
                {
                    PlayerSettings.SetStackTraceLogType(logType, StackTraceLogType.Full);
                }

                var options = AssetDatabase.LoadAssetAtPath<DatadogConfigurationOptions>(settingsPath);
                if (options == null)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(settingsPath));
                    options = ScriptableObject.CreateInstance<DatadogConfigurationOptions>();
                    AssetDatabase.CreateAsset(options, settingsPath);
                }

                options.Enabled = true;
                options.AutomaticallyInitialize = false;
                options.ConfigurationScript = null;
                options.OutputSymbols = spec.outputSymbols;
                options.PerformNativeStackMapping = true;
                options.ClientToken = "symbolication-capture-test-token";
                options.RumApplicationId = "00000000-0000-4000-8000-000000000001";
                options.CustomEndpoint = spec.endpoint;
                options.RumEnabled = true;
                options.ForwardUnityLogs = true;
                options.CrashReportingEnabled = true;
                EditorUtility.SetDirty(options);
                AssetDatabase.SaveAssets();

                var generatedScene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                SceneManager.SetActiveScene(generatedScene);
                var gameObject = new GameObject("Symbolication Capture Probe");
                SceneManager.MoveGameObjectToScene(gameObject, generatedScene);
                var probe = gameObject.AddComponent<SymbolicationCaptureProbe>();
                probe.BuildBackend = spec.backend;
                probe.BuildCaptureId = spec.captureId;
                probe.BuildSourceRevision = evidence.sourceRevision;
                probe.BuildEndpoint = spec.endpoint;
                probe.BuildMode = spec.mode;
                probe.BuildWaitSeconds = spec.waitSeconds;
                if (!EditorSceneManager.SaveScene(generatedScene, ScenePath))
                {
                    throw new BuildFailedException("Could not save the generated capture scene.");
                }

                evidence.captureSourcePath = Path.Combine(evidenceDirectory, "capture-source");
                CopyCaptureSource(captureSourceDirectory, evidence.captureSourcePath);

                evidence.status = "building";
                File.WriteAllText(evidencePath, JsonUtility.ToJson(evidence, true));
                var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
                {
                    scenes = new[] { ScenePath },
                    target = target,
                    locationPathName = spec.outputPath,
                    options = BuildOptions.DetailedBuildReport,
                });
                evidence.result = report.summary.result.ToString();
                evidence.buildGuid = report.summary.guid.ToString();
                evidence.totalErrors = report.summary.totalErrors;
                evidence.totalWarnings = report.summary.totalWarnings;
                evidence.buildOptions = report.summary.options.ToString();
                evidence.playerPath = report.summary.outputPath;
                evidence.totalBytes = report.summary.totalSize;
                evidence.development = (report.summary.options & BuildOptions.Development) != 0;
                foreach (var file in report.GetFiles())
                {
                    evidence.files.Add(new FileRecord { path = file.path, role = file.role, bytes = file.size });
                }

                foreach (var step in report.steps)
                {
                    foreach (var message in step.messages)
                    {
                        if (message.type == LogType.Error || message.type == LogType.Exception || message.type == LogType.Warning)
                        {
                            evidence.messages.Add(step.name + ": " + message.type + ": " + message.content);
                        }
                    }
                }

                if (File.Exists("Library/LastBuild.buildreport"))
                {
                    File.Copy("Library/LastBuild.buildreport", Path.Combine(evidenceDirectory, "LastBuild.buildreport"));
                }

                PreserveCompilerCandidates(spec, evidenceDirectory, evidence);

                if (report.summary.result != BuildResult.Succeeded)
                {
                    throw new BuildFailedException("Capture player build failed: " + report.summary.result);
                }

                PreserveManagedArtifacts(spec, evidenceDirectory, evidence);
                evidence.generatedOutputDirectories = Directory.GetDirectories(evidenceDirectory);
                evidence.status = "built";
            }
            catch (Exception exception)
            {
                evidence.status = "failed";
                evidence.failure = exception.ToString();
                primaryFailure = exception;
            }
            finally
            {
                Restore(evidence.sceneCleanupErrors, "restore saved scenes or create empty batch scene", () =>
                {
                    if (CanRestoreSavedScenes(sceneSetup))
                    {
                        EditorSceneManager.RestoreSceneManagerSetup(sceneSetup);
                    }
                    else
                    {
                        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                    }

                    evidence.scenesRestored = true;
                });
                if (!evidence.scenesRestored)
                {
                    Restore(evidence.sceneCleanupErrors, "create fallback empty batch scene", () =>
                        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single));
                }

                Restore(evidence.sceneCleanupErrors, "delete generated capture scene", () => AssetDatabase.DeleteAsset(ScenePath));
                Restore(evidence.restorationErrors, "scripting backend", () => PlayerSettings.SetScriptingBackend(namedTarget, oldBackend));
                Restore(evidence.restorationErrors, "API compatibility", () => PlayerSettings.SetApiCompatibilityLevel(namedTarget, oldApiCompatibility));
                Restore(evidence.restorationErrors, "managed stripping", () => PlayerSettings.SetManagedStrippingLevel(namedTarget, oldManagedStripping));
                Restore(evidence.restorationErrors, "IL2CPP arguments", () => PlayerSettings.SetAdditionalIl2CppArgs(oldIl2CppArgs));
                foreach (var oldStackTrace in oldStackTraces)
                {
                    Restore(evidence.restorationErrors, oldStackTrace.Key + " stack trace", () =>
                        PlayerSettings.SetStackTraceLogType(oldStackTrace.Key, oldStackTrace.Value));
                }

                Restore(evidence.restorationErrors, "Development", () => EditorUserBuildSettings.development = oldDevelopment);
                Restore(evidence.restorationErrors, "script debugging", () => EditorUserBuildSettings.allowDebugging = oldDebugging);
                Restore(evidence.restorationErrors, "profiler connection", () => EditorUserBuildSettings.connectProfiler = oldProfiler);
                Restore(evidence.restorationErrors, "macOS architecture", () =>
                    EditorUserBuildSettings.SetPlatformSettings("OSXUniversal", "Architecture", oldArchitecture));
                Restore(evidence.restorationErrors, "iOS SDK", () => PlayerSettings.iOS.sdkVersion = oldIosSdk);
                Restore(evidence.restorationErrors, "iOS Simulator architecture", () => PlayerSettings.iOS.simulatorSdkArchitecture = oldIosArchitecture);
                Restore(evidence.restorationErrors, "HTTP policy", () => PlayerSettings.insecureHttpOption = oldInsecureHttp);
                Restore(evidence.restorationErrors, "bundle identifier", () => PlayerSettings.SetApplicationIdentifier(namedTarget, oldBundleIdentifier));
                Restore(evidence.restorationErrors, "company name", () => PlayerSettings.companyName = oldCompanyName);
                Restore(evidence.restorationErrors, "product name", () => PlayerSettings.productName = oldProductName);
                Restore(evidence.restorationErrors, "WebGL template", () => PlayerSettings.WebGL.template = oldWebTemplate);
                Restore(evidence.restorationErrors, "WebGL compression", () => PlayerSettings.WebGL.compressionFormat = oldWebCompression);
                Restore(evidence.restorationErrors, "WebGL exceptions", () => PlayerSettings.WebGL.exceptionSupport = oldWebExceptions);
                Restore(evidence.restorationErrors, "WebGL debug symbols", () => PlayerSettings.WebGL.debugSymbolMode = oldWebDebugSymbols);
                Restore(evidence.restorationErrors, "WebGL decompression fallback", () => PlayerSettings.WebGL.decompressionFallback = oldWebDecompressionFallback);
                Restore(evidence.restorationErrors, "save restored assets", AssetDatabase.SaveAssets);
                Restore(evidence.restorationErrors, "exact ProjectSettings bytes", () => File.WriteAllBytes(projectSettingsPath, projectSettingsBytes));
                Restore(evidence.restorationErrors, "SDK settings file", () =>
                {
                    if (settingsBytes == null)
                    {
                        AssetDatabase.DeleteAsset(settingsPath);
                    }
                    else
                    {
                        File.WriteAllBytes(settingsPath, settingsBytes);
                    }
                });
                Restore(evidence.restorationErrors, "SDK settings metadata", () =>
                {
                    if (settingsMeta != null)
                    {
                        File.WriteAllBytes(settingsPath + ".meta", settingsMeta);
                    }
                });
                if (settingsBytes != null)
                {
                    Restore(evidence.restorationErrors, "reimport restored SDK settings", () =>
                        AssetDatabase.ImportAsset(settingsPath, ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport));
                }

                evidence.settingsRestored = evidence.restorationErrors.Count == 0;
                evidence.finishedAtUtc = DateTime.UtcNow.ToString("O");
                if ((!evidence.settingsRestored || evidence.sceneCleanupErrors.Count != 0) && primaryFailure == null)
                {
                    evidence.status = "failed_restoration";
                }

                try
                {
                    File.WriteAllText(evidencePath, JsonUtility.ToJson(evidence, true));
                }
                catch (Exception exception)
                {
                    Debug.LogError("Could not save capture build evidence: " + exception);
                    primaryFailure ??= exception;
                }
            }

            if (primaryFailure != null)
            {
                ExceptionDispatchInfo.Capture(primaryFailure).Throw();
            }

            if (!evidence.settingsRestored || evidence.sceneCleanupErrors.Count != 0)
            {
                throw new BuildFailedException("Capture restoration failed; see build-evidence.json and baseline-settings.");
            }
        }

        private static bool CanRestoreSavedScenes(SceneSetup[] scenes)
        {
            var activeCount = 0;
            var loadedCount = 0;
            foreach (var scene in scenes)
            {
                if (string.IsNullOrEmpty(scene.path) || !File.Exists(scene.path))
                {
                    return false;
                }

                if (scene.isLoaded) { loadedCount++; }
                if (scene.isActive) { activeCount++; }
            }

            return loadedCount > 0 && activeCount == 1;
        }

        private static string CaptureIdentity(string captureId)
        {
            using var sha = SHA256.Create();
            var hash = sha.ComputeHash(Encoding.UTF8.GetBytes(captureId));
            return BitConverter.ToString(hash, 0, 8).Replace("-", "").ToLowerInvariant();
        }

        private static void CopyCaptureSource(string sourceDirectory, string destinationDirectory)
        {
            Directory.CreateDirectory(destinationDirectory);
            foreach (var source in Directory.GetFiles(sourceDirectory, "*", SearchOption.AllDirectories))
            {
                var destination = Path.Combine(destinationDirectory, source.Substring(sourceDirectory.Length + 1));
                Directory.CreateDirectory(Path.GetDirectoryName(destination));
                File.Copy(source, destination);
            }

            if (File.Exists(sourceDirectory + ".meta"))
            {
                File.Copy(sourceDirectory + ".meta", destinationDirectory + ".meta");
            }
        }

        private static void Restore(List<string> errors, string name, Action action)
        {
            try
            {
                action();
            }
            catch (Exception exception)
            {
                errors.Add(name + ": " + exception);
                Debug.LogError("Capture restoration failed for " + name + ": " + exception);
            }
        }

        private static void BackupFile(string source, string name, BuildEvidence evidence)
        {
            var destination = Path.Combine(evidence.baselineDirectory, name);
            var exists = File.Exists(source);
            if (exists)
            {
                File.Copy(source, destination);
            }

            evidence.baselineFiles.Add(new BaselineFile { originalPath = source, backupPath = destination, existed = exists });
        }

        private static void PreserveManagedArtifacts(BuildSpec spec, string evidenceDirectory, BuildEvidence evidence)
        {
            var playerDirectory = spec.target == "StandaloneLinux64" ? Path.GetDirectoryName(spec.outputPath) : spec.outputPath;
            var root = playerDirectory.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            foreach (var assembly in Directory.GetFiles(playerDirectory, "*.dll", SearchOption.AllDirectories))
            {
                var classification = "managed_metadata_readable";
                string classificationError = null;
                try
                {
                    AssemblyName.GetAssemblyName(assembly);
                }
                catch (Exception exception)
                {
                    classification = "unknown_metadata_read_failure";
                    classificationError = exception.GetType().FullName + ": " + exception.Message;
                }

                foreach (var source in new[] { assembly, Path.ChangeExtension(assembly, ".pdb"), assembly + ".mdb" })
                {
                    if (!File.Exists(source))
                    {
                        continue;
                    }

                    var relative = source.Substring(root.Length);
                    var destination = Path.Combine(evidenceDirectory, "managed-artifacts", relative);
                    Directory.CreateDirectory(Path.GetDirectoryName(destination));
                    File.Copy(source, destination);
                    var isSymbol = source != assembly;
                    if (isSymbol && !spec.managedSymbols)
                    {
                        File.Delete(source);
                    }

                    evidence.managedArtifacts.Add(new ManagedArtifact
                    {
                        originalPlayerPath = source,
                        retainedPath = destination,
                        shipped = !isSymbol || spec.managedSymbols,
                        role = isSymbol ? "adjacent_symbol_candidate" : "player_dll_candidate",
                        assemblyClassification = classification,
                        classificationError = classificationError,
                    });
                }
            }
        }

        private static void PreserveCompilerCandidates(BuildSpec spec, string evidenceDirectory, BuildEvidence evidence)
        {
            const string ArtifactsDirectory = "Library/Bee/artifacts";
            if (!Directory.Exists(ArtifactsDirectory))
            {
                return;
            }

            var roots = new List<string>(Directory.GetDirectories(ArtifactsDirectory, "*P.dag", SearchOption.TopDirectoryOnly));
            var targetFolders = spec.target switch
            {
                "StandaloneOSX" => new[] { "MacStandalonePlayerBuildProgram" },
                "StandaloneLinux64" => new[] { "LinuxStandalonePlayerBuildProgram" },
                "iOS" => new[] { "iOS", "iOSPlayerBuildProgram" },
                "WebGL" => new[] { "WebGL", "WebGLPlayerBuildProgram" },
                _ => Array.Empty<string>(),
            };
            foreach (var targetFolder in targetFolders)
            {
                foreach (var name in new[] { "ManagedAssemblies", "ManagedStripped" })
                {
                    var root = Path.Combine(ArtifactsDirectory, targetFolder, name);
                    if (Directory.Exists(root))
                    {
                        roots.Add(root);
                    }
                }
            }

            foreach (var root in roots)
            {
                evidence.compilerCandidateRoots.Add(Path.GetFullPath(root));
                foreach (var source in Directory.GetFiles(root, "*", SearchOption.AllDirectories))
                {
                    var extension = Path.GetExtension(source).ToLowerInvariant();
                    if (extension != ".dll" && extension != ".pdb" && extension != ".mdb")
                    {
                        continue;
                    }

                    var destination = Path.Combine(evidenceDirectory, "compiler-candidates", source);
                    try
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(destination));
                        File.Copy(source, destination);
                        evidence.compilerCandidates.Add(new CompilerCandidate
                        {
                            originalPath = Path.GetFullPath(source),
                            retainedPath = destination,
                            role = "compiler_output_candidate_identity_unverified",
                        });
                    }
                    catch (Exception exception)
                    {
                        evidence.compilerCandidateErrors.Add(source + ": " + exception);
                    }
                }
            }
        }

        [Serializable]
        private sealed class BuildSpec
        {
            public string captureId;
            public string backend = "Mono2x";
            public string target = "StandaloneOSX";
            public string architecture = "ARM64";
            public string iosSdk = "SimulatorSDK";
            public string outputPath;
            public string endpoint = "http://127.0.0.1:5100";
            public string mode = "managed";
            public float waitSeconds = 15f;
            public bool outputSymbols = true;
            // Retains symbols already in the output; true does not force PDBs to be shipped.
            // False removes adjacent PDB/MDB files only after preserving an external copy.
            public bool managedSymbols = true;
        }

        [Serializable]
        private sealed class BuildEvidence
        {
            public string evidenceKind = "local_build_diagnostics_not_sdk_payload";
            public BuildSpec spec;
            public string unityVersion;
            public string editorPath;
            public string sourceRevision;
            public string startedAtUtc;
            public string finishedAtUtc;
            public string status;
            public string result;
            public string failure;
            public string buildGuid;
            public string buildOptions;
            public string playerPath;
            public string captureSourcePath;
            public bool development;
            public string managedStrippingLevel;
            public string effectiveBackend;
            public string apiCompatibility;
            public string iosSdk;
            public string iosArchitecture;
            public string insecureHttp;
            public string companyName;
            public string productName;
            public string bundleIdentifier;
            public string webTemplate;
            public string webCompression;
            public string webExceptions;
            public string webDebugSymbols;
            public bool webDecompressionFallback;
            public int totalErrors;
            public int totalWarnings;
            public ulong totalBytes;
            public bool settingsRestored;
            public bool scenesRestored;
            public string baselineDirectory;
            public List<BaselineFile> baselineFiles = new();
            public List<string> restorationErrors = new();
            public List<string> sceneCleanupErrors = new();
            public string[] generatedOutputDirectories;
            public List<FileRecord> files = new();
            public List<string> messages = new();
            public List<ManagedArtifact> managedArtifacts = new();
            public string managedSymbolsPolicy = "true preserves already-emitted player-adjacent symbols without forcing their presence; false archives then removes them; compiler candidates are always retained separately";
            public List<string> compilerCandidateRoots = new();
            public List<CompilerCandidate> compilerCandidates = new();
            public List<string> compilerCandidateErrors = new();
        }

        [Serializable]
        private sealed class FileRecord
        {
            public string path;
            public string role;
            public ulong bytes;
        }

        [Serializable]
        private sealed class ManagedArtifact
        {
            public string originalPlayerPath;
            public string retainedPath;
            public bool shipped;
            public string role;
            public string assemblyClassification;
            public string classificationError;
        }

        [Serializable]
        private sealed class CompilerCandidate
        {
            public string originalPath;
            public string retainedPath;
            public string role;
        }

        [Serializable]
        private sealed class BaselineFile
        {
            public string originalPath;
            public string backupPath;
            public bool existed;
        }

        [Serializable]
        private sealed class BaselineSettings
        {
            public string backend;
            public bool development;
            public bool allowDebugging;
            public bool connectProfiler;
            public string osxArchitecture;
            public string iosSdk;
            public string iosArchitecture;
            public string insecureHttp;
            public string bundleIdentifier;
            public string companyName;
            public string productName;
            public string additionalIl2CppArguments;
            public string webTemplate;
            public string webCompression;
            public string webExceptions;
            public string webDebugSymbols;
            public bool webDecompressionFallback;
            public List<string> stackTraceSettings = new();
            public List<SceneRecord> scenes = new();
        }

        [Serializable]
        private sealed class SceneRecord
        {
            public string path;
            public bool loaded;
            public bool active;
        }
    }
}
