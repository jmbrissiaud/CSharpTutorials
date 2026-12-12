using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Mis.CommonHosting.Security.Vault;

public class FileVaultSecretResolver : IVaultSecretResolver
{
    private readonly ILogger<FileVaultSecretResolver>? logger;
    private readonly string filePath;
    private readonly IDataProtector protector;
    private Dictionary<string, string> secrets = new();
    private bool isLoaded = false;
    private readonly SemaphoreSlim semaphore = new(1, 1);

    // Inject IDataProtectionProvider via DI (or create one on the fly)
    public FileVaultSecretResolver(IOptions<FileVaultSecretResolverOptions> options, IDataProtectionProvider dataProtectionProvider, ILogger<FileVaultSecretResolver>? logger = null)
    {
        var vaultOptions = options.Value;
        if (string.IsNullOrWhiteSpace(vaultOptions.BackupFilePath))
            throw new ArgumentNullException(nameof(vaultOptions.BackupFilePath));
            
        this.logger = logger;
        this.filePath = vaultOptions.BackupFilePath;
        // Create a unique "purpose" for this component to isolate encryption
        protector = dataProtectionProvider.CreateProtector("FileVaultSecretResolver.v1");
    }

    private async Task EnsureLoadedAsync(CancellationToken cancellationToken = default)
    {
        if (isLoaded) return;

        await semaphore.WaitAsync(cancellationToken);
        try
        {
            if (isLoaded) return;

            if (File.Exists(filePath))
            {
                byte[] encryptedBytes = await File.ReadAllBytesAsync(filePath, cancellationToken);
                if (encryptedBytes.Length > 0)
                {
                    try
                    {
                        // Cross-platform decryption managed by ASP.NET Core Data Protection
                        byte[] decryptedBytes = protector.Unprotect(encryptedBytes);
                        string jsonContent = global::System.Text.Encoding.UTF8.GetString(decryptedBytes);
                        
                        secrets = JsonSerializer.Deserialize<Dictionary<string, string>>(jsonContent) 
                                   ?? new Dictionary<string, string>();
                    }
                    catch (Exception ex)
                    {
                        logger?.LogError(ex, $"Unable to load {filePath}. File will be dropped");
                    }
                }
            }
            isLoaded = true;
        }
        finally
        {
            semaphore.Release();
        }
    }

    public async Task<string?> ResolveSecretAsync(string vaultKey, CancellationToken cancellationToken = default)
    {
        await EnsureLoadedAsync(cancellationToken);

        lock (secrets)
        {
            return secrets.TryGetValue(vaultKey, out var value) ? value : null;
        }
    }

    public async Task SetSecretAsync(string vaultKey, string secretValue, CancellationToken cancellationToken = default)
    {
        await EnsureLoadedAsync(cancellationToken);

        lock (secrets)
        {
            secrets[vaultKey] = secretValue;
        }

        await SaveAsync(cancellationToken);
    }

    public async Task SaveAsync(CancellationToken cancellationToken = default)
    {
        await semaphore.WaitAsync(cancellationToken);
        try
        {
            string jsonContent;
            lock (secrets)
            {
                jsonContent = JsonSerializer.Serialize(secrets, new JsonSerializerOptions { WriteIndented = true });
            }

            byte[] plainBytes = global::System.Text.Encoding.UTF8.GetBytes(jsonContent);

            // Secure cross-platform encryption
            byte[] encryptedBytes = protector.Protect(plainBytes);

            await File.WriteAllBytesAsync(filePath, encryptedBytes, cancellationToken);
        }
        finally
        {
            semaphore.Release();
        }
    }
}