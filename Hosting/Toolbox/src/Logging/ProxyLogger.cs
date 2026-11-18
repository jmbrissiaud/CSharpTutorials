using System;
using Microsoft.Extensions.Logging;

namespace Mis.Logging;

public class ProxyLogger<T> : ILogger<T>
{
    private ILogger<T> currentLogger;

    public ProxyLogger(ILogger<T> initialLogger)
    {
        currentLogger = initialLogger;
    }

    public void SetLogger(ILogger<T> newLogger)
    {
        currentLogger = newLogger ?? throw new ArgumentNullException(nameof(newLogger));
    }

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull 
        => currentLogger.BeginScope(state);

    public bool IsEnabled(LogLevel logLevel) 
        => currentLogger.IsEnabled(logLevel);

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) 
        => currentLogger.Log(logLevel, eventId, state, exception, formatter);
}