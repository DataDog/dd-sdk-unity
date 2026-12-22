// Unless explicitly stated otherwise all files in this repository are licensed under the Apache License Version 2.0.
// This product includes software developed at Datadog (https://www.datadoghq.com/).
// Copyright 2026-Present Datadog, Inc.

using System;
using System.IO;
using System.Text;
using Datadog.Unity.Core;
using Datadog.Unity.Logs;
using Newtonsoft.Json;

namespace Datadog.Unity.Flags
{
    /// <summary>
    /// Stores each entry in its own file. The directory must belong to this store only.
    /// Logs and telemetry contain exception types but no messages, because messages can contain
    /// file paths with a user name.
    /// </summary>
    internal sealed class FlagsCacheFileStore : IFlagsCacheStore
    {
        internal const int DefaultMaxFileBytes = 10 * 1024 * 1024;

        private const string FileExtension = ".json";
        private const string TemporaryExtension = ".tmp";

        // Another process can still be writing a temporary file that is younger than this.
        private static readonly TimeSpan AbandonedAfter = TimeSpan.FromHours(1);
        private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

        private readonly object _lock = new();
        private readonly string _directory;
        private readonly IInternalLogger _logger;
        private readonly int _maxFileBytes;

        public FlagsCacheFileStore(string directory, IInternalLogger logger, int maxFileBytes = DefaultMaxFileBytes)
        {
            _directory = directory;
            _logger = logger;
            _maxFileBytes = maxFileBytes;
        }

        public FlagsCacheEntry Read(string clientName)
        {
            lock (_lock)
            {
                try
                {
                    var path = GetPath(clientName);
                    if (!File.Exists(path))
                    {
                        return null;
                    }

                    string text;
                    using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    {
                        text = stream.Length > _maxFileBytes ? null : new StreamReader(stream, Utf8).ReadToEnd();
                    }

                    if (text == null)
                    {
                        Discard(path, "TooLarge");
                        return null;
                    }

                    try
                    {
                        return FlagsCacheEntry.Deserialize(text);
                    }
                    catch (JsonException e)
                    {
                        Discard(path, e.GetType().Name);
                        return null;
                    }
                }
                catch (Exception e)
                {
                    Warn("Unable to read cached flag assignments", e);
                    return null;
                }
            }
        }

        public bool Write(string clientName, FlagsCacheEntry entry)
        {
            lock (_lock)
            {
                string temporaryPath = null;
                try
                {
                    var bytes = Utf8.GetBytes(entry.Serialize());
                    if (bytes.Length > _maxFileBytes)
                    {
                        _logger?.Log(DdLogLevel.Warn, "Flag assignments are too large to cache.");
                        return false;
                    }

                    var path = GetPath(clientName);
                    Directory.CreateDirectory(_directory);
                    DeleteAbandonedFiles();

                    // Replace the file in one step, so that a killed app leaves the old or the new entry.
                    temporaryPath = $"{path}.{Guid.NewGuid():N}{TemporaryExtension}";
                    using (var stream = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        stream.Write(bytes, 0, bytes.Length);
                        stream.Flush(flushToDisk: true);
                    }

                    if (File.Exists(path))
                    {
                        File.Replace(temporaryPath, path, destinationBackupFileName: null);
                    }
                    else
                    {
                        File.Move(temporaryPath, path);
                    }

                    return true;
                }
                catch (Exception e)
                {
                    Warn("Unable to cache flag assignments", e);
                    TryDelete(temporaryPath);
                    return false;
                }
            }
        }

        public void DeleteAll()
        {
            lock (_lock)
            {
                try
                {
                    if (!Directory.Exists(_directory))
                    {
                        return;
                    }

                    foreach (var path in Directory.GetFiles(_directory))
                    {
                        if (path.EndsWith(FileExtension, StringComparison.Ordinal)
                            || path.EndsWith(TemporaryExtension, StringComparison.Ordinal))
                        {
                            TryDelete(path);
                        }
                    }
                }
                catch (Exception e)
                {
                    Warn("Unable to delete cached flag assignments", e);
                }
            }
        }

        // Client names can contain characters that are not valid in a file name.
        internal string GetPath(string clientName) =>
            Path.Combine(_directory, FlagsCacheKey.Digest(new[] { clientName }) + FileExtension);

        private void Discard(string path, string kind)
        {
            _logger?.Log(DdLogLevel.Warn, $"Discarding cached flag assignments that are not valid ({kind}).");
            _logger?.TelemetryError("Invalid cached flag assignments", null, kind);
            TryDelete(path);
        }

        private void DeleteAbandonedFiles()
        {
            var limit = DateTime.UtcNow - AbandonedAfter;
            foreach (var path in Directory.GetFiles(_directory, "*" + TemporaryExtension))
            {
                if (File.GetLastWriteTimeUtc(path) < limit)
                {
                    TryDelete(path);
                }
            }
        }

        private void TryDelete(string path)
        {
            if (path == null)
            {
                return;
            }

            try
            {
                File.Delete(path);
            }
            catch (Exception e)
            {
                Warn("Unable to delete cached flag assignments", e);
            }
        }

        private void Warn(string message, Exception exception) =>
            _logger?.Log(DdLogLevel.Warn, $"{message} ({exception.GetType().Name}).");
    }
}
