// Unless explicitly stated otherwise all files in this repository are licensed under the Apache License Version 2.0.
// This product includes software developed at Datadog (https://www.datadoghq.com/).
// Copyright 2023-Present Datadog, Inc.

using System;
using System.Collections.Generic;
using Datadog.Unity.Core;
using Datadog.Unity.Logs;
using Datadog.Unity.Rum;
using Datadog.Unity.Worker;

namespace Datadog.Unity
{
    internal class DatadogNoOpPlatform : IDatadogPlatform
    {
        public DatadogWorker CreateWorker(IInternalLogger logger)
        {
            return new NoOpWorker();
        }

        public void SetVerbosity(CoreLoggerLevel logLevel)
        {
        }

        public IRumContextProvider CreateRumContextProvider()
        {
            return NoOpRumContextProvider.Instance;
        }

        public DdLogger CreateLogger(DatadogLoggingOptions options, DatadogWorker worker)
        {
            return new DdNoOpLogger();
        }

        public void AddLogsAttributes(Dictionary<string, object> attributes)
        {
        }

        public void RemoveLogsAttribute(string key)
        {
        }

        public void SetUserInfo(string id, string name, string email, Dictionary<string, object> extraInfo)
        {
        }

        public void ClearUserInfo()
        {
        }

        public void AddUserExtraInfo(Dictionary<string, object> extraInfo)
        {
        }

        public IDdRumInternal InitRum(DatadogConfigurationOptions options)
        {
            return new DdNoOpRum();
        }

        public void SendDebugTelemetry(string message)
        {
        }

        public void SendDebugTelemetry(string message, IDictionary<string, object> attributes)
        {
        }

        public void SendErrorTelemetry(string message, string stack, string kind)
        {
        }

        public void Init(DatadogConfigurationOptions options)
        {
        }

        public void SetTrackingConsent(TrackingConsent trackingConsent)
        {
        }

        public void ClearAllData()
        {
        }

        public string GetNativeStack(Exception error)
        {
            return string.Empty;
        }
    }
}
