using System;
using System.Collections.Generic;
using Microsoft.Extensions.Configuration;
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

namespace Mis.ServerHostApplication;

public class Program
{
    // For a async equivalent look at ServerWebApplication
    public static int Main(string[] args)
    {
        using var bootstrapLoggerFactory = BootstrapLoggerFactory.CreateBootstrapLoggerFactory();

        ILogger<Program> bootstrapLogger = bootstrapLoggerFactory.CreateLogger<Program>();
        ProxyLogger<Program> proxyLogger = new ProxyLogger<Program>(bootstrapLogger);

        ProgramHelper.CatchAndDumpUnhandledExceptions(proxyLogger);

        try
        {
            HostApplicationBuilder builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
            {
                Args = args,
                ContentRootPath = AppContext.BaseDirectory
            });

            builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["AppContext:BaseDirectory"] = AppContext.BaseDirectory
            });
            builder.Configuration.ResolveVariables(builder.Configuration).GetAwaiter().GetResult();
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
            builder.Configuration.DecryptConfigurationTree(targetLoggerFactory).GetAwaiter().GetResult();

            // Setup entity framework persistency
            builder.AddEntityFrameworkInternal();

            // Register client side authentication used by below services
            string baseAddress = builder.Configuration["Url"] ?? throw new InvalidOperationException("'Url' is missing in configuration");
            builder.Services.AddAuthenticationClientInternal(builder.Environment, "JwtAuth", "User", "api.read");

            // Register hosted services for background processing and lifecycle events
            builder.Services.AddHostedServicesInternal(builder.Environment, new Uri(baseAddress), TimeSpan.FromSeconds(15));

            // Build the application
            using (IHost host = builder.Build())
            {
                try
                {
                    logger.LogInformation("Initialize the application...");

                    // Init local DB to simulate a real remote distant persistency service
                    host.Services.EnsureDbIsCorrect();

                    // Start the application
                    logger.LogInformation("Starting the application...");
                    host.Run();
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
