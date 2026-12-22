// Unless explicitly stated otherwise all files in this repository are licensed under the Apache License Version 2.0.
// This product includes software developed at Datadog (https://www.datadoghq.com/).
// Copyright 2025-Present Datadog, Inc.

using System;

namespace Datadog.Unity.Flags
{
    /// <summary>
    /// Interface for evaluating feature flags. Use <c>DdFlags.Instance.CreateClient()</c> to obtain an instance.
    /// </summary>
    /// <remarks>
    /// <see cref="IDisposable.Dispose"/> must be called from Unity's main thread when
    /// evaluation tracking is enabled.
    /// </remarks>
    public interface IFlagsClient : IDisposable
    {
        /// <summary>Gets the current state of the client.</summary>
        FlagsClientState State { get; }

        /// <summary>
        /// Subscribes to client state changes. The handler is invoked immediately with the
        /// current state (where <c>Old == New</c>) and on every subsequent transition.
        /// </summary>
        event EventHandler<FlagsStateChange> StateChanged;

        /// <summary>Sets the evaluation context and fetches precomputed flag assignments.</summary>
        /// <remarks>
        /// <para>Must be called from Unity's main thread.</para>
        /// <para>
        /// When the targeting key changes, evaluations return default values until flags for the new
        /// user are fetched. When only attributes change, the previous flags for that user stay in use
        /// until the fetch succeeds.
        /// </para>
        /// <para>
        /// The last fetched flags are stored on the device, except on WebGL. After a restart they are
        /// usable at once, and also when the fetch fails, but only if the targeting key, all attributes
        /// and the Datadog configuration are the same as for the stored flags.
        /// </para>
        /// <para>
        /// A newer call replaces a pending one: the older result is ignored. A call with the same
        /// context as the pending one waits for the same fetch.
        /// </para>
        /// </remarks>
        /// <param name="context">The targeting key and attributes to fetch flags for.</param>
        /// <param name="onComplete">
        /// Optional callback, invoked once: <c>true</c> when flags for <paramref name="context"/> were
        /// fetched and installed, <c>false</c> when the fetch failed, a newer call replaced it, or the
        /// client was disposed.
        /// </param>
        void SetEvaluationContext(FlagsEvaluationContext context, Action<bool> onComplete = null);

        /// <remarks>
        /// Must be called from Unity's main thread when exposure or evaluation tracking is enabled.
        /// </remarks>
        bool GetBooleanValue(string key, bool defaultValue);

        /// <remarks>
        /// Must be called from Unity's main thread when exposure or evaluation tracking is enabled.
        /// </remarks>
        string GetStringValue(string key, string defaultValue);

        /// <remarks>
        /// Must be called from Unity's main thread when exposure or evaluation tracking is enabled.
        /// </remarks>
        int GetIntegerValue(string key, int defaultValue);

        /// <remarks>
        /// Must be called from Unity's main thread when exposure or evaluation tracking is enabled.
        /// </remarks>
        double GetDoubleValue(string key, double defaultValue);

        /// <remarks>
        /// Must be called from Unity's main thread when exposure or evaluation tracking is enabled.
        /// </remarks>
        object GetObjectValue(string key, object defaultValue);

        /// <remarks>
        /// Must be called from Unity's main thread when exposure or evaluation tracking is enabled.
        /// </remarks>
        FlagDetails<bool> GetBooleanDetails(string key, bool defaultValue);

        /// <remarks>
        /// Must be called from Unity's main thread when exposure or evaluation tracking is enabled.
        /// </remarks>
        FlagDetails<string> GetStringDetails(string key, string defaultValue);

        /// <remarks>
        /// Must be called from Unity's main thread when exposure or evaluation tracking is enabled.
        /// </remarks>
        FlagDetails<int> GetIntegerDetails(string key, int defaultValue);

        /// <remarks>
        /// Must be called from Unity's main thread when exposure or evaluation tracking is enabled.
        /// </remarks>
        FlagDetails<double> GetDoubleDetails(string key, double defaultValue);

        /// <remarks>
        /// Must be called from Unity's main thread when exposure or evaluation tracking is enabled.
        /// </remarks>
        FlagDetails<T> GetDetails<T>(string key, T defaultValue);

        /// <summary>Flushes any pending aggregated evaluation events.</summary>
        /// <remarks>
        /// Must be called from Unity's main thread when evaluation tracking is enabled.
        /// </remarks>
        void Flush();
    }
}
