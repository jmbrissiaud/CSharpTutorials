using System;
using System.Threading;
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
        ArgumentNullException.ThrowIfNull(newLogger);
        Volatile.Write(ref currentLogger, newLogger);
    }

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull 
        => Volatile.Read(ref currentLogger).BeginScope(state);

    public bool IsEnabled(LogLevel logLevel) 
        => Volatile.Read(ref currentLogger).IsEnabled(logLevel);

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) 
        => Volatile.Read(ref currentLogger).Log(logLevel, eventId, state, exception, formatter);
}