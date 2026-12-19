using System;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Mis.Logging;

public static class LoggingExtensions
{
    public static ILoggingBuilder AddLoggerFactory(
        this ILoggingBuilder builder, 
        ILoggerFactory innerLoggerFactory)
    {
        builder.Services.AddSingleton<ILoggerProvider>(
            _ => new LoggerFactoryProvider(innerLoggerFactory));
        
        return builder;
    }
    
    public static void AddFilterWithMultipleProviders<TProvider>(this ILoggingBuilder builder,
        string categoryKey,
        LogLevel logLevel,
        bool suppressFromOtherProviders = true)
        where TProvider : ILoggerProvider
    {
        ArgumentNullException.ThrowIfNull(builder);
        
        builder.AddFilter<TProvider>(category: categoryKey, logLevel);
        builder.AddFilter<TProvider>(category: null, LogLevel.None);
        if (suppressFromOtherProviders)
        {
            builder.AddFilter(category: categoryKey, LogLevel.None);
        }
    }

    public static LogLevel ResolveLogLevel(this IConfiguration configuration,
        string categoryKey,
        LogLevel defaultLevel = LogLevel.Information)
    {
        IConfigurationSection logLevelSection = configuration.GetSection("Logging:LogLevel");

        string? current = categoryKey;
        while (!string.IsNullOrWhiteSpace(current))
        {
            if (logLevelSection[current] is not null)
            {
                return logLevelSection.GetValue<LogLevel>(current);
            }

            int lastDot = current.LastIndexOf('.');
            current = lastDot > 0 ? current[..lastDot] : null;
        }

        return logLevelSection["Default"] is not null
            ? logLevelSection.GetValue<LogLevel>("Default")
            : defaultLevel;
    }
}