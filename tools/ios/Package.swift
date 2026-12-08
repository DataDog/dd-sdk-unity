// swift-tools-version: 5.7
// Unless explicitly stated otherwise all files in this repository are licensed under the Apache License Version 2.0.
// This product includes software developed at Datadog (https://www.datadoghq.com/).
// Copyright 2026-Present Datadog, Inc.

import PackageDescription

let package = Package(
    name: "DatadogUnityBridge",
    targets: [
        .target(name: "DatadogUnityBridge"),
        .testTarget(name: "DatadogUnityBridgeTests", dependencies: ["DatadogUnityBridge"])
    ]
)
