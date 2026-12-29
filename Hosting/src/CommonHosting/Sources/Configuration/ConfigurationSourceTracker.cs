using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Configuration;

namespace Mis.CommonHosting.Configuration;

using SensitivePredicateFunc = Func<IConfiguration /*configuration*/, string /*currentKey*/, string? /*currentValue*/, bool>;

public static class ConfigurationSourceTracker
{
    private static readonly string[] SensitiveKeywords = new[] 
    { 
        "password", "secret", "key", "token", "pwd",
        "credential", "private", "certificate", "authorization"
    };

    public static SensitivePredicateFunc DefaultSensitivePredicate = (_, key, _) =>
    {
        bool isConnectionString = key.StartsWith("ConnectionStrings:", StringComparison.OrdinalIgnoreCase);
        bool containsSensitiveKeyword = SensitiveKeywords.Any(k =>
            key.Contains(k, StringComparison.OrdinalIgnoreCase));

        return isConnectionString || containsSensitiveKeyword;
    };

    public static JsonObject BuildHierarchicalJsonWithSources(IConfiguration configuration, SensitivePredicateFunc? isSensitive = null)
    {
        isSensitive ??= DefaultSensitivePredicate;
        var root = new JsonObject();

        // 1. Retrieve the configuration root to access providers.
        if (configuration is not IConfigurationRoot configRoot)
        {
            throw new ArgumentException("The configuration object must be an IConfigurationRoot.", nameof(configuration));
        }

        // 2. Temporarily store the effective value and source provider for each key.
        var configDetails = new Dictionary<string, (string? Value, string Source)>(StringComparer.OrdinalIgnoreCase);

        // Later providers override earlier providers in .NET configuration precedence.
        foreach (var provider in configRoot.Providers)
        {
            string sourceName = provider.ToString() ?? "Unknown Source";

            // Retrieve every key managed by this provider.
            foreach (var key in GetKeys(provider, null))
            {
                if (provider.TryGet(key, out var value) && value != null)
                {
                    // The last provider that supplies the key wins.
                    configDetails[key] = (value, sourceName);
                }
            }
        }

        // 3. Sort keys alphabetically for a readable snapshot.
        var sortedEntries = configDetails
            .Where(kvp => !string.IsNullOrEmpty(kvp.Key))
            .OrderBy(kvp => kvp.Key, StringComparer.OrdinalIgnoreCase);

        // 4. Build the hierarchical JSON tree.
        foreach (var kvp in sortedEntries)
        {
            var segments = kvp.Key.Split(':');
            JsonObject current = root;

            for (int i = 0; i < segments.Length - 1; i++)
            {
                string segment = segments[i];
                if (!current.ContainsKey(segment) || current[segment] is not JsonObject)
                {
                    current[segment] = new JsonObject();
                }
                current = (JsonObject)current[segment]!;
            }

            string leafKey = segments[^1];
            bool isSensitiveEntry = isSensitive(configuration, kvp.Key, kvp.Value.Value);
            string? displayValue = isSensitiveEntry ? "*****" : kvp.Value.Value;
            string sourceName = kvp.Value.Source;

            // Store the display value and its source instead of a plain string.
            var leafObject = new JsonObject
            {
                ["Value"] = displayValue,
                ["Source"] = sourceName
            };

            current[leafKey] = leafObject;
        }

        return root;
    }

    // Recursively extracts every key managed by an IConfigurationProvider.
    private static IEnumerable<string> GetKeys(IConfigurationProvider provider, string? parentPath)
    {
        return provider.GetChildKeys(Enumerable.Empty<string>(), parentPath)
            .SelectMany(key => 
            {
                string path = parentPath == null ? key : $"{parentPath}:{key}";
                return new[] { path }.Concat(GetKeys(provider, path));
            });
    }
}