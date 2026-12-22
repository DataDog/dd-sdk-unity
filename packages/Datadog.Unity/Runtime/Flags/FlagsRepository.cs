// Unless explicitly stated otherwise all files in this repository are licensed under the Apache License Version 2.0.
// This product includes software developed at Datadog (https://www.datadoghq.com/).
// Copyright 2025-Present Datadog, Inc.

using System.Collections.Generic;

namespace Datadog.Unity.Flags
{
    /// <summary>
    /// Thread-safe repository for storing precomputed flag assignments and evaluation context.
    /// The installed flags are hidden while the requested context belongs to a different user.
    /// </summary>
    internal class FlagsRepository
    {
        private readonly object _lock = new();
        private Dictionary<string, FlagAssignment> _flags = new();
        private FlagsEvaluationContext _context;
        private bool _hasConfiguration;
        private bool _hidden;

        /// <summary>
        /// Gets the evaluation context that the usable flags were fetched for, or null when there are none.
        /// </summary>
        public FlagsEvaluationContext Context
        {
            get
            {
                lock (_lock)
                {
                    return _hidden ? null : _context;
                }
            }
        }

        /// <summary>
        /// Gets a precomputed flag by key. Returns null if not found.
        /// </summary>
        public FlagAssignment GetFlagAssignment(string key) => GetFlagAssignment(key, out _);

        /// <summary>
        /// Gets a precomputed flag by key, together with the context that it was fetched for.
        /// </summary>
        public FlagAssignment GetFlagAssignment(string key, out FlagsEvaluationContext context)
        {
            lock (_lock)
            {
                if (_hidden)
                {
                    context = null;
                    return null;
                }

                context = _context;
                _flags.TryGetValue(key, out var flag);
                return flag;
            }
        }

        /// <summary>
        /// Sets the flags and context atomically.
        /// </summary>
        public void SetFlagsAndContext(FlagsEvaluationContext context, Dictionary<string, FlagAssignment> flags)
        {
            lock (_lock)
            {
                _context = context;
                _flags = flags ?? new Dictionary<string, FlagAssignment>();
                _hasConfiguration = true;
                _hidden = false;
            }
        }

        /// <summary>
        /// Hides the installed flags unless they belong to the user in <paramref name="context"/>.
        /// Flags for the same targeting key stay usable when only attributes differ. Hidden flags
        /// become usable again when their own user is requested.
        /// </summary>
        public void PrepareForContext(FlagsEvaluationContext context)
        {
            lock (_lock)
            {
                _hidden = _hasConfiguration && _context?.TargetingKey != context.TargetingKey;
            }
        }

        /// <summary>
        /// Returns true if a usable configuration is installed, even one with no flags.
        /// </summary>
        public bool HasConfiguration()
        {
            lock (_lock)
            {
                return _hasConfiguration && !_hidden;
            }
        }

        /// <summary>
        /// Returns a snapshot of all cached flags.
        /// </summary>
        public Dictionary<string, FlagAssignment> GetFlagsSnapshot()
        {
            lock (_lock)
            {
                return new Dictionary<string, FlagAssignment>(_flags);
            }
        }
    }
}
