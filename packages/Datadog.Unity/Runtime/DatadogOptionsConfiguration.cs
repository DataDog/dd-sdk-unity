// Unless explicitly stated otherwise all files in this repository are licensed under the Apache License Version 2.0.
// This product includes software developed at Datadog (https://www.datadoghq.com/).
// Copyright 2026-Present Datadog, Inc.

using UnityEngine;

namespace Datadog.Unity
{
    /// <summary>
    /// Assign an asset derived from this class to the Datadog settings' Configuration Script field
    /// to customize runtime settings before automatic or manual initialization.
    /// </summary>
    public abstract class DatadogOptionsConfiguration : ScriptableObject
    {
        /// <summary>
        /// Configures an independent runtime copy of the settings. Complete any asynchronous work
        /// before calling <c>DatadogSdk.Initialize</c> instead of using an async override.
        /// Build settings, including symbol output, remain controlled by the settings asset.
        /// </summary>
        /// <param name="options">The runtime settings to configure synchronously.</param>
        public abstract void Configure(DatadogConfigurationOptions options);
    }
}
