using System;
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Hosting;

namespace Mis.ServerWebApplication.Web;

public static class WebExtensions
{
    public static WebApplicationBuilder ConfigureInternal(this WebApplicationBuilder builder)
    {
        if (builder.Environment.IsDevelopment())
        {
            builder.WebHost.ConfigureKestrel(options =>
            {
                options.ConfigureHttpsDefaults(httpsOptions =>
                {
                    httpsOptions.ServerCertificate = CreateSelfSignCertificate();
                });
            });
        }
        
        return builder;
    }

    private static X509Certificate2 CreateSelfSignCertificate()
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest(
            "CN=localhost", 
            rsa, 
            HashAlgorithmName.SHA256, 
            RSASignaturePadding.Pkcs1
        );

        request.CertificateExtensions.Add(
            new X509BasicConstraintsExtension(false, false, 0, true));

        request.CertificateExtensions.Add(
            new X509KeyUsageExtension(
                X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment, 
                true));

        request.CertificateExtensions.Add(
            new X509EnhancedKeyUsageExtension(
                new OidCollection { new Oid("1.3.6.1.5.5.7.3.1") }, // Authentification serveur
                true));

        var sanBuilder = new SubjectAlternativeNameBuilder();
        sanBuilder.AddDnsName("localhost");
        sanBuilder.AddIpAddress(IPAddress.Loopback); // 127.0.0.1
        request.CertificateExtensions.Add(sanBuilder.Build());

        using var tempCertificate = request.CreateSelfSigned(
            DateTimeOffset.UtcNow.AddDays(-1),
            DateTimeOffset.UtcNow.AddYears(1)
        );

        // Temporary export to PFX format with a password (required for .NET 10+)
        string pfxPassword = Guid.NewGuid().ToString();
        var pfxBytes = tempCertificate.Export(X509ContentType.Pfx, pfxPassword);

        var kestrelCertificate = X509CertificateLoader.LoadPkcs12(
            pfxBytes, 
            pfxPassword, 
            X509KeyStorageFlags.PersistKeySet | X509KeyStorageFlags.Exportable
        );

        return kestrelCertificate;
    }
}