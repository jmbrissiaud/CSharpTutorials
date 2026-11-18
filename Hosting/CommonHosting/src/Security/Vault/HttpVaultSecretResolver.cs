using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Options;

namespace Mis.CommonHosting.Security.Vault;

public class HttpVaultSecretResolver : IVaultSecretResolver
{
    private readonly HttpClient httpClient = new();
    private readonly string sourceUrlOrPath;

    private IDictionary<string, string>? secrets;

    public HttpVaultSecretResolver(IOptions<HttpVaultSecretResolverOptions> options)
    {
        var vaultOptions = options.Value;
        this.sourceUrlOrPath = vaultOptions.Url ?? "vault-mock.json";
        if (vaultOptions.Token != null)
        {
            httpClient.DefaultRequestHeaders.Add("Authorization", $"Bearer {vaultOptions.Token}");
        }
    }

    public async Task<string?> ResolveSecretAsync(string vaultKey, CancellationToken cancellationToken = default)
    {
        if (secrets == null)
        {
            string jsonContent;

            // Supports both HTTP(S) URLs and local file paths
            if (sourceUrlOrPath.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || 
                sourceUrlOrPath.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                jsonContent = await httpClient.GetStringAsync(sourceUrlOrPath, cancellationToken);
            }
            else
            {
                if (!File.Exists(sourceUrlOrPath))
                {
                    throw new FileNotFoundException($"The Vault mock file was not found: {sourceUrlOrPath}");
                }
                jsonContent = await File.ReadAllTextAsync(sourceUrlOrPath, cancellationToken);
            }

            // Deserialize the dictionary [GUID -> Secret]
            secrets = JsonSerializer.Deserialize<Dictionary<string, string>>(jsonContent, new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true
            });
        }

        if (secrets != null && secrets.TryGetValue(vaultKey, out var secretValue))
        {
            return secretValue;
        }

        // If the key is not found in the mock
        return null;
    }
}