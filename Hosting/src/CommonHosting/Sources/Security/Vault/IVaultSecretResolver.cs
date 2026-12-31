using System.Threading;
using System.Threading.Tasks;

namespace Mis.CommonHosting.Security.Vault;

public interface IVaultSecretResolver
{
    Task<string?> ResolveSecretAsync(string vaultKey, CancellationToken cancellationToken = default);
}
