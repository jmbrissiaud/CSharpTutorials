using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;

namespace Mis.CommonHosting.Security.Vault;

public class CachedVaultSecretResolver : IVaultSecretResolver
{
    private readonly ILogger<CachedVaultSecretResolver>? logger;
    private readonly IVaultSecretResolver mainResolver;
    private readonly FileVaultSecretResolver localCopyResolver;


    public CachedVaultSecretResolver(
        IVaultSecretResolver main, 
        FileVaultSecretResolver localCopy, 
        ILogger<CachedVaultSecretResolver>? logger = null)
    {
        this.mainResolver = main ?? throw new ArgumentNullException(nameof(main));
        this.localCopyResolver = localCopy ?? throw new ArgumentNullException(nameof(localCopy));
        this.logger = logger;
    }

    public async Task<string?> ResolveSecretAsync(string vaultKey, CancellationToken cancellationToken = default)
    {
        string? secretValue = null;
        bool masterSucceeded = false;

        // 1. Attempt to query the master
        try
        {
            secretValue = await mainResolver.ResolveSecretAsync(vaultKey, cancellationToken);
            masterSucceeded = true;
        }
        catch (Exception ex)
        {
            // The master is unreachable (network outage, expired token, etc.)
            logger?.LogWarning(ex, "Unable to reach the Vault Main for key '{VaultKey}'. Falling back to the local cache.", vaultKey);
        }

        // 2. If the master responded and found a value, update the local copy
        if (masterSucceeded && secretValue != null)
        {
            try
            {
                // Store/update transparently in the local encrypted file
                await localCopyResolver.SetSecretAsync(vaultKey, secretValue, cancellationToken);
            }
            catch (Exception ex)
            {
                logger?.LogError(ex, "Failed to update the local copy for key '{VaultKey}'.", vaultKey);
            }

            return secretValue;
        }

        // 3. If the master failed (or did not find the key), look in the local backup cache
        logger?.LogInformation("Looking for key '{VaultKey}' in the local cache/backup copy.", vaultKey);
        
        return await localCopyResolver.ResolveSecretAsync(vaultKey, cancellationToken);
    }
}