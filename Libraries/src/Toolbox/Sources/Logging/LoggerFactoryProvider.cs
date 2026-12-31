using System;
using Microsoft.Extensions.Logging;

namespace Mis.Logging;

public class LoggerFactoryProvider : ILoggerProvider
{
    private readonly ILoggerFactory innerLoggerFactory;

    public LoggerFactoryProvider(ILoggerFactory innerLoggerFactory)
    {
        this.innerLoggerFactory = innerLoggerFactory ?? throw new ArgumentNullException(nameof(innerLoggerFactory));
    }

    public ILogger CreateLogger(string categoryName)
    {
        return innerLoggerFactory.CreateLogger(categoryName);
    }

    public void Dispose()
    {
    }
}
