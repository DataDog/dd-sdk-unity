// Unless explicitly stated otherwise all files in this repository are licensed under the Apache License Version 2.0.
// This product includes software developed at Datadog (https://www.datadoghq.com/).
// Copyright 2026-Present Datadog, Inc.

export default [
    {
        files: ["packages/Datadog.Unity/**/*.jslib"],
        languageOptions: {
            // Unity 6000.3's Windows Emscripten toolchain uses Node 12.
            ecmaVersion: 2019,
            sourceType: "script",
        },
        linterOptions: {
            noInlineConfig: true,
        },
    },
];
