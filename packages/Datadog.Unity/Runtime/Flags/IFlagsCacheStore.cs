// Unless explicitly stated otherwise all files in this repository are licensed under the Apache License Version 2.0.
// This product includes software developed at Datadog (https://www.datadoghq.com/).
// Copyright 2026-Present Datadog, Inc.

namespace Datadog.Unity.Flags
{
    /// <summary>
    /// Keeps one <see cref="FlagsCacheEntry"/> for each named client across app restarts.
    /// Methods block, are thread-safe and do not throw.
    /// </summary>
    internal interface IFlagsCacheStore
    {
        /// <summary>
        /// Returns the entry of a client, or null when there is none or it is not readable.
        /// The caller must compare <see cref="FlagsCacheEntry.Key"/> before it uses the entry.
        /// </summary>
        FlagsCacheEntry Read(string clientName);

        /// <summary>
        /// Replaces the entry of a client. Returns false, and keeps the previous entry, on failure.
        /// </summary>
        bool Write(string clientName, FlagsCacheEntry entry);

        /// <summary>
        /// Deletes the entries of all clients, including clients that were not created in this session.
        /// </summary>
        void DeleteAll();
    }
}
