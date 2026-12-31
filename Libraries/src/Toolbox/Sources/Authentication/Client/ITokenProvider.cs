using System.Threading;
using System.Threading.Tasks;

namespace Mis.Authentication.Client;

public interface ITokenProvider
{
    Task<string> GetTokenAsync(string scope, CancellationToken cancellationToken = default);
    Task<string> RefreshTokenAsync(string scope, string? failedToken = null, CancellationToken cancellationToken = default);
}
