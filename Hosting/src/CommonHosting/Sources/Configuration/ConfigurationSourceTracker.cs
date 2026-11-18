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
        "password", "secret", "key", "token", "connectionstring", "pwd" 
    };


    public static SensitivePredicateFunc DefaultSensitivePredicate = (_, key, _) =>
    {
        return SensitiveKeywords.Any(k => key.Contains(k, StringComparison.OrdinalIgnoreCase));
    };

    public static JsonObject BuildHierarchicalJsonWithSources(IConfiguration configuration, SensitivePredicateFunc? isSensitive = null)
    {
        isSensitive ??= DefaultSensitivePredicate;
        var root = new JsonObject();

        // 1. Récupération de la racine pour accéder aux providers
        if (configuration is not IConfigurationRoot configRoot)
        {
            throw new ArgumentException("L'objet configuration doit être un IConfigurationRoot.", nameof(configuration));
        }

        // 2. Dictionnaire temporaire pour stocker la paire (Valeur, Source) par clé
        var configDetails = new Dictionary<string, (string? Value, string Source)>(StringComparer.OrdinalIgnoreCase);

        // On parcourt les providers dans l'ordre inverse pour respecter la hiérarchie de surcharge .NET
        // (du moins prioritaire au plus prioritaire, ou inversement selon ce qu'on souhaite écraser)
        foreach (var provider in configRoot.Providers)
        {
            string sourceName = provider.ToString() ?? "Unknown Source";

            // Récupération de toutes les clés gérées par ce provider spécifique
            foreach (var key in GetKeys(provider, null))
            {
                if (provider.TryGet(key, out var value) && value != null)
                {
                    // Le dernier provider qui fournit la clé l'emporte (comportement standard de .NET)
                    configDetails[key] = (value, sourceName);
                }
            }
        }

        // 3. Tri alphabétique des clés pour un rendu propre
        var sortedEntries = configDetails
            .Where(kvp => !string.IsNullOrEmpty(kvp.Key))
            .OrderBy(kvp => kvp.Key, StringComparer.OrdinalIgnoreCase);

        // 4. Construction de l'arbre JSON hiérarchique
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
            bool isSensitiveEntry = isSensitive(configuration, leafKey, kvp.Value.Value);
            string? displayValue = isSensitiveEntry ? "*****" : kvp.Value.Value;
            string sourceName = kvp.Value.Source;

            // On stocke un objet contenant la valeur et sa source au lieu d'une simple chaîne
            var leafObject = new JsonObject
            {
                ["Value"] = displayValue,
                ["Source"] = sourceName
            };

            current[leafKey] = leafObject;
        }

        return root;
    }

    // Méthode d'assistance pour extraire récursivement les clés d'un IConfigurationProvider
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