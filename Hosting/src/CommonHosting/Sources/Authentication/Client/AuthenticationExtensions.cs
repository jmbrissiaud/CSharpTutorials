using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Mis.Authentication.Client;
using Mis.CommonHosting.Net;

namespace Mis.CommonHosting.Authentication.Client;

public static class AuthenticationExtensions
{
    public static IServiceCollection AddAuthenticationClientInternal(this IServiceCollection services, IHostEnvironment env, string authClientOptionsConfigKey, string userLogin, string tokenRequiredScope)
    {
        // Completely dump and unsafe, but for tutorial purpose
        services.AddSingleton<IServiceCredentialsProvider>(
            _ => new FuncServiceCredentialsProvider(
                _ => ValueTask.FromResult(new ServiceCredentials(userLogin, userLogin))));

        services.AddOptions<JwtTokenEndpointClientOptions>()
            .BindConfiguration(authClientOptionsConfigKey)
            .Validate(o => o.TokenEndpoint is not null, "TokenEndpoint is required.")
            .ValidateOnStart();

        var httpClientBuilder = services.AddHttpClient<ITokenEndpointClient, JwtTokenEndpointClient>();
        if (env.IsDevelopment())
        {
            httpClientBuilder.ConfigurePrimaryHttpMessageHandler(NetExtensions.AcceptLocalhostCertificateHttpMessageHandler);
        }

        services.AddSingleton<ITokenProvider, TokenProvider>();

        services.AddTransient(sp =>
        {
            var provider = sp.GetRequiredService<ITokenProvider>();
            return new BearerTokenDelegatingHandler(provider, scope: tokenRequiredScope);
        });
        
        return services;
    }
}

file sealed class FuncServiceCredentialsProvider(
    Func<CancellationToken, ValueTask<ServiceCredentials>> factory) : IServiceCredentialsProvider
{
    public ValueTask<ServiceCredentials> GetCredentialsAsync(CancellationToken cancellationToken = default)
        => factory(cancellationToken);
}
