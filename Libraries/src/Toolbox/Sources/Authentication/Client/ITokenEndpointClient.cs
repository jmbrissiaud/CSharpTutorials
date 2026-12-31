using System;
using System.Threading;
using System.Threading.Tasks;

namespace Mis.Authentication.Client;

public sealed record TokenResponse(string AccessToken, TimeSpan Validity);

public interface ITokenEndpointClient
{
    Task<TokenResponse> RequestClientCredentialsAsync(string scope, CancellationToken ct = default);
}
