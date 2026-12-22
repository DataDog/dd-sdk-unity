// Unless explicitly stated otherwise all files in this repository are licensed under the Apache License Version 2.0.
// This product includes software developed at Datadog (https://www.datadoghq.com/).
// Copyright 2026-Present Datadog, Inc.

using System;
using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Datadog.Unity.Flags
{
    /// <summary>
    /// The last fetched assignments of one flags client, and their file format.
    /// </summary>
    internal sealed class FlagsCacheEntry
    {
        /// <summary>
        /// Increase this when an older SDK would misread the file. A file with another version is ignored.
        /// </summary>
        internal const int FormatVersion = 1;

        private const string FormatVersionField = "formatVersion";
        private const string ScopeField = "scope";
        private const string ContextField = "context";
        private const string FlagSelectionField = "flagSelection";
        private const string FetchedAtField = "fetchedAt";
        private const string ResponseField = "response";

        public readonly FlagsCacheKey Key;

        /// <summary>When the request started, in Unix milliseconds.</summary>
        public readonly long FetchedAt;

        /// <summary>
        /// The flags of the response, in the shape that <see cref="PrecomputeAssignmentsFetcher"/> parses.
        /// </summary>
        public readonly string Response;

        private FlagsCacheEntry(FlagsCacheKey key, long fetchedAt, string response)
        {
            Key = key;
            FetchedAt = fetchedAt;
            Response = response;
        }

        /// <summary>
        /// Creates an entry from a response body. Returns null when the body has no flags object.
        /// Only the flags are kept, because the rest of the body contains the targeting key.
        /// </summary>
        public static FlagsCacheEntry FromResponse(FlagsCacheKey key, long fetchedAt, string responseBody)
        {
            JToken flags;
            try
            {
                flags = Parse(responseBody).SelectToken("data.attributes.flags");
            }
            catch (JsonException)
            {
                return null;
            }

            if (!(flags is JObject))
            {
                return null;
            }

            var response = new JObject
            {
                ["data"] = new JObject { ["attributes"] = new JObject { ["flags"] = flags } },
            };
            return new FlagsCacheEntry(key, fetchedAt, response.ToString(Formatting.None));
        }

        // Explicit fields need no reflection, so managed code stripping cannot change the format.
        public string Serialize() => new JObject
        {
            [FormatVersionField] = FormatVersion,
            [ScopeField] = Key.Scope,
            [ContextField] = Key.Context,
            [FlagSelectionField] = Key.FlagSelection,
            [FetchedAtField] = FetchedAt,
            [ResponseField] = Response,
        }.ToString(Formatting.None);

        /// <summary>
        /// Reads a serialized entry. Returns null when it has another format version.
        /// </summary>
        /// <exception cref="JsonException">The text is not a valid entry.</exception>
        public static FlagsCacheEntry Deserialize(string text)
        {
            var file = Parse(text);
            if (Read<long>(file, FormatVersionField, JTokenType.Integer) != FormatVersion)
            {
                return null;
            }

            var flagSelection = file[FlagSelectionField];
            return new FlagsCacheEntry(
                new FlagsCacheKey(
                    Read<string>(file, ScopeField, JTokenType.String),
                    Read<string>(file, ContextField, JTokenType.String),
                    flagSelection?.Type == JTokenType.Null
                        ? null
                        : Read<string>(file, FlagSelectionField, JTokenType.String)),
                Read<long>(file, FetchedAtField, JTokenType.Integer),
                Read<string>(file, ResponseField, JTokenType.String));
        }

        private static T Read<T>(JObject file, string field, JTokenType type)
        {
            var token = file[field];
            if (token?.Type != type)
            {
                throw new JsonSerializationException($"Invalid cache field: {field}.");
            }

            try
            {
                return token.Value<T>();
            }
            catch (Exception e) when (e is OverflowException || e is InvalidCastException)
            {
                // The number does not fit in T.
                throw new JsonSerializationException($"Invalid cache field: {field}.", e);
            }
        }

        private static JObject Parse(string json)
        {
            // Keep date-like strings as text, so that a flag value does not change.
            using var reader = new JsonTextReader(new StringReader(json ?? string.Empty))
            {
                DateParseHandling = DateParseHandling.None,
            };
            var result = JObject.Load(reader);
            if (reader.Read())
            {
                throw new JsonReaderException("Unexpected content after the JSON object.");
            }

            return result;
        }
    }
}
