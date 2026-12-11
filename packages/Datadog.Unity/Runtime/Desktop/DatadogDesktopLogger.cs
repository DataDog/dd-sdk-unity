// Unless explicitly stated otherwise all files in this repository are licensed under the Apache License Version 2.0.
// This product includes software developed at Datadog (https://www.datadoghq.com/).
// Copyright 2023-Present Datadog, Inc.

using System;
using System.Collections.Generic;
using Datadog.Unity.Logs;

namespace Datadog.Unity.Desktop
{
    internal sealed class DatadogDesktopLogger : BaseDdLogger
    {
        // The native logger's attributes and tags must only be accessed by one thread at a time.
        // TODO(RUM-20839): Remove redundant C# locking when the native logger provides thread safety.
        private readonly object _lock = new();
        private readonly object _lifecycleLock;
        private IntPtr _logger;

        internal DatadogDesktopLogger(DdLogLevel logLevel, float sampleRate, IntPtr logger, object lifecycleLock)
            : base(logLevel, sampleRate)
        {
            _logger = logger;
            _lifecycleLock = lifecycleLock;
        }

        internal override void PlatformLog(DdLogLevel level, string message, Dictionary<string, object> attributes = null, ErrorInfo error = null)
        {
            using var nativeAttributes = new DatadogNativeAttribute(attributes);
            var nativeError = error == null ? default : new DatadogNative.LogError
            {
                Message = error.Message,
                Kind = error.Type,
                Stack = error.StackTrace,
            };
            // Core shutdown must wait for native Log to finish using the Logs feature.
            lock (_lifecycleLock)
            {
                lock (_lock)
                {
                    if (error == null)
                    {
                        DatadogNative.Log(_logger, level, message, IntPtr.Zero, ref nativeAttributes.Value);
                    }
                    else
                    {
                        DatadogNative.Log(_logger, level, message, ref nativeError, ref nativeAttributes.Value);
                    }
                }
            }
        }

        public override void AddTag(string tag, string value = null)
        {
            var nativeTag = value == null ? tag : $"{tag}:{value}";
            lock (_lock)
            {
                DatadogNative.AddLoggerTag(_logger, nativeTag);
            }
        }

        public override void RemoveTag(string tag)
        {
            lock (_lock)
            {
                DatadogNative.RemoveLoggerTag(_logger, tag);
            }
        }

        public override void RemoveTagsWithKey(string key)
        {
            lock (_lock)
            {
                DatadogNative.RemoveLoggerTagsWithKey(_logger, key);
            }
        }

        public override void AddAttribute(string key, object value)
        {
            using var nativeValue = new DatadogNativeAttribute(value);
            lock (_lock)
            {
                DatadogNative.AddLoggerAttribute(_logger, key, ref nativeValue.Value);
            }
        }

        public override void RemoveAttribute(string key)
        {
            lock (_lock)
            {
                DatadogNative.RemoveLoggerAttribute(_logger, key);
            }
        }

        protected override void DestroyLogger()
        {
            lock (_lock)
            {
                if (_logger != IntPtr.Zero)
                {
                    DatadogNative.DestroyLogger(_logger);
                    _logger = IntPtr.Zero;
                }
            }
        }
    }
}
