using System;
using System.Net.Mime;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Net.Http.Headers;
using Mis.Authentication.Client;
using Mis.CommonHosting.Authentication.Client;
using Mis.CommonHosting.Net;
using static Mis.CommonHosting.Protos.AppService;

namespace Mis.CommonHosting.HostedServices;

public static class HostedServicesExtensions
{
    public static IServiceCollection AddHostedServicesInternal(this IServiceCollection services, IHostEnvironment env, Uri baseUri, TimeSpan restTimeout)
    {
        bool isLocalhost = baseUri.IsLocalhost();

        // Used for REST
        var httpClientBuilder = services.AddHttpClient(DummyBackgroundService.HttpClientServiceProviderKey, client =>
        {
            client.BaseAddress = baseUri;
            client.Timeout = restTimeout;
            client.DefaultRequestHeaders.Add(HeaderNames.Accept, MediaTypeNames.Application.Json);
        });
        if (env.IsDevelopment() && isLocalhost)
        {
            httpClientBuilder = httpClientBuilder.ConfigurePrimaryHttpMessageHandler(NetExtensions.AcceptLocalhostCertificateHttpMessageHandler);
        }
        httpClientBuilder.AddHttpMessageHandler<BearerTokenDelegatingHandler>();


        // Used for Grpc
        httpClientBuilder = services.AddGrpcClient<AppServiceClient>(options =>
        {
            options.Address = baseUri;
        });
        if (env.IsDevelopment() && isLocalhost)
        {
            httpClientBuilder.ConfigurePrimaryHttpMessageHandler(NetExtensions.AcceptLocalhostCertificateHttpMessageHandler);
        }
        httpClientBuilder.AddCallCredentials(async (context, metadata, serviceProvider) =>
        {
            var tokenProvider = serviceProvider.GetRequiredService<BearerTokenDelegatingHandler>();
            var token = await tokenProvider.GetTokenAsync(context.CancellationToken);

            metadata.Add(HeaderNames.Authorization, $"{JwtBearerDefaults.AuthenticationScheme} {token}");
        });

        // Order of registration matters: the first registered service will be started first and stopped last.
        services.AddHostedService<DummyHostedService>();
        services.AddHostedService<DummyBackgroundService>();

        return services;
    }
}