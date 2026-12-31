using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Mis.CommonHosting;
using Mis.CommonHosting.Authentication.Client;
using Mis.CommonHosting.Configuration;
using Mis.CommonHosting.EntityFramework;
using Mis.CommonHosting.HostedServices;
using Mis.CommonHosting.Logging.ZLogger;
using Mis.Logging;
using Mis.Memory;
using Mis.ServerWebApplication.Authentication.Server;
using Mis.ServerWebApplication.Authorization;
using Mis.ServerWebApplication.Web;
using Mis.ServerWebApplication.Web.Grpc;
using Mis.ServerWebApplication.Web.Rest;
using Mis.ServerWebApplication.Web.Rest.Endpoints;

namespace Mis.ServerWebApplication;

public class Program
{
    // Purposely async for this tutorial, but the synchronous Main version is also available.
    public static async Task<int> Main(string[] args)
    {
        using var bootstrapLoggerFactory = BootstrapLoggerFactory.CreateBootstrapLoggerFactory();

        ILogger<Program> bootstrapLogger = bootstrapLoggerFactory.CreateLogger<Program>();
        ProxyLogger<Program> proxyLogger = new ProxyLogger<Program>(bootstrapLogger);

        ProgramHelper.CatchAndDumpUnhandledExceptions(proxyLogger);

        try
        {
            WebApplicationBuilder builder = WebApplication.CreateBuilder(new WebApplicationOptions
            {
                Args = args,
                ContentRootPath = AppContext.BaseDirectory
            });

            builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["AppContext:BaseDirectory"] = AppContext.BaseDirectory
            });
            await builder.Configuration.ResolveVariables(builder.Configuration);
            // Load additional configuration to override default settings. This allows for environment-specific configurations without re-delivering the application
            string? instanceConfigPath = builder.Configuration["InstanceConfigPath"];
            if (!string.IsNullOrEmpty(instanceConfigPath))
            {
                builder.Configuration.AddJsonFile(
                    path: instanceConfigPath,
                    optional: true
                );
            }

            // Target logger factory created here in case it requires some parameters in configuration
            using var targetLoggerFactory = LoggerFactory.Create(loggingBuilder =>
            {
                loggingBuilder.ClearProviders();
                // Setup logger with ZLogger (console and file)
                loggingBuilder.AddZLoggerInternal(builder);
            });
            // Refresh the logger with the final complete logger (with all providers and configurations)
            ILogger<Program> logger = targetLoggerFactory.CreateLogger<Program>();
            proxyLogger.SetLogger(logger);
            using var rollbackLogger = Disposable.Create(() => proxyLogger.SetLogger(bootstrapLogger));

            logger.LogInformation("***************************************************************");
            logger.LogInformation("*                         Rock & roll                         *");
            logger.LogInformation("***************************************************************");

            // Log the configuration at this point before resolving secrets without revealing them
            logger.LogInformation("Application is starting with the following configuration:\n{ConfigurationSnapshot}", ProgramHelper.ToFormattedString(ConfigurationSourceTracker.BuildHierarchicalJsonWithSources(builder.Configuration)));

            builder.Logging.ClearProviders();
            builder.Logging.AddLoggerFactory(targetLoggerFactory);

            // Retrieve locally stored secrets for the development environment.
            // See https://learn.microsoft.com/en-us/aspnet/core/security/app-secrets?view=aspnetcore-10.0&tabs=windows%2Cpowershell
            builder.Configuration.AddUserSecrets<Program>();
            // No hot reload is possible for secrets afterward
            await builder.Configuration.DecryptConfigurationTree(targetLoggerFactory);

            // Setup entity framework persistency
            builder.AddEntityFrameworkInternal();

            // Setup authentication and authorization
            builder.AddAuthenticationServerInternal();
            builder.Services.AddAuthorizationInternal();

            // Register services for global error management and logging
            builder.Services.AddProblemDetails();
            builder.Services.AddExceptionHandler<GlobalExceptionHandler>();

            // Register services for gRPC, REST and documentation (OpenAPI) controllers
            builder.ConfigureInternal();
            builder.Services.AddControllers();
            builder.Services.AddEndpointsApiExplorer();
            builder.Services.AddOpenApiInternal();

            builder.Services.AddEndPointsInternal();
            builder.AddGrpcInternal();

            // Register client side authentication used by below services
            string baseAddress = builder.Configuration["Url"] ?? throw new InvalidOperationException("'Url' is missing in configuration");
            builder.Services.AddAuthenticationClientInternal(builder.Environment, "JwtAuth", "User", "api.read");

            // Register hosted services for background processing and lifecycle events
            builder.Services.AddHostedServicesInternal(builder.Environment, new Uri(baseAddress), TimeSpan.FromSeconds(15));

            // Build the application
            await using (WebApplication host = builder.Build())
            {
                try
                {
                    logger.LogInformation("Initialize the application...");

                    // Init local DB to simulate a real remote distant persistency service
                    host.Services.EnsureDbIsCorrect();

                    // Register exception handling before authentication and authorization
                    // so exceptions from every subsequent request middleware are handled consistently.
                    if (host.Environment.IsDevelopment())
                    {
                        host.UseDeveloperExceptionPage();
                        host.MapOpenApiInternal();
                    }
                    else
                    {
                        host.UseExceptionHandler();
                    }

                    // To support both HTTP and HTTPS, we need to redirect HTTP to HTTPS. This is important for security, especially when dealing with authentication and sensitive data.
                    host.UseHttpsRedirection();

                    // Activate authentication and authorization middleware in the request pipeline
                    host.UseRateLimiter();
                    host.UseAuthentication();
                    host.UseAuthorization();

                    // Controllers mapping
                    host.MapControllersInternal();
                    host.MapGrpcInternal();

                    // Start the application
                    logger.LogInformation("Starting the application...");
                    // Don't use RunAsync if you want to control host disposal. RunAsync is extension method that dispose host before returning
                    await host.StartAsync();
                    await host.WaitForShutdownAsync();
                    logger.LogInformation("Terminating the application...");
                }
                catch (Exception ex)
                {
                    logger.LogCritical(ex, "Application terminated unexpectedly");
                    Environment.ExitCode = 1;
                }
            }
            logger.LogInformation("***************************************************************");
            logger.LogInformation("*                          I'll be back                       *");
            logger.LogInformation("***************************************************************");

            if (Environment.ExitCode != 0)
            {
                return 1;
            }
        }
        catch (Exception ex)
        {
            // Here, the host and corresponding logger have already been disposed.
            bootstrapLogger.LogCritical(ex, "Application terminated unexpectedly");
            Environment.ExitCode = 1;
        }

        return Environment.ExitCode == 0 ? 0 : 1;
    }
}
