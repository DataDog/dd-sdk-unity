// Unless explicitly stated otherwise all files in this repository are licensed under the Apache License Version 2.0.
// This product includes software developed at Datadog (https://www.datadoghq.com/).
// Copyright 2023-Present Datadog, Inc.
#if UNITY_IOS

using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using UnityEditor.iOS.Xcode;

namespace Datadog.Unity.Editor.iOS
{
    public class PostBuildProcessTests
    {
        [Test]
        public void LegacyInitializationIsRemovedFromIncrementalExports()
        {
            var directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
            Directory.CreateDirectory(Path.Combine(directory, "MainApp"));
            Directory.CreateDirectory(Path.Combine(directory, "Classes"));
            try
            {
                const string RelativePath = "MainApp/DatadogInitialization.swift";
                var initializationPath = Path.Combine(directory, RelativePath);
                File.WriteAllText(initializationPath, "old generated initialization");
                var controllerPath = Path.Combine(directory, "Classes/UnityAppController.mm");
                File.WriteAllLines(controllerPath, new[]
                {
                    "// Customer code",
                    "// > Datadog Generated Block",
                    "initializeDatadog();",
                    "// < End Datadog Generated Block",
                    "// Other customer code",
                });
                var project = new PBXProject();
                project.ReadFromString(@"{
                    archiveVersion = 1;
                    objectVersion = 50;
                    objects = {
                        AAAAAAAAAAAAAAAAAAAAAAAA = {
                            isa = PBXProject;
                            mainGroup = BBBBBBBBBBBBBBBBBBBBBBBB;
                            buildConfigurationList = CCCCCCCCCCCCCCCCCCCCCCCC;
                            targets = ();
                        };
                        BBBBBBBBBBBBBBBBBBBBBBBB = {
                            isa = PBXGroup;
                            children = ();
                            sourceTree = ""<group>"";
                        };
                        CCCCCCCCCCCCCCCCCCCCCCCC = {
                            isa = XCConfigurationList;
                            buildConfigurations = ();
                        };
                    };
                    rootObject = AAAAAAAAAAAAAAAAAAAAAAAA;
                }");
                var framework = project.AddTarget("UnityFramework", "framework", "com.apple.product-type.framework");
                project.AddSourcesBuildPhase(framework);
                var file = project.AddFile(RelativePath, RelativePath);
                project.AddFileToBuild(framework, file);

                PostBuildProcess.RemoveLegacyInitialization(project, directory);
                PostBuildProcess.RemoveLegacyInitialization(project, directory);

                Assert.IsFalse(File.Exists(initializationPath));
                Assert.IsTrue(string.IsNullOrEmpty(project.FindFileGuidByProjectPath(RelativePath)));
                CollectionAssert.AreEqual(new[] { "// Customer code", "// Other customer code" },
                    File.ReadAllLines(controllerPath));
            }
            finally
            {
                Directory.Delete(directory, true);
            }
        }

        [Test]
        public void LegacyBlockRemovalPreservesCustomerCode()
        {
            var lines = new List<string>
            {
                "#include <UnityFramework/UnityFramework.h>",
                "// > Datadog Generated Block",
                "#import \"DatadogOptions.h\"",
                "// < End Datadog Generated Block",
                "customerStartup();",
                "    // > Datadog Generated Block",
                "    initializeDatadog();",
                "    // < End Datadog Generated Block",
                "customerFinish();",
            };
            CollectionAssert.AreEqual(new[]
            {
                "#include <UnityFramework/UnityFramework.h>", "customerStartup();", "customerFinish();",
            }, PostBuildProcess.RemoveDatadogBlocks(lines));
        }
    }
}
#endif
