using System;
using System.Net.Http;
using System.Net.Security;
using System.Security.Cryptography.X509Certificates;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Mis.CommonHosting.Net;

public static class NetExtensions
{
    public static bool IsLocalhost(this Uri uri)
    {
        return uri.IsLoopback
            || string.Equals(uri.Host, "localhost", StringComparison.OrdinalIgnoreCase);
    }

    public static HttpMessageHandler AcceptLocalhostCertificateHttpMessageHandler(IServiceProvider sp)
    {
        var handler = new HttpClientHandler();

        var logger = sp.GetRequiredService<ILoggerFactory>().CreateLogger("ApiClient.Ssl");
        logger.LogWarning("Accepting self-signed SSL certificates for localhost. Do not use this on non-local environments.");

        handler.ServerCertificateCustomValidationCallback = AcceptLocalhostCertificate;

        return handler;
    }

    private static bool AcceptLocalhostCertificate(
        HttpRequestMessage request,
        X509Certificate2? certificate,
        X509Chain? chain,
        SslPolicyErrors sslPolicyErrors)
    {
        // Validation standard si aucun problème SSL
        if (sslPolicyErrors == SslPolicyErrors.None)
        {
            return true;
        }

        // N'accepte les erreurs de certificat que pour la requête ciblant localhost / loopback
        Uri? targetUri = request.RequestUri;
        return targetUri is not null && targetUri.IsLocalhost();
    }
}
