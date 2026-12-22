// Unless explicitly stated otherwise all files in this repository are licensed under the Apache License Version 2.0.
// This product includes software developed at Datadog (https://www.datadoghq.com/).
// Copyright 2026-Present Datadog, Inc.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace Datadog.Unity.Flags
{
    /// <summary>
    /// Identifies the request that cached assignments belong to. Cached assignments are usable only
    /// when every part is equal. The parts are SHA-256 digests, so the client token, targeting key
    /// and attributes are not stored. A digest of a predictable value can still be guessed.
    /// </summary>
    internal sealed class FlagsCacheKey : IEquatable<FlagsCacheKey>
    {
        /// <summary>Digest of the site, environment, client token and custom endpoint.</summary>
        public readonly string Scope;

        /// <summary>Digest of the targeting key and attributes.</summary>
        public readonly string Context;

        /// <summary>Digest of the flag selection, or null when all flags are requested.</summary>
        public readonly string FlagSelection;

        internal FlagsCacheKey(string scope, string context, string flagSelection)
        {
            Scope = scope;
            Context = context;
            FlagSelection = flagSelection;
        }

        public static FlagsCacheKey Create(
            DatadogSite site,
            string env,
            string clientToken,
            string customFlagsEndpoint,
            CanonicalFlagSelection flagSelection,
            FlagsEvaluationContext context)
        {
            var contextParts = new List<string> { context.TargetingKey };
            foreach (var attribute in context.Attributes.OrderBy(a => a.Key, StringComparer.Ordinal))
            {
                contextParts.Add(attribute.Key);
                contextParts.Add(attribute.Value);
            }

            return new FlagsCacheKey(
                scope: Digest(new[] { site.ToString(), env, clientToken, customFlagsEndpoint }),
                context: Digest(contextParts),
                flagSelection: flagSelection == null
                    ? null
                    : Digest(new[] { Digest(flagSelection.Tags), Digest(flagSelection.KeyPatterns) }));
        }

        public bool Equals(FlagsCacheKey other) =>
            other != null
            && Scope == other.Scope
            && Context == other.Context
            && FlagSelection == other.FlagSelection;

        public override bool Equals(object obj) => Equals(obj as FlagsCacheKey);

        public override int GetHashCode() => HashCode.Combine(Scope, Context, FlagSelection);

        /// <summary>
        /// Returns the lowercase hexadecimal SHA-256 digest of the parts. Each part has a length prefix,
        /// so moving a character between parts changes the digest. Null and empty parts are equal.
        /// </summary>
        internal static string Digest(IEnumerable<string> parts)
        {
            using var buffer = new MemoryStream();
            using var writer = new BinaryWriter(buffer);
            foreach (var part in parts)
            {
                var bytes = Encoding.UTF8.GetBytes(part ?? string.Empty);
                writer.Write(bytes.Length);
                writer.Write(bytes);
            }

            writer.Flush();
            using var sha256 = SHA256.Create();
            var digest = new StringBuilder(64);
            foreach (var value in sha256.ComputeHash(buffer.ToArray()))
            {
                digest.Append(value.ToString("x2"));
            }

            return digest.ToString();
        }
    }
}
