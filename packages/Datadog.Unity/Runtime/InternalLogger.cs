// Unless explicitly stated otherwise all files in this repository are licensed under the Apache License Version 2.0.
// This product includes software developed at Datadog (https://www.datadoghq.com/).
// Copyright 2023-Present Datadog, Inc.

using System;
using System.Collections.Generic;
using Datadog.Unity.Logs;
using Datadog.Unity.Worker;
using UnityEngine;
using UnityEngine.Pool;

namespace Datadog.Unity.Core
{
    internal interface IInternalLogger
    {
        public const string DatadogTag = "Datadog";

        public void Log(DdLogLevel level, string message);
        public void TelemetryError(string message, Exception exception);
        public void TelemetryError(string message, string stack, string kind);
        public void TelemetryDebug(string message);
        public void TelemetryDebug(string message, IDictionary<string, object> attributes);
    }

    /// <summary>
    /// The Pass through internal logger is used as a default for when the SDK is not initialized, either
    /// because Datadog does not support the platform or because we are running in the editor.
    /// </summary>
    internal class PassThroughInternalLogger : IInternalLogger
    {
        public void Log(DdLogLevel level, string message)
        {
            var unityLogLevel = DdLogHelpers.DdLogLevelToLogType(level);
            Debug.unityLogger.Log(unityLogLevel, IInternalLogger.DatadogTag, message);
        }

        public void TelemetryError(string message, Exception exception)
        {
        }

        public void TelemetryError(string message, string stack, string kind)
        {
        }

        public void TelemetryDebug(string message)
        {
        }

        public void TelemetryDebug(string message, IDictionary<string, object> attributes)
        {
        }
    }

    /// <summary>
    /// InternalLogger is used to log messages to users of the DatadogSdk, bypassing sending logs
    /// to Datadog. It is also used for sending telemetry to Datadog about the performance of
    /// the SDK.
    /// </summary>
    internal class InternalLogger : IInternalLogger
    {
        private DatadogWorker _worker;

        public InternalLogger(DatadogWorker worker, IDatadogPlatform platform)
        {
            _worker = worker;

            var processor = new DdTelemetryProcessor(platform);
            _worker.AddProcessor(DdTelemetryProcessor.TelemetryTargetName, processor);
        }

        public void Log(DdLogLevel level, string message)
        {
            var unityLogLevel = DdLogHelpers.DdLogLevelToLogType(level);
            Debug.unityLogger.Log(unityLogLevel, IInternalLogger.DatadogTag, message);
        }

        public void TelemetryError(string message, Exception exception)
        {
            TelemetryError(message, GetExceptionStack(exception), exception?.GetType().ToString());
        }

        public void TelemetryError(string message, string stack, string kind)
        {
            _worker.AddMessage(DdTelemetryProcessor.TelemetryErrorMessage.Create(
                message,
                stack,
                kind));
        }

        public void TelemetryDebug(string message)
        {
            _worker.AddMessage(DdTelemetryProcessor.TelemetryDebugMessage.Create(
                message));
        }

        public void TelemetryDebug(string message, IDictionary<string, object> attributes)
        {
            _worker.AddMessage(DdTelemetryProcessor.TelemetryDebugMessage.Create(
                message, attributes));
        }

        private static string GetExceptionStack(Exception exception)
        {
            try
            {
                return exception?.ToString();
            }
            catch (Exception)
            {
                // Custom exception formatting must not interrupt error reporting.
                try
                {
                    return exception.StackTrace;
                }
                catch (Exception)
                {
                    return null;
                }
            }
        }
    }

    internal class DdTelemetryProcessor : IDatadogWorkerProcessor
    {
        public static readonly string TelemetryTargetName = "telemetry";

        private IDatadogPlatform _platform;

        public DdTelemetryProcessor(IDatadogPlatform platform)
        {
            _platform = platform;
        }

        public void Process(IDatadogWorkerMessage message)
        {
            switch (message)
            {
                case TelemetryDebugMessage msg:
                    if (msg.Attributes == null)
                    {
                        _platform.SendDebugTelemetry(msg.Message);
                    }
                    else
                    {
                        _platform.SendDebugTelemetry(msg.Message, msg.Attributes);
                    }

                    break;
                case TelemetryErrorMessage msg:
                    _platform.SendErrorTelemetry(msg.Message, msg.Stack, msg.Kind);
                    break;
            }
        }

        internal class TelemetryDebugMessage : IDatadogWorkerMessage
        {
            private static readonly ThreadSafeObjectPool<TelemetryDebugMessage> _pool = new (
                createFunc: () => new TelemetryDebugMessage(), actionOnRelease: (obj) => obj.Reset());

            private TelemetryDebugMessage()
            {
            }

            public string FeatureTarget => DdTelemetryProcessor.TelemetryTargetName;

            public string Message { get; private set; }

            public IDictionary<string, object> Attributes { get; private set; }

            public static TelemetryDebugMessage Create(string message, IDictionary<string, object> attributes = null)
            {
                var obj = _pool.Get();

                obj.Message = message;
                obj.Attributes = attributes;

                return obj;
            }

            public void Discard()
            {
                _pool.Release(this);
            }

            private void Reset()
            {
                Message = null;
                Attributes = null;
            }
        }

        internal class TelemetryErrorMessage : IDatadogWorkerMessage
        {
            private static readonly ThreadSafeObjectPool<TelemetryErrorMessage> _pool = new (
                createFunc: () => new TelemetryErrorMessage(), actionOnRelease: (obj) => obj.Reset());

            private TelemetryErrorMessage()
            {
            }

            public string FeatureTarget => DdTelemetryProcessor.TelemetryTargetName;

            public string Message { get; private set; }

            public string Stack { get; private set; }

            public string Kind { get; private set; }

            public static TelemetryErrorMessage Create(string message, string stack, string kind)
            {
                var obj = _pool.Get();
                obj.Message = message;
                obj.Stack = stack;
                obj.Kind = kind;
                return obj;
            }

            public void Discard()
            {
                _pool.Release(this);
            }

            private void Reset()
            {
                Message = null;
                Stack = null;
                Kind = null;
            }
        }
    }
}
