// Unless explicitly stated otherwise all files in this repository are licensed under the Apache License Version 2.0.
// This product includes software developed at Datadog (https://www.datadoghq.com/).
// Copyright 2025-Present Datadog, Inc.

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Datadog.Unity.Core;
using Datadog.Unity.Logs;

namespace Datadog.Unity.WebGL
{
    internal class DatadogWebGLLogger : BaseDdLogger
    {
        private readonly string _loggerId;

        internal DatadogWebGLLogger(DdLogLevel logLevel, float sampleRate, string loggerId)
            : base(logLevel, sampleRate)
        {
            _loggerId = loggerId;
        }

        protected override void DestroyLogger()
        {
            // WebGL runs managed finalizers on the player thread.
            if (_loggerId != null)
            {
                DDLogs_DestroyLogger(_loggerId);
            }
        }

        public override void AddTag(string tag, string value = null)
        {
            DDLogs_AddTag(_loggerId, tag, value);
        }

        public override void RemoveTag(string tag)
        {
            DDLogs_RemoveTagsWithKey(_loggerId, tag);
        }

        public override void RemoveTagsWithKey(string key)
        {
            DDLogs_RemoveTagsWithKey(_loggerId, key);
        }

        public override void AddAttribute(string key, object value)
        {
            var jsonArg = new Dictionary<string, object>()
            {
                { key, value },
            };
            var jsonString = DatadogJson.Serialize(jsonArg);
            DDLogs_AddAttribute(_loggerId, jsonString);
        }

        public override void RemoveAttribute(string key)
        {
            DDLogs_RemoveAttribute(_loggerId, key);
        }

        internal override void PlatformLog(DdLogLevel level, string message,
            Dictionary<string, object> attributes = null, ErrorInfo error = null)
        {
            var jsonAttributes = DatadogJson.Serialize(attributes);
            if (jsonAttributes == string.Empty)
            {
                // Require an empty object for JSON.parse to work
                jsonAttributes = "{}";
            }

            var webLogLevel = ToWebLogLevel(level);
            DDLogs_Log(
                _loggerId,
                message,
                webLogLevel,
                error?.Type,
                error?.Message,
                error?.StackTrace,
                jsonAttributes);
        }

        private static string ToWebLogLevel(DdLogLevel level)
        {
            return level switch
            {
                DdLogLevel.Debug => "debug",
                DdLogLevel.Info => "info",
                DdLogLevel.Notice => "notice",
                DdLogLevel.Warn => "warn",
                DdLogLevel.Error => "error",
                DdLogLevel.Critical => "critical",
                _ => throw new ArgumentOutOfRangeException(nameof(level), level, null)
            };
        }

        #region External Javascript Methods

        [DllImport("__Internal")]
        private static extern void DDLogs_DestroyLogger(string loggerId);

        [DllImport("__Internal")]
        private static extern void DDLogs_Log(string loggerId, string message, string level, string errorKind,
            string errorMessage, string errorStackTrace, string attributes);

        [DllImport("__Internal")]
        private static extern void DDLogs_AddTag(string loggerId, string tag, string value);

        [DllImport("__Internal")]
        private static extern void DDLogs_RemoveTagsWithKey(string loggerId, string tag);

        [DllImport("__Internal")]
        private static extern void DDLogs_AddAttribute(string loggerId, string jsonAttribute);

        [DllImport("__Internal")]
        private static extern void DDLogs_RemoveAttribute(string loggerId, string key);

        #endregion
    }
}
