// Unless explicitly stated otherwise all files in this repository are licensed under the Apache License Version 2.0.
// This product includes software developed at Datadog (https://www.datadoghq.com/).
// Copyright 2023-Present Datadog, Inc.

using System;
using System.Threading;

namespace Datadog.Unity.Logs
{
    internal abstract class BaseDdLogger : DdLogger, IDisposable
    {
        private int _disposed;

        protected BaseDdLogger(DdLogLevel logLevel, float sampleRate)
            : base(logLevel, sampleRate)
        {
        }

        ~BaseDdLogger()
        {
            try
            {
                Dispose();
            }
            catch (Exception)
            {
                // Bridge cleanup is best effort during finalization.
            }
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                DestroyLogger();
            }

            GC.SuppressFinalize(this);
        }

        protected abstract void DestroyLogger();
    }
}
