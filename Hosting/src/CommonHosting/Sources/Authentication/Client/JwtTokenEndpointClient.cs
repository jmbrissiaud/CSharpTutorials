using System;
using System.IdentityModel.Tokens.Jwt;
using System.Net.Http;
using System.Net.Http.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Options;
using Mis.Authentication.Client;
using Mis.CommonHosting.Web.Rest.Mapping;

namespace Mis.CommonHosting.Authentication.Client;

public sealed class JwtTokenEndpointClient(
    HttpClient httpClient,
    IOptions<JwtTokenEndpointClientOptions> options,
    IServiceCredentialsProvider credentialsProvider,
    TimeProvider? timeProvider = null) : ITokenEndpointClient
{
    private readonly JwtTokenEndpointClientOptions options = options.Value;
    private readonly IServiceCredentialsProvider credentialsProvider = credentialsProvider;
    private readonly TimeProvider timeProvider = timeProvider ?? TimeProvider.System;

    public async Task<TokenResponse> RequestClientCredentialsAsync(
        string scope,
        CancellationToken ct = default)
    {
        ServiceCredentials credentials = await credentialsProvider.GetCredentialsAsync(ct);
        var payload = new LoginDto(credentials.Username, credentials.Password, scope);

        using var response = await httpClient.PostAsJsonAsync(options.TokenEndpoint, payload, ct);
        response.EnsureSuccessStatusCode();

        var body = await response.Content.ReadFromJsonAsync<AuthTokenResponseDto>(ct)
            ?? throw new InvalidOperationException("Empty response body from login endpoint.");

        if (string.IsNullOrWhiteSpace(body.AccessToken))
        {
            throw new InvalidOperationException("Login response did not contain an AccessToken.");
        }

        var expiresInSeconds = ExtractExpiresInSeconds(body.AccessToken, timeProvider.GetUtcNow())
            ?? Math.Max(10, options.RefreshSkew.TotalSeconds);

        return new TokenResponse(body.AccessToken, TimeSpan.FromSeconds(expiresInSeconds));
    }

    private static int? ExtractExpiresInSeconds(string jwt, DateTimeOffset now)
    {
        try
        {
            var handler = new JwtSecurityTokenHandler();
            if (!handler.CanReadToken(jwt))
            {
                return null;
            }

            var token = handler.ReadJwtToken(jwt);

            if (token.ValidTo <= DateTime.UnixEpoch)
            {
                return null;
            }

            var remainingSeconds = (int)Math.Floor((token.ValidTo - now.UtcDateTime).TotalSeconds);
            return remainingSeconds > 0 ? remainingSeconds : null;
        }
        catch
        {
            return null;
        }
    }
}
