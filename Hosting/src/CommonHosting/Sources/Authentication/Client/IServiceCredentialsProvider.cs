using System.Threading;
using System.Threading.Tasks;

namespace Mis.CommonHosting.Authentication.Client;

public sealed record ServiceCredentials(string Username, string Password);

public interface IServiceCredentialsProvider
{
    ValueTask<ServiceCredentials> GetCredentialsAsync(CancellationToken cancellationToken = default);
}
