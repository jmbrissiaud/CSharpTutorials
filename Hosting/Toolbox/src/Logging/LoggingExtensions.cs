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
}