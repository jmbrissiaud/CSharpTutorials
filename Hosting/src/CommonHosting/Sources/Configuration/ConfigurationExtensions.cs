using System;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Mis.CommonHosting.Security.Vault;
using Mis.CommonHosting.Security.Crypt;
using Mis.Logging;
using Mis.Text;

namespace Mis.CommonHosting.Configuration;

public static class ConfigurationExtensions
{
    /// <summary>
    /// Scans the configuration tree and resolves placeholder variables (e.g., [ENV_VARIABLE]) 
    /// using available environment variables or upstream configuration sources.
    /// </summary>
    /// <param name="configuration">The configuration instance to process.</param>
    /// <param name="reference">The configuration instance containing all resolution keys. Could be same as configuration</param>
    /// <returns>The configuration instance for fluent chaining.</returns>
    public static async Task<IConfiguration> ResolveVariables(this IConfiguration configuration, IConfiguration reference, CancellationToken cancellationToken = default)
    {
        await configuration.ResolveAllSecretsAsync(CreateVariableMappers(reference), cancellationToken);
        return configuration;
    }

    public static Task<string> ResolveVariableValueAsync(
        this IConfiguration reference,
        string value,
        CancellationToken cancellationToken = default)
        => MapAsync(value, CreateVariableMappers(reference), cancellationToken: cancellationToken);

    /// <summary>
    /// Traverses the configuration tree to automatically locate and decrypt encrypted entries 
    /// </summary>
    /// <param name="configuration">The configuration instance to process.</param>
    /// <returns>The configuration instance for fluent chaining.</returns>
    public static async Task DecryptConfigurationTree(this IConfiguration configuration, ILoggerFactory loggerFactory, CancellationToken cancellationToken = default)
    {
        var serviceCollection = new ServiceCollection();

        serviceCollection.AddSingleton(configuration);

        serviceCollection.AddLogging(options =>
        {
            options.AddLoggerFactory(loggerFactory);
        });

        serviceCollection.AddDataProtection();

        IConfiguration aesConfig = await configuration.GetSection(AesEncryptionOptions.SectionName).ResolveVariables(configuration, cancellationToken);
        serviceCollection.AddOptions<AesEncryptionOptions>()
            .Bind(aesConfig);
        serviceCollection.AddSingleton<IConfigurationCryptoService, AesConfigurationCryptoService>();

        IConfiguration httpVaultConfig = await configuration.GetSection(HttpVaultSecretResolverOptions.SectionName).ResolveVariables(configuration, cancellationToken);
        serviceCollection.AddOptions<HttpVaultSecretResolverOptions>()
            .Bind(httpVaultConfig);
        serviceCollection.AddSingleton<IVaultSecretResolver, HttpVaultSecretResolver>();

        IConfiguration fileVaultConfig = await configuration.GetSection(FileVaultSecretResolverOptions.SectionName).ResolveVariables(configuration, cancellationToken);
        serviceCollection.AddOptions<FileVaultSecretResolverOptions>()
            .Bind(fileVaultConfig);
        serviceCollection.AddSingleton<FileVaultSecretResolver>();

        using var serviceProvider = serviceCollection.BuildServiceProvider();

        IConfigurationCryptoService cryptoService = serviceProvider.GetRequiredService<IConfigurationCryptoService>(); // Instantiation of registered class
        CachedVaultSecretResolver compositeResolver = ActivatorUtilities.CreateInstance<CachedVaultSecretResolver>(serviceProvider); // Instantiation of non registered class

        PatternMapper[] mappers =
        [
            new PatternMapper(new Regex(@"\[([^\]]+)\]"), (variable) => configuration[variable]),
            new PatternMapper(new Regex(@"Secret.Encoded\(([^)]+)\)"), (variable) => cryptoService.Decrypt(variable)),
            new PatternMapper(new Regex(@"Secret.Vault\(([^)]+)\)"), compositeResolver.ResolveSecretAsync),
        ];

        await configuration.ResolveAllSecretsAsync(mappers, cancellationToken);
    }

    public static async Task ResolveAllSecretsAsync(this IConfiguration configuration, 
        PatternMapper[] mappers,
        CancellationToken cancellationToken = default)
    {
        await WalkSectionAsync(configuration, mappers, cancellationToken);
    }

    private static async Task WalkSectionAsync(
        IConfiguration configuration, 
        PatternMapper[] mappers,
        CancellationToken cancellationToken = default)
    {
        const int maxIterations = 10;
        foreach (var section in configuration.GetChildren())
        {
            if (section.Value != null)
                section.Value = await MapAsync(section.Value, mappers, maxIterations, cancellationToken);

            // Recursive descent through the tree
            await WalkSectionAsync(section, mappers, cancellationToken);
        }
    }

    public static async Task<string> MapAsync(string value,
        PatternMapper[] mappers,
        int maxIterations = 10,
        CancellationToken cancellationToken = default)
    {
        string current = value;
        bool hasChanged;
        int iteration = 0;
        do
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (iteration >= maxIterations)
            {
                throw new InvalidOperationException($"Unable to map value[{value}]. Max iteration [{maxIterations}] reached with current result[{current}]. Check for circular references.");
            }
            hasChanged = false;
            string previous = current;

            // Do not parallelize !
            foreach (var mapper in mappers)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (mapper.IsAsync)
                    current = await mapper.MapAsync(current, cancellationToken);
                else
                    current = mapper.Map(current, cancellationToken);
            }
            hasChanged = current != previous;
            ++iteration;
        }
        while (hasChanged);
        return current;
    }

    private static PatternMapper[] CreateVariableMappers(IConfiguration reference)
        =>
        [
            new PatternMapper(new Regex(@"\[([^\]]+)\]"), variable => reference[variable]),
        ];
}