using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Options;
using Mis.CommonHosting.Security.Vault;
using NUnit.Framework;

namespace Mis.CommonHosting.Tests;

[TestFixture]
public sealed class CachedVaultSecretResolverTests
{
    [Test]
    public async Task ResolveSecretAsync_WhenMainReturnsSecret_UpdatesEncryptedLocalCopy()
    {
        using var tempDirectory = new TempDirectory();
        var dataProtectionProvider = DataProtectionProvider.Create(tempDirectory.Path);
        var options = Options.Create(new FileVaultSecretResolverOptions
        {
            BackupFilePath = Path.Combine(tempDirectory.Path, "vault-backup.dat")
        });
        var localResolver = new FileVaultSecretResolver(options, dataProtectionProvider);
        var mainResolver = new DelegateVaultSecretResolver(
            (_, _) => Task.FromResult<string?>("fresh-secret"));
        var resolver = new CachedVaultSecretResolver(mainResolver, localResolver);

        string? value = await resolver.ResolveSecretAsync("service-key");
        byte[] encryptedContents = await File.ReadAllBytesAsync(options.Value.BackupFilePath);
        var reloadedResolver = new FileVaultSecretResolver(options, dataProtectionProvider);

        Assert.That(value, Is.EqualTo("fresh-secret"));
        Assert.That(System.Text.Encoding.UTF8.GetString(encryptedContents), Does.Not.Contain("fresh-secret"));
        Assert.That(await reloadedResolver.ResolveSecretAsync("service-key"), Is.EqualTo("fresh-secret"));
    }

    [Test]
    public async Task ResolveSecretAsync_WhenMainFails_FallsBackToLocalCopy()
    {
        using var tempDirectory = new TempDirectory();
        var dataProtectionProvider = DataProtectionProvider.Create(tempDirectory.Path);
        var options = Options.Create(new FileVaultSecretResolverOptions
        {
            BackupFilePath = Path.Combine(tempDirectory.Path, "vault-backup.dat")
        });
        var localResolver = new FileVaultSecretResolver(options, dataProtectionProvider);
        await localResolver.SetSecretAsync("service-key", "cached-secret");

        var mainResolver = new DelegateVaultSecretResolver(
            (_, _) => throw new InvalidOperationException("Vault unavailable."));
        var resolver = new CachedVaultSecretResolver(mainResolver, localResolver);

        string? value = await resolver.ResolveSecretAsync("service-key");

        Assert.That(value, Is.EqualTo("cached-secret"));
    }

    private sealed class DelegateVaultSecretResolver(
        Func<string, CancellationToken, Task<string?>> resolve) : IVaultSecretResolver
    {
        public Task<string?> ResolveSecretAsync(string vaultKey, CancellationToken cancellationToken = default)
            => resolve(vaultKey, cancellationToken);
    }

    private sealed class TempDirectory : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(
            System.IO.Path.GetTempPath(),
            $"hosting-tests-{Guid.NewGuid():N}");

        public TempDirectory()
        {
            Directory.CreateDirectory(Path);
        }

        public void Dispose()
        {
            Directory.Delete(Path, recursive: true);
        }
    }
}
