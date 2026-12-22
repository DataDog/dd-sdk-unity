// Unless explicitly stated otherwise all files in this repository are licensed under the Apache License Version 2.0.
// This product includes software developed at Datadog (https://www.datadoghq.com/).
// Copyright 2025-Present Datadog, Inc.

using System;
using System.Collections.Generic;

namespace Datadog.Unity.Flags
{
    /// <summary>
    /// Client for evaluating feature flags. Use <c>DdFlags.CreateClient()</c> to create
    /// an instance after calling <c>DdFlags.Enable()</c>.
    /// </summary>
    internal class FlagsClient : IFlagsClient
    {
        public const string DefaultName = "default";

        private const string CachedReason = "CACHED";

        private readonly object _lock = new();
        private readonly FlagsRepository _repository;
        private readonly ExposureTracker _exposureTracker;
        private readonly EvaluationAggregator _evaluationAggregator;
        private readonly PrecomputeAssignmentsFetcher _fetcher;
        private readonly Core.IInternalLogger _logger;
        private readonly bool _trackExposures;
        private readonly bool _trackEvaluations;
        private readonly Action<ExposureEvent> _onExposure;
        private readonly FlagsClientCache _cache;

        private FlagsClientState _state;
        private bool _disposed;

        // The context of the latest request, also after its fetch ends.
        private FlagsEvaluationContext _requestedContext;

        // The latest request, until its fetch ends. Results for any other request are ignored.
        private ContextRequest _pendingRequest;

        internal FlagsClient(
            FlagsRepository repository,
            ExposureTracker exposureTracker,
            EvaluationAggregator evaluationAggregator,
            PrecomputeAssignmentsFetcher fetcher,
            Core.IInternalLogger logger,
            bool trackExposures,
            bool trackEvaluations,
            Action<ExposureEvent> onExposure,
            FlagsClientState initialState = FlagsClientState.NotReady,
            FlagsClientCache cache = null)
        {
            _repository = repository;
            _exposureTracker = exposureTracker;
            _evaluationAggregator = evaluationAggregator;
            _fetcher = fetcher;
            _logger = logger;
            _trackExposures = trackExposures;
            _trackEvaluations = trackEvaluations;
            _onExposure = onExposure;
            _state = initialState;
            _cache = cache;
            _cache?.NotifyWhenLoaded(OnCacheLoaded);
        }

        /// <summary>
        /// Gets the current state of the client.
        /// </summary>
        public FlagsClientState State
        {
            get
            {
                lock (_lock)
                {
                    return _state;
                }
            }
        }

        private event EventHandler<FlagsStateChange> _stateChanged;

        /// <summary>
        /// Subscribes to client state changes. The handler is invoked immediately with the
        /// current state (where <c>Old == New</c>) so that late subscribers never miss the
        /// initial state, and then on every subsequent transition.
        /// </summary>
        public event EventHandler<FlagsStateChange> StateChanged
        {
            add
            {
                FlagsClientState currentState;
                lock (_lock)
                {
                    _stateChanged += value;
                    currentState = _state;
                }

                // Replay current state to the new subscriber. Old == New signals this is a
                // replay rather than a real transition.
                try
                {
                    value?.Invoke(this, new FlagsStateChange(currentState, currentState));
                }
                catch (Exception ex)
                {
                    _logger?.Log(Logs.DdLogLevel.Warn,
                        $"StateChanged subscriber threw during initial replay: {ex.Message}");
                }
            }
            remove
            {
                lock (_lock)
                {
                    _stateChanged -= value;
                }
            }
        }

        /// <inheritdoc/>
        public void SetEvaluationContext(FlagsEvaluationContext context, Action<bool> onComplete = null)
        {
            if (context == null)
            {
                _logger?.Log(Logs.DdLogLevel.Warn, "SetEvaluationContext called with null context. Ignoring.");
                onComplete?.Invoke(false);
                return;
            }

            if (string.IsNullOrEmpty(context.TargetingKey))
            {
                _logger?.Log(Logs.DdLogLevel.Warn,
                    "SetEvaluationContext called with an empty targeting key. " +
                    "Proceeding with the fetch, but the assignments endpoint will likely return an error. " +
                    "Provide a stable, unique targeting key per user (e.g. user ID).");
            }

            // Wait outside the lock, so that other threads can read the state.
            _cache?.WaitForLoad();

            ContextRequest request = null;
            lock (_lock)
            {
                if (!_disposed)
                {
                    if (_pendingRequest != null && _pendingRequest.Context.HasSameValues(context))
                    {
                        _pendingRequest.Callbacks.Add(onComplete);
                        return;
                    }

                    request = new ContextRequest(context, onComplete);
                    _pendingRequest = request;
                    _requestedContext = context;
                    _repository.PrepareForContext(context);
                    InstallCachedFlags();
                }
            }

            if (request == null)
            {
                _logger?.Log(Logs.DdLogLevel.Warn, "SetEvaluationContext called on a disposed client. Ignoring.");
                onComplete?.Invoke(false);
                return;
            }

            TransitionState(FlagsClientState.Reconciling);

            // A state subscriber can set another context before this request starts.
            if (!IsPending(request))
            {
                InvokeCallbacks(request, false);
                return;
            }

            _fetcher.Fetch(context, (flags, responseBody) => CompleteRequest(request, flags, responseBody));
        }

        // --- Type-safe value accessors ---

        public bool GetBooleanValue(string key, bool defaultValue)
        {
            return GetValue(key, defaultValue);
        }

        public string GetStringValue(string key, string defaultValue)
        {
            return GetValue(key, defaultValue);
        }

        public int GetIntegerValue(string key, int defaultValue)
        {
            return GetValue(key, defaultValue);
        }

        public double GetDoubleValue(string key, double defaultValue)
        {
            return GetValue(key, defaultValue);
        }

        public object GetObjectValue(string key, object defaultValue)
        {
            return GetValue(key, defaultValue);
        }

        // --- Detailed accessors ---

        public FlagDetails<bool> GetBooleanDetails(string key, bool defaultValue)
        {
            return GetDetails(key, defaultValue);
        }

        public FlagDetails<string> GetStringDetails(string key, string defaultValue)
        {
            return GetDetails(key, defaultValue);
        }

        public FlagDetails<int> GetIntegerDetails(string key, int defaultValue)
        {
            return GetDetails(key, defaultValue);
        }

        public FlagDetails<double> GetDoubleDetails(string key, double defaultValue)
        {
            return GetDetails(key, defaultValue);
        }

        /// <summary>
        /// Gets detailed evaluation result for a flag, including variant, reason, and error info.
        /// </summary>
        public FlagDetails<T> GetDetails<T>(string key, T defaultValue)
        {
            var assignment = _repository.GetFlagAssignment(key, out var context);

            if (assignment == null)
            {
                FlagsClientState state;
                lock (_lock)
                {
                    state = _state;
                }

                if (state == FlagsClientState.NotReady || state == FlagsClientState.Reconciling)
                {
                    TrackEvaluation(key, null, context, "PROVIDER_NOT_READY");
                    return new FlagDetails<T>(key, defaultValue, error: FlagEvaluationError.ProviderNotReady);
                }

                TrackEvaluation(key, null, context, "FLAG_NOT_FOUND");
                return new FlagDetails<T>(key, defaultValue, error: FlagEvaluationError.FlagNotFound);
            }

            if (!assignment.TryGetValue<T>(out var value, flagKey: key, logger: _logger))
            {
                TrackEvaluation(key, assignment, context, "TYPE_MISMATCH");
                return new FlagDetails<T>(key, defaultValue, error: FlagEvaluationError.TypeMismatch);
            }

            var details = new FlagDetails<T>(
                key: key,
                value: value,
                variant: assignment.VariationKey,
                reason: assignment.FromCache ? CachedReason : assignment.Reason,
                allocationKey: assignment.AllocationKey);

            TrackEvaluation(key, assignment, context, null);
            return details;
        }

        /// <summary>
        /// Flushes any pending aggregated evaluation events.
        /// </summary>
        public void Flush()
        {
            _evaluationAggregator?.Flush();
        }

        public void Dispose()
        {
            lock (_lock)
            {
                if (_disposed)
                {
                    return;
                }
                _disposed = true;
                _pendingRequest = null;
            }
            _evaluationAggregator?.Dispose();
        }

        private T GetValue<T>(string key, T defaultValue)
        {
            return GetDetails(key, defaultValue).Value;
        }

        private bool IsPending(ContextRequest request)
        {
            lock (_lock)
            {
                return _pendingRequest == request;
            }
        }

        // A slow read can end after SetEvaluationContext stopped waiting for it, or after the fetch failed.
        private void OnCacheLoaded()
        {
            bool isStale;
            lock (_lock)
            {
                isStale = !_disposed && InstallCachedFlags() && _state == FlagsClientState.Error;
            }

            if (isStale)
            {
                TransitionState(FlagsClientState.Stale);
            }
        }

        // Call with the lock held. Stored flags never replace usable flags. Returns true when it installs flags.
        private bool InstallCachedFlags()
        {
            if (_cache == null || _requestedContext == null || _repository.HasConfiguration())
            {
                return false;
            }

            var flags = _cache.Take(_requestedContext);
            if (flags == null)
            {
                return false;
            }

            _repository.SetFlagsAndContext(_requestedContext, flags);
            return true;
        }

        private void CompleteRequest(
            ContextRequest request,
            Dictionary<string, FlagAssignment> flags,
            string responseBody)
        {
            bool isLatest;
            var newState = FlagsClientState.Ready;
            lock (_lock)
            {
                isLatest = _pendingRequest == request;
                if (isLatest)
                {
                    _pendingRequest = null;
                    if (flags != null)
                    {
                        _repository.SetFlagsAndContext(request.Context, flags);
                        _cache?.Save(request.Context, request.StartedAt, responseBody);
                    }
                    else
                    {
                        InstallCachedFlags();

                        // Serve this user's last configuration as Stale, even when it has no flags.
                        newState = _repository.HasConfiguration() ? FlagsClientState.Stale : FlagsClientState.Error;
                    }
                }
            }

            if (isLatest)
            {
                TransitionState(newState);
            }

            InvokeCallbacks(request, isLatest && flags != null);
        }

        // Contains callback exceptions, which would otherwise make the fetcher report a failed fetch.
        private void InvokeCallbacks(ContextRequest request, bool success)
        {
            foreach (var callback in request.Callbacks)
            {
                try
                {
                    callback?.Invoke(success);
                }
                catch (Exception ex)
                {
                    _logger?.Log(Logs.DdLogLevel.Warn, $"SetEvaluationContext callback threw: {ex}");
                }
            }
        }

        private void TrackEvaluation(string key, FlagAssignment assignment, FlagsEvaluationContext context, string flagError)
        {
            // Exposure tracking
            if (_trackExposures && assignment != null && assignment.DoLog && flagError == null)
            {
                var exposureKey = new ExposureTracker.ExposureKey(
                    targetingKey: context?.TargetingKey ?? string.Empty,
                    flagKey: key,
                    allocationKey: assignment.AllocationKey,
                    variationKey: assignment.VariationKey);

                if (_exposureTracker.TrackExposure(exposureKey))
                {
                    var exposureEvent = new ExposureEvent(
                        timestamp: DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                        flag: new FlagRef(key),
                        allocation: assignment.AllocationKey != null ? new FlagRef(assignment.AllocationKey) : null,
                        variant: new FlagRef(assignment.VariationKey),
                        subject: new ExposureSubject(
                            id: context?.TargetingKey ?? string.Empty,
                            attributes: context?.Attributes?.Count > 0 ? context.Attributes : null));

                    _onExposure?.Invoke(exposureEvent);
                }
            }

            // Evaluation aggregation
            if (_trackEvaluations)
            {
                _evaluationAggregator?.RecordEvaluation(key, assignment, context, flagError);
            }
        }

        private void TransitionState(FlagsClientState newState)
        {
            EventHandler<FlagsStateChange> handler;
            FlagsClientState oldState;
            lock (_lock)
            {
                if (_state == newState)
                {
                    return;
                }

                oldState = _state;
                _state = newState;
                handler = _stateChanged;
            }

            if (handler == null)
            {
                return;
            }

            var args = new FlagsStateChange(oldState, newState);
            foreach (var subscriber in handler.GetInvocationList())
            {
                try
                {
                    ((EventHandler<FlagsStateChange>)subscriber)(this, args);
                }
                catch (Exception ex)
                {
                    _logger?.Log(Logs.DdLogLevel.Warn,
                        $"StateChanged subscriber threw: {ex.Message}");
                }
            }
        }

        // One fetch and every caller that waits for it.
        private sealed class ContextRequest
        {
            public readonly FlagsEvaluationContext Context;
            public readonly List<Action<bool>> Callbacks;

            // Unix milliseconds.
            public readonly long StartedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

            public ContextRequest(FlagsEvaluationContext context, Action<bool> onComplete)
            {
                Context = context;
                Callbacks = new List<Action<bool>> { onComplete };
            }
        }
    }
}
